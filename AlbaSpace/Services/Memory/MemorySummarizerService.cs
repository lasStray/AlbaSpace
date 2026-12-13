using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

/// <summary>
/// Служба автосаммаризации, Multi-Query RAG планировщика и сжатия сцен.
/// Поддерживает выделенную дешёвую модель API и плавный офлайн-фолбэк на локальный экстрактор.
/// </summary>
public sealed class MemorySummarizerService
{
    private static readonly JsonSerializerOptions ParseOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex ProperEntityRegex = new(
        @"(?<![\.!\?\n]\s)\b[А-ЯЁA-Z][а-яёa-z]{2,}(?:\s+[А-ЯЁA-Z][а-яёa-z]{2,})?\b",
        RegexOptions.Compiled);

    private readonly LlmClientService _llm;

    public MemorySummarizerService(LlmClientService llm)
    {
        _llm = llm;
    }

    public SummarizerPromptPreview BuildSummarizerPreview(
        Chat chat,
        IReadOnlyList<Message> batch,
        ChatMemoryState previousState,
        MemorySettings settings,
        ConnectionProfile? summarizerProfile,
        string userName)
    {
        var charName = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();
        var userLabel = string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim();
        var systemPrompt = RenderTemplate(
            settings.GetEffectiveSummarizerSystemPrompt(),
            charName,
            userLabel,
            previousState.CurrentLocation,
            previousState.ActiveSceneSummary,
            string.Empty);

        var userPrompt = BuildUserPrompt(batch, previousState, settings, charName, userLabel);
        var modelOverride = string.IsNullOrWhiteSpace(settings.SummarizerModelOverride)
            ? null
            : settings.SummarizerModelOverride.Trim();
        var modelName = modelOverride
            ?? (string.IsNullOrWhiteSpace(summarizerProfile?.ModelName) ? "не задана" : summarizerProfile!.ModelName.Trim());
        var profileLabel = summarizerProfile is null || string.IsNullOrWhiteSpace(summarizerProfile.BaseUrl)
            ? "Офлайн (локальный программный экстрактор)"
            : $"{summarizerProfile.Name} ({summarizerProfile.BaseUrl})";
        var modeLabel = settings.SummarizerMode switch
        {
            SummarizerProviderMode.DedicatedCheapProfile => "Выделенная дешёвая модель API",
            SummarizerProviderMode.ProgrammaticOnly => "Только локальное программное сжатие (0 API)",
            _ => "Текущий профиль API (или переопределение модели)"
        };
        var temp = Math.Clamp(settings.SummarizerTemperature, 0.0, 1.5);
        var maxTok = Math.Clamp(settings.SummarizerMaxTokens, 200, 8192);
        var estTokens = (int)Math.Ceiling((systemPrompt.Length + userPrompt.Length) / 3.5);

        return new SummarizerPromptPreview(
            ModeLabel: modeLabel,
            ProfileLabel: profileLabel,
            ModelName: modelName,
            Temperature: temp,
            MaxTokens: maxTok,
            BatchMessageCount: batch.Count,
            IsProgrammaticOnly: settings.SummarizerMode == SummarizerProviderMode.ProgrammaticOnly,
            SystemPrompt: systemPrompt,
            UserPrompt: userPrompt,
            EstimatedTokens: estTokens);
    }

    public async Task<ConsolidationPayload> ExtractMemoryUpdateAsync(
        Chat chat,
        IReadOnlyList<Message> batch,
        ChatMemoryState previousState,
        MemorySettings settings,
        ConnectionProfile? summarizerProfile,
        string userName,
        IReadOnlyList<MemoryEntry>? existingMemories = null,
        CancellationToken cancellationToken = default)
    {
        var charName = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();
        var userLabel = string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim();

        if (settings.SummarizerMode != SummarizerProviderMode.ProgrammaticOnly &&
            summarizerProfile is not null &&
            !string.IsNullOrWhiteSpace(summarizerProfile.BaseUrl))
        {
            try
            {
                var preview = BuildSummarizerPreview(chat, batch, previousState, settings, summarizerProfile, userLabel);
                var userPrompt = preview.UserPrompt;

                // Если уже есть активные факты — передаём их короткий каталог с #ID, чтобы модель могла делать update_id
                if (existingMemories is { Count: > 0 })
                {
                    var catalog = existingMemories
                        .Where(m => !m.IsArchived && m.Tier != MemoryTier.ShortTerm)
                        .Take(18)
                        .Select(m => $"#{m.Id} [{m.TierLabel}] {m.Title}: {(m.Content.Length > 90 ? m.Content[..90] + "…" : m.Content)}")
                        .ToList();
                    if (catalog.Count > 0)
                        userPrompt += "\n\nСуществующие записи памяти (если факт обновляет запись, укажи её update_id):\n" + string.Join("\n", catalog);
                }

                var modelOverride = string.IsNullOrWhiteSpace(settings.SummarizerModelOverride)
                    ? null
                    : settings.SummarizerModelOverride.Trim();

                var raw = await _llm.SendRawCompletionAsync(
                    summarizerProfile,
                    preview.SystemPrompt,
                    userPrompt,
                    temperature: preview.Temperature,
                    maxTokens: preview.MaxTokens,
                    modelOverride: modelOverride,
                    cancellationToken: cancellationToken);

                var parsed = TryParseDto(raw);
                var hasContent = parsed is not null &&
                    (!string.IsNullOrWhiteSpace(parsed.ShortSummary) ||
                     (parsed.Facts?.Any(f => !string.IsNullOrWhiteSpace(f.Content)) == true) ||
                     (parsed.RoadmapEvents?.Any(e => !string.IsNullOrWhiteSpace(e.Title) || !string.IsNullOrWhiteSpace(e.Summary)) == true));

                if (parsed is not null && hasContent)
                {
                    if (string.IsNullOrWhiteSpace(parsed.ShortSummary))
                    {
                        var firstFact = parsed.Facts?.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f.Content))?.Content;
                        var firstEvent = parsed.RoadmapEvents?.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.Summary))?.Summary;
                        parsed.ShortSummary = firstFact ?? firstEvent ?? "События сцены сохранены.";
                    }
                    var usedModel = modelOverride ?? summarizerProfile.ModelName ?? summarizerProfile.Name;
                    return MapFromDto(parsed, previousState, settings, charName, userLabel, $"API ({usedModel})", usedApi: true);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                var fallback = BuildOfflinePayload(batch, charName, userLabel, previousState.CurrentLocation, settings);
                return fallback with { Warning = $"API саммари недоступен ({ex.Message}); применено локальное сжатие." };
            }
        }

        return BuildOfflinePayload(batch, charName, userLabel, previousState.CurrentLocation, settings);
    }

    /// <summary>
    /// Multi-Query RAG Planner (Horae): формирует 3–5 разнонаправленных поисковых запросов без местоимений.
    /// Работает мгновенно локально и дополнительно использует дешёвую API-модель, если выбран выделенный профиль.
    /// </summary>
    public async Task<List<string>> GenerateMultiRagQueriesAsync(
        Chat chat,
        IReadOnlyList<Message> recentMessages,
        ChatMemoryState chatState,
        MemorySettings settings,
        ConnectionProfile? dedicatedProfile,
        string userName,
        bool allowLlmCall,
        CancellationToken cancellationToken = default)
    {
        var count = Math.Clamp(settings.MultiQueryCount, 2, 6);
        var charName = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();
        var userLabel = string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim();

        if (allowLlmCall &&
            settings.SummarizerMode == SummarizerProviderMode.DedicatedCheapProfile &&
            dedicatedProfile is not null &&
            !string.IsNullOrWhiteSpace(dedicatedProfile.BaseUrl) &&
            recentMessages.Count > 0)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Персонаж: {charName}; Пользователь: {userLabel}.");
                if (!string.IsNullOrWhiteSpace(chatState.CurrentLocation))
                    sb.AppendLine($"Текущая локация: {chatState.CurrentLocation}");
                if (!string.IsNullOrWhiteSpace(chatState.OpenThreads))
                    sb.AppendLine($"Открытые цели: {chatState.OpenThreads}");
                sb.AppendLine("Последние реплики:");
                foreach (var m in recentMessages.TakeLast(4))
                    sb.AppendLine($"{(m.IsUser ? userLabel : charName)}: {(m.Content.Length > 450 ? m.Content[..450] + "…" : m.Content)}");

                var modelOverride = string.IsNullOrWhiteSpace(settings.SummarizerModelOverride)
                    ? null
                    : settings.SummarizerModelOverride.Trim();

                var raw = await _llm.SendRawCompletionAsync(
                    dedicatedProfile,
                    settings.GetEffectiveRagQueryRewritePrompt(),
                    sb.ToString(),
                    temperature: 0.25,
                    maxTokens: 280,
                    modelOverride: modelOverride,
                    cancellationToken: cancellationToken);

                var json = ExtractJsonObject(raw);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var dto = JsonSerializer.Deserialize<MultiQueryDto>(json, ParseOptions);
                    var queries = (dto?.Queries ?? new List<string>())
                        .Where(q => !string.IsNullOrWhiteSpace(q))
                        .Select(q => q.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Take(count)
                        .ToList();
                    if (queries.Count > 0)
                        return queries;
                }
            }
            catch
            {
                // Тихо переходим на мгновенный локальный генератор подзапросов
            }
        }

        return BuildDeterministicMultiQueries(recentMessages, chatState, charName, userLabel, count);
    }

    /// <summary>Сжимает завершённый отрезок сцены в плотную запись памяти (ReMemory «Завершить сцену здесь»).</summary>
    public async Task<(string Title, string Summary, string Keywords, string Location)> SummarizeSceneSliceAsync(
        Chat chat,
        IReadOnlyList<Message> slice,
        ChatMemoryState chatState,
        MemorySettings settings,
        ConnectionProfile? summarizerProfile,
        string userName,
        CancellationToken cancellationToken = default)
    {
        var payload = await ExtractMemoryUpdateAsync(
            chat, slice, chatState, settings, summarizerProfile, userName, cancellationToken: cancellationToken);

        var startSeq = slice.Count > 0 ? slice[0].SequenceNumber : 0;
        var endSeq = slice.Count > 0 ? slice[^1].SequenceNumber : 0;
        var title = payload.RoadmapEvents.FirstOrDefault()?.Title;
        if (string.IsNullOrWhiteSpace(title))
            title = $"Завершённая сцена #{startSeq}–#{endSeq}";

        var summary = string.IsNullOrWhiteSpace(payload.ShortSummary)
            ? ProgrammaticTextCompressor.Compress(string.Join(" ", slice.Select(m => m.Content)), CompressionLevel.Balanced, 650)
            : payload.ShortSummary;

        var rawKeywords = KeywordRuleEngine.ExtractAutoKeywords($"{title} {summary} {payload.CurrentLocation}", 7);
        var cleanKeywords = settings.StripMainNamesFromKeywords
            ? StripMainNames(rawKeywords, chat.CharacterName, userName)
            : rawKeywords;

        return (title, summary, cleanKeywords, payload.CurrentLocation);
    }

    public static string StripMainNames(string keywords, string? charName, string? userName)
    {
        if (string.IsNullOrWhiteSpace(keywords))
            return string.Empty;

        var forbidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddNameTokens(forbidden, charName);
        AddNameTokens(forbidden, userName);
        forbidden.Add("персонаж");
        forbidden.Add("игрок");

        var parts = keywords.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => !string.IsNullOrWhiteSpace(p) && !forbidden.Contains(p.TrimEnd('*')))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return string.Join(", ", parts);
    }

    private static void AddNameTokens(HashSet<string> set, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        set.Add(name.Trim());
        foreach (var part in name.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length >= 3)
                set.Add(part.Trim());
        }
    }

    private static List<string> BuildDeterministicMultiQueries(
        IReadOnlyList<Message> recentMessages,
        ChatMemoryState chatState,
        string charName,
        string userLabel,
        int maxCount)
    {
        var results = new List<string>();
        var joined = string.Join("\n", recentMessages.TakeLast(4).Select(m => m.Content));

        // 1. Сущности и имена собственные из последних реплик
        var entities = ProperEntityRegex.Matches(joined)
            .Select(m => m.Value.Trim())
            .Where(v => v.Length >= 3
                        && !string.Equals(v, charName, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(v, userLabel, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToList();

        if (entities.Count > 0)
            results.Add($"{string.Join(", ", entities)} события история связь");

        // 2. Текущая локация и присутствующие
        if (!string.IsNullOrWhiteSpace(chatState.CurrentLocation))
            results.Add($"Локация {chatState.CurrentLocation} детали события {chatState.PresentCharacters}".Trim());

        // 3. Открытые цели и обещания
        if (!string.IsNullOrWhiteSpace(chatState.OpenThreads))
            results.Add($"Обещания цели: {chatState.OpenThreads}");

        // 4. Ключевые существительные/термины из последней реплики
        var autoKeys = KeywordRuleEngine.ExtractAutoKeywords(joined, 6);
        if (!string.IsNullOrWhiteSpace(autoKeys))
            results.Add($"{charName} {userLabel}: {autoKeys}");

        return results
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxCount)
            .ToList();
    }

    private static string BuildUserPrompt(
        IReadOnlyList<Message> batch,
        ChatMemoryState previousState,
        MemorySettings settings,
        string charName,
        string userLabel)
    {
        var messagesSb = new StringBuilder();
        if (batch.Count == 0)
        {
            messagesSb.AppendLine("(Новых необработанных сообщений пока нет — при ручном запуске будут взяты последние сообщения чата.)");
        }
        else
        {
            foreach (var msg in batch)
            {
                var speaker = msg.IsUser ? userLabel : charName;
                var text = msg.Content.Length > 1400
                    ? ProgrammaticTextCompressor.Compress(msg.Content, CompressionLevel.Light, 1200)
                    : msg.Content;
                messagesSb.AppendLine($"[#{msg.SequenceNumber}] {speaker}: {text}");
            }
        }

        var template = settings.GetEffectiveSummarizerUserPromptTemplate();
        var rendered = RenderTemplate(
            template,
            charName,
            userLabel,
            string.IsNullOrWhiteSpace(previousState.CurrentLocation) ? "не указана" : previousState.CurrentLocation,
            string.IsNullOrWhiteSpace(previousState.ActiveSceneSummary) ? "отсутствует" : previousState.ActiveSceneSummary,
            messagesSb.ToString().TrimEnd());

        if (!template.Contains("{{messages}}", StringComparison.OrdinalIgnoreCase))
            rendered = $"{rendered}\n\n{messagesSb.ToString().TrimEnd()}";

        return rendered;
    }

    private static string RenderTemplate(
        string template,
        string charName,
        string userLabel,
        string location,
        string previousSummary,
        string messagesBlock)
    {
        return template
            .Replace("{{char}}", charName, StringComparison.OrdinalIgnoreCase)
            .Replace("{{user}}", userLabel, StringComparison.OrdinalIgnoreCase)
            .Replace("{{location}}", location, StringComparison.OrdinalIgnoreCase)
            .Replace("{{previous_summary}}", previousSummary, StringComparison.OrdinalIgnoreCase)
            .Replace("{{messages}}", messagesBlock, StringComparison.OrdinalIgnoreCase);
    }

    private static ExtractionDto? TryParseDto(string raw)
    {
        var json = ExtractJsonObject(raw);
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return JsonSerializer.Deserialize<ExtractionDto>(json, ParseOptions);
        }
        catch
        {
            return null;
        }
    }

    public static string ExtractJsonObject(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        // Очищаем <think>...</think> и markdown code fence блоки
        var clean = Regex.Replace(raw, @"<think>[\s\S]*?</think>", string.Empty, RegexOptions.IgnoreCase);
        clean = Regex.Replace(clean, @"```(?:json)?|```", string.Empty, RegexOptions.IgnoreCase).Trim();

        var start = clean.IndexOf('{');
        if (start < 0)
            return string.Empty;

        var depth = 0;
        var inString = false;
        var isEscaped = false;
        var end = -1;

        for (var i = start; i < clean.Length; i++)
        {
            var c = clean[i];
            if (isEscaped)
            {
                isEscaped = false;
                continue;
            }

            if (c == '\\')
            {
                isEscaped = true;
                continue;
            }

            if (c == '"')
            {
                inString = !inString;
                continue;
            }

            if (!inString)
            {
                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        end = i;
                        break;
                    }
                }
            }
        }

        if (end > start)
            return clean.Substring(start, end - start + 1).Trim();

        var last = clean.LastIndexOf('}');
        if (last > start)
            return clean.Substring(start, last - start + 1).Trim();

        return string.Empty;
    }

    private static ConsolidationPayload MapFromDto(
        ExtractionDto dto,
        ChatMemoryState previousState,
        MemorySettings settings,
        string charName,
        string userLabel,
        string modeLabel,
        bool usedApi)
    {
        var location = !string.IsNullOrWhiteSpace(dto.SceneState?.Location)
            ? dto.SceneState.Location.Trim()
            : previousState.CurrentLocation;

        var facts = (dto.Facts ?? new List<FactDto>())
            .Where(f => !string.IsNullOrWhiteSpace(f.Content))
            .Select(f =>
            {
                var rawKw = string.IsNullOrWhiteSpace(f.Keywords)
                    ? KeywordRuleEngine.ExtractAutoKeywords(f.Content, 5)
                    : f.Keywords.Trim();
                var cleanKw = settings.StripMainNamesFromKeywords
                    ? StripMainNames(rawKw, charName, userLabel)
                    : rawKw;

                return new ExtractedFact(
                    Title: string.IsNullOrWhiteSpace(f.Title) ? "Факт сцены" : f.Title.Trim(),
                    Content: f.Content.Trim(),
                    Tier: ParseTier(f.Category),
                    Importance: Math.Clamp(f.Importance <= 0 ? 0.7 : f.Importance, 0.1, 1.0),
                    Keywords: cleanKw,
                    Location: f.Location?.Trim() ?? location,
                    UpdateId: f.UpdateId,
                    EntityKey: f.EntityKey?.Trim() ?? string.Empty);
            })
            .ToList();

        var roadmap = (dto.RoadmapEvents ?? new List<RoadmapEventDto>())
            .Where(e => !string.IsNullOrWhiteSpace(e.Title) || !string.IsNullOrWhiteSpace(e.Summary))
            .Select(e => new ExtractedRoadmapEvent(
                Title: string.IsNullOrWhiteSpace(e.Title) ? "Событие сюжета" : e.Title.Trim(),
                Summary: e.Summary?.Trim() ?? string.Empty,
                EventType: ParseEventType(e.EventType),
                InWorldTime: e.InWorldTime?.Trim() ?? string.Empty,
                LocationFrom: e.LocationFrom?.Trim() ?? string.Empty,
                LocationTo: !string.IsNullOrWhiteSpace(e.LocationTo) ? e.LocationTo.Trim() : location,
                Participants: e.Participants?.Trim() ?? dto.SceneState?.PresentCharacters?.Trim() ?? string.Empty,
                Consequences: e.Consequences?.Trim() ?? string.Empty,
                Significance: Math.Clamp(e.Significance <= 0 ? 3 : e.Significance, 1, 5),
                IsKeyMilestone: e.IsKeyMilestone || e.Significance >= 4))
            .ToList();

        return new ConsolidationPayload(
            ShortSummary: dto.ShortSummary.Trim(),
            CurrentLocation: location,
            PresentCharacters: dto.SceneState?.PresentCharacters?.Trim() ?? previousState.PresentCharacters,
            ActiveMood: dto.SceneState?.Mood?.Trim() ?? previousState.ActiveMood,
            OpenThreads: dto.SceneState?.OpenThreads?.Trim() ?? previousState.OpenThreads,
            Facts: facts,
            RoadmapEvents: roadmap,
            UsedLlmApi: usedApi,
            ModeLabel: modeLabel);
    }

    private static ConsolidationPayload BuildOfflinePayload(
        IReadOnlyList<Message> batch,
        string charName,
        string userLabel,
        string previousLocation,
        MemorySettings settings)
    {
        var draft = ProgrammaticTextCompressor.BuildOfflineConsolidation(batch, charName, userLabel, previousLocation);
        var facts = draft.Facts
            .Select(f =>
            {
                var kw = settings.StripMainNamesFromKeywords
                    ? StripMainNames(f.Keywords, charName, userLabel)
                    : f.Keywords;
                return new ExtractedFact(f.Title, f.Content, f.Tier, f.Importance, kw, draft.LocationTo);
            })
            .ToList();

        var roadmap = new List<ExtractedRoadmapEvent>
        {
            new(
                Title: draft.RoadmapTitle,
                Summary: draft.RoadmapSummary,
                EventType: draft.RoadmapEventType,
                InWorldTime: string.Empty,
                LocationFrom: draft.LocationFrom,
                LocationTo: draft.LocationTo,
                Participants: draft.Participants,
                Consequences: string.Empty,
                Significance: draft.RoadmapEventType == RoadmapEventType.Movement ? 4 : 3,
                IsKeyMilestone: draft.RoadmapEventType == RoadmapEventType.Movement)
        };

        return new ConsolidationPayload(
            ShortSummary: draft.ShortSummary,
            CurrentLocation: draft.LocationTo,
            PresentCharacters: draft.Participants,
            ActiveMood: string.Empty,
            OpenThreads: string.Empty,
            Facts: facts,
            RoadmapEvents: roadmap,
            UsedLlmApi: false,
            ModeLabel: "Локальное программное сжатие");
    }

    public static MemoryTier ParseTier(string? category) => (category ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "short_term" or "short" => MemoryTier.ShortTerm,
        "episodic" => MemoryTier.Episodic,
        "fact" or "semantic" or "world" => MemoryTier.SemanticFact,
        "relationship" or "relation" => MemoryTier.Relationship,
        "core" => MemoryTier.Core,
        _ => MemoryTier.LongTerm
    };

    private static RoadmapEventType ParseEventType(string? eventType) => (eventType ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "movement" or "travel" or "перемещение" => RoadmapEventType.Movement,
        "dialogue" or "диалог" => RoadmapEventType.Dialogue,
        "conflict" or "battle" or "конфликт" => RoadmapEventType.Conflict,
        "discovery" or "открытие" => RoadmapEventType.Discovery,
        "promise" or "oath" or "обещание" => RoadmapEventType.Promise,
        _ => RoadmapEventType.Event
    };

    private sealed class MultiQueryDto
    {
        [JsonPropertyName("queries")]
        public List<string>? Queries { get; set; }
    }

    private sealed class ExtractionDto
    {
        [JsonPropertyName("short_summary")]
        public string ShortSummary { get; set; } = string.Empty;

        [JsonPropertyName("scene_state")]
        public SceneStateDto? SceneState { get; set; }

        [JsonPropertyName("facts")]
        public List<FactDto>? Facts { get; set; }

        [JsonPropertyName("roadmap_events")]
        public List<RoadmapEventDto>? RoadmapEvents { get; set; }
    }

    private sealed class SceneStateDto
    {
        [JsonPropertyName("location")]
        public string? Location { get; set; }

        [JsonPropertyName("present_characters")]
        public string? PresentCharacters { get; set; }

        [JsonPropertyName("mood")]
        public string? Mood { get; set; }

        [JsonPropertyName("open_threads")]
        public string? OpenThreads { get; set; }
    }

    private sealed class FactDto
    {
        [JsonPropertyName("update_id")]
        public int UpdateId { get; set; }

        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("entity_key")]
        public string? EntityKey { get; set; }

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;

        [JsonPropertyName("category")]
        public string? Category { get; set; }

        [JsonPropertyName("importance")]
        public double Importance { get; set; } = 0.7;

        [JsonPropertyName("keywords")]
        public string? Keywords { get; set; }

        [JsonPropertyName("location")]
        public string? Location { get; set; }
    }

    private sealed class RoadmapEventDto
    {
        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("summary")]
        public string? Summary { get; set; }

        [JsonPropertyName("event_type")]
        public string? EventType { get; set; }

        [JsonPropertyName("in_world_time")]
        public string? InWorldTime { get; set; }

        [JsonPropertyName("location_from")]
        public string? LocationFrom { get; set; }

        [JsonPropertyName("location_to")]
        public string? LocationTo { get; set; }

        [JsonPropertyName("participants")]
        public string? Participants { get; set; }

        [JsonPropertyName("consequences")]
        public string? Consequences { get; set; }

        [JsonPropertyName("significance")]
        public int Significance { get; set; } = 3;

        [JsonPropertyName("is_key_milestone")]
        public bool IsKeyMilestone { get; set; }
    }
}

public sealed record ExtractedFact(
    string Title,
    string Content,
    MemoryTier Tier,
    double Importance,
    string Keywords,
    string Location,
    int UpdateId = 0,
    string EntityKey = "");

public sealed record ExtractedRoadmapEvent(
    string Title,
    string Summary,
    RoadmapEventType EventType,
    string InWorldTime,
    string LocationFrom,
    string LocationTo,
    string Participants,
    string Consequences,
    int Significance,
    bool IsKeyMilestone);

public sealed record ConsolidationPayload(
    string ShortSummary,
    string CurrentLocation,
    string PresentCharacters,
    string ActiveMood,
    string OpenThreads,
    List<ExtractedFact> Facts,
    List<ExtractedRoadmapEvent> RoadmapEvents,
    bool UsedLlmApi,
    string ModeLabel,
    string? Warning = null);
