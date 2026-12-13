using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

/// <summary>
/// Сервис интеллектуальных помощников RP:
/// 1) WREC (World Info Recommender): предлагает новые записи памяти или точечные обновления (Update-by-ID),
///    учитывает чёрный список отклонённых тем и поддерживает интерактивную правку (Revise).
/// 2) Roadway («Режиссёр развилок»): генерирует 6 разноплановых сюжетных действий для {{user}} и умеет
///    разыграть выбранный вариант от лица {{user}} (Impersonate).
/// </summary>
public sealed class WrecAndRoadwayService
{
    private static readonly JsonSerializerOptions ParseOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly DatabaseService _db;
    private readonly LlmClientService _llm;

    public WrecAndRoadwayService(DatabaseService db, LlmClientService llm)
    {
        _db = db;
        _llm = llm;
    }

    // --- WREC: AI-предложения памяти (Update-by-ID + Blacklist + Revise) ---

    public async Task<(List<MemorySuggestionItem> Suggestions, string Status)> GenerateMemorySuggestionsAsync(
        Chat chat,
        IReadOnlyList<Message> messages,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile,
        string userName,
        string? reviseInstruction = null,
        IReadOnlyList<MemorySuggestionItem>? previousSuggestions = null,
        CancellationToken cancellationToken = default)
    {
        var settings = await _db.GetMemorySettingsAsync();
        var existingMemories = await _db.GetMemoryEntriesForChatAsync(chat.Id, chat.CharacterName);
        var sceneState = await _db.GetChatSceneStateAsync(chat.Id);
        var blacklist = new HashSet<string>(sceneState.RejectedSuggestionKeys, StringComparer.OrdinalIgnoreCase);

        var recent = messages
            .Where(m => m.Role != MessageRole.System && !m.IsHiddenFromContext && !string.IsNullOrWhiteSpace(m.Content))
            .OrderBy(m => m.SequenceNumber)
            .TakeLast(16)
            .ToList();

        if (recent.Count == 0)
            return (new List<MemorySuggestionItem>(), "В чате пока нет сообщений для анализа WREC.");

        var charLabel = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();
        var userLabel = string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim();
        var profile = HumanMemoryEngine.ResolveSummarizerProfile(settings, profiles, activeProfile) ?? activeProfile;

        if (profile is not null && !string.IsNullOrWhiteSpace(profile.BaseUrl) && settings.SummarizerMode != SummarizerProviderMode.ProgrammaticOnly)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Персонаж: {charLabel}; Пользователь: {userLabel}.");
                if (existingMemories.Count > 0)
                {
                    sb.AppendLine("Существующие записи памяти (используй update_id, если нужно обновить запись):");
                    foreach (var m in existingMemories.Where(x => !x.IsArchived).Take(25))
                        sb.AppendLine($"- #{m.Id} [{m.TierLabel}] {m.Title}: {(m.Content.Length > 100 ? m.Content[..100] + "…" : m.Content)}");
                }
                if (blacklist.Count > 0)
                    sb.AppendLine("Чёрный список отклонённых тем (НЕ предлагай их снова): " + string.Join(", ", blacklist.Take(30)));

                if (!string.IsNullOrWhiteSpace(reviseInstruction) && previousSuggestions is { Count: > 0 })
                {
                    sb.AppendLine();
                    sb.AppendLine("Предыдущие черновые предложения:");
                    foreach (var p in previousSuggestions)
                        sb.AppendLine($"- [{p.ActionBadge}] {p.Title}: {p.Content} (ключи: {p.Keywords})");
                    sb.AppendLine($"Инструкция пользователя по пересмотру (Revise): {reviseInstruction.Trim()}");
                }

                sb.AppendLine();
                sb.AppendLine("Фрагмент переписки:");
                foreach (var msg in recent)
                {
                    var sp = msg.IsUser ? userLabel : charLabel;
                    var body = msg.Content.Length > 850 ? msg.Content[..850] + "…" : msg.Content;
                    sb.AppendLine($"[#{msg.SequenceNumber}] {sp}: {body}");
                }

                var modelOverride = string.IsNullOrWhiteSpace(settings.SummarizerModelOverride)
                    ? null
                    : settings.SummarizerModelOverride.Trim();

                var raw = await _llm.SendRawCompletionAsync(
                    profile,
                    settings.GetEffectiveWrecSuggestionsSystemPrompt(),
                    sb.ToString(),
                    temperature: 0.3,
                    maxTokens: 1200,
                    modelOverride: modelOverride,
                    cancellationToken: cancellationToken);

                var json = MemorySummarizerService.ExtractJsonObject(raw);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var dto = JsonSerializer.Deserialize<WrecResponseDto>(json, ParseOptions);
                    var items = (dto?.Suggestions ?? new List<WrecSuggestionDto>())
                        .Where(s => !string.IsNullOrWhiteSpace(s.Title) && !string.IsNullOrWhiteSpace(s.Content))
                        .Select(s =>
                        {
                            var rawKw = string.IsNullOrWhiteSpace(s.Keywords)
                                ? KeywordRuleEngine.ExtractAutoKeywords(s.Content, 5)
                                : s.Keywords.Trim();
                            var cleanKw = settings.StripMainNamesFromKeywords
                                ? MemorySummarizerService.StripMainNames(rawKw, charLabel, userLabel)
                                : rawKw;
                            var key = NormalizeSuggestionKey(s.Title!);
                            return new MemorySuggestionItem
                            {
                                SuggestionKey = key,
                                TargetMemoryId = s.UpdateId > 0 ? s.UpdateId : null,
                                Tier = MemorySummarizerService.ParseTier(s.Category),
                                Title = s.Title!.Trim(),
                                Content = s.Content!.Trim(),
                                Keywords = cleanKw,
                                Location = s.Location?.Trim() ?? string.Empty,
                                Importance = Math.Clamp(s.Importance <= 0 ? 0.75 : s.Importance, 0.1, 1.0),
                                Rationale = s.Rationale?.Trim() ?? "Предложено WREC"
                            };
                        })
                        .Where(item => !blacklist.Contains(item.SuggestionKey))
                        .ToList();

                    if (items.Count > 0)
                        return (items, string.IsNullOrWhiteSpace(reviseInstruction)
                            ? $"WREC нашёл {items.Count} предложений по базе памяти."
                            : $"WREC пересмотрел предложения ({items.Count}).");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                var fallback = BuildOfflineSuggestions(recent, charLabel, userLabel, blacklist, settings);
                return (fallback, $"API недоступен ({ex.Message}) — показаны локальные предложения ({fallback.Count}).");
            }
        }

        var local = BuildOfflineSuggestions(recent, charLabel, userLabel, blacklist, settings);
        return (local, $"Локальный анализ WREC подготовил {local.Count} предложений.");
    }

    // --- Roadway: «Режиссёр развилок» (6 разнообразных действий + Impersonate) ---

    public async Task<(List<RoadwayOptionItem> Options, string Status)> GenerateRoadwayOptionsAsync(
        Chat chat,
        IReadOnlyList<Message> messages,
        ChatSceneState sceneState,
        ConnectionProfile? activeProfile,
        string userName,
        CancellationToken cancellationToken = default)
    {
        var settings = await _db.GetMemorySettingsAsync();
        var recent = messages
            .Where(m => m.Role != MessageRole.System && !m.IsHiddenFromContext && !string.IsNullOrWhiteSpace(m.Content))
            .OrderBy(m => m.SequenceNumber)
            .TakeLast(10)
            .ToList();

        var charLabel = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();
        var userLabel = string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim();

        if (activeProfile is not null && !string.IsNullOrWhiteSpace(activeProfile.BaseUrl) && recent.Count > 0)
        {
            try
            {
                var sysPrompt = settings.GetEffectiveRoadwaySystemPrompt()
                    .Replace("{{char}}", charLabel, StringComparison.OrdinalIgnoreCase)
                    .Replace("{{user}}", userLabel, StringComparison.OrdinalIgnoreCase);

                var sb = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(sceneState.CurrentLocation))
                    sb.AppendLine($"Текущая локация: {sceneState.CurrentLocation}");
                if (!string.IsNullOrWhiteSpace(sceneState.SceneSummary))
                    sb.AppendLine($"Сводка сцены: {sceneState.SceneSummary}");
                var activeQuests = sceneState.Agenda.Where(a => !a.IsCompleted).Select(a => a.Title).ToList();
                if (activeQuests.Count > 0)
                    sb.AppendLine($"Открытые цели/крючки: {string.Join("; ", activeQuests.Take(4))}");
                sb.AppendLine();
                sb.AppendLine("Последние реплики:");
                foreach (var msg in recent)
                {
                    var sp = msg.IsUser ? userLabel : charLabel;
                    var body = msg.Content.Length > 700 ? msg.Content[..700] + "…" : msg.Content;
                    sb.AppendLine($"{sp}: {body}");
                }

                var raw = await _llm.SendRawCompletionAsync(
                    activeProfile,
                    sysPrompt,
                    sb.ToString(),
                    temperature: 0.85,
                    maxTokens: 900,
                    cancellationToken: cancellationToken);

                var json = MemorySummarizerService.ExtractJsonObject(raw);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var dto = JsonSerializer.Deserialize<RoadwayResponseDto>(json, ParseOptions);
                    var options = (dto?.Options ?? new List<RoadwayOptionDto>())
                        .Where(o => !string.IsNullOrWhiteSpace(o.Action))
                        .Take(6)
                        .Select((o, idx) => new RoadwayOptionItem
                        {
                            Index = idx + 1,
                            DomainTag = string.IsNullOrWhiteSpace(o.Domain) ? "Сюжет" : o.Domain.Trim(),
                            Title = string.IsNullOrWhiteSpace(o.Title) ? $"Вариант {idx + 1}" : o.Title.Trim(),
                            ActionText = o.Action!.Trim()
                        })
                        .ToList();

                    if (options.Count > 0)
                        return (options, $"Сгенерировано {options.Count} вариантов развилки.");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                var fb = BuildOfflineRoadwayOptions(charLabel, sceneState);
                return (fb, $"API недоступен ({ex.Message}) — показаны базовые сюжетные развилки.");
            }
        }

        return (BuildOfflineRoadwayOptions(charLabel, sceneState), "Подготовлены базовые варианты развилки (подключите API для контекстной генерации).");
    }

    public async Task<string> ImpersonateRoadwayOptionAsync(
        Chat chat,
        IReadOnlyList<Message> messages,
        RoadwayOptionItem option,
        ConnectionProfile? activeProfile,
        string userName,
        CancellationToken cancellationToken = default)
    {
        var settings = await _db.GetMemorySettingsAsync();
        var charLabel = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();
        var userLabel = string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim();

        if (activeProfile is null || string.IsNullOrWhiteSpace(activeProfile.BaseUrl))
            return option.ActionText;

        var systemPrompt = settings.GetEffectiveRoadwayImpersonatePrompt()
            .Replace("{{char}}", charLabel, StringComparison.OrdinalIgnoreCase)
            .Replace("{{user}}", userLabel, StringComparison.OrdinalIgnoreCase)
            .Replace("{{selected_action}}", option.ActionText, StringComparison.OrdinalIgnoreCase);

        var recent = messages
            .Where(m => m.Role != MessageRole.System && !m.IsHiddenFromContext && !string.IsNullOrWhiteSpace(m.Content))
            .OrderBy(m => m.SequenceNumber)
            .TakeLast(8)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("Недавняя переписка:");
        foreach (var msg in recent)
        {
            var sp = msg.IsUser ? userLabel : charLabel;
            sb.AppendLine($"{sp}: {(msg.Content.Length > 600 ? msg.Content[..600] + "…" : msg.Content)}");
        }
        sb.AppendLine();
        sb.AppendLine($"Напиши живую реплику от лица {userLabel}:");

        try
        {
            var raw = await _llm.SendRawCompletionAsync(
                activeProfile,
                systemPrompt,
                sb.ToString(),
                temperature: 0.78,
                maxTokens: 380,
                cancellationToken: cancellationToken);
            return string.IsNullOrWhiteSpace(raw) ? option.ActionText : raw.Trim();
        }
        catch
        {
            return option.ActionText;
        }
    }

    public static string NormalizeSuggestionKey(string title) =>
        title.Trim().ToLowerInvariant();

    private static List<MemorySuggestionItem> BuildOfflineSuggestions(
        IReadOnlyList<Message> recent,
        string charLabel,
        string userLabel,
        HashSet<string> blacklist,
        MemorySettings settings)
    {
        var draft = ProgrammaticTextCompressor.BuildOfflineConsolidation(recent, charLabel, userLabel, string.Empty);
        var list = new List<MemorySuggestionItem>();
        foreach (var f in draft.Facts)
        {
            var key = NormalizeSuggestionKey(f.Title);
            if (blacklist.Contains(key)) continue;
            var kw = settings.StripMainNamesFromKeywords
                ? MemorySummarizerService.StripMainNames(f.Keywords, charLabel, userLabel)
                : f.Keywords;

            list.Add(new MemorySuggestionItem
            {
                SuggestionKey = key,
                Tier = f.Tier,
                Title = f.Title,
                Content = f.Content,
                Keywords = kw,
                Location = draft.LocationTo,
                Importance = f.Importance,
                Rationale = "Извлечено локальным анализатором"
            });
        }
        return list;
    }

    private static List<RoadwayOptionItem> BuildOfflineRoadwayOptions(string charLabel, ChatSceneState scene)
    {
        var loc = string.IsNullOrWhiteSpace(scene.CurrentLocation) ? "окрестности" : scene.CurrentLocation;
        return new List<RoadwayOptionItem>
        {
            new() { Index = 1, DomainTag = "Расследование", Title = "Осмотреть детали сцены", ActionText = $"Внимательно осматриваю {loc}, стараясь заметить скрытые улики, необычные предметы или детали в поведении {charLabel}." },
            new() { Index = 2, DomainTag = "Диалог", Title = "Задать прямой вопрос", ActionText = $"Обращаюсь напрямую к {charLabel}, чтобы выяснить истинные мотивы и проверить, не скрывает ли собеседник важную деталь." },
            new() { Index = 3, DomainTag = "Интрига", Title = "Сменить тактику", ActionText = $"Намеренно увожу разговор в сторону, проверяя реакцию {charLabel} на неожиданное упоминание прошлого события." },
            new() { Index = 4, DomainTag = "Риск", Title = "Решительный шаг", ActionText = $"Беру инициативу в свои руки и делаю смелый шаг, который резко ускорит развитие текущей сцены." },
            new() { Index = 5, DomainTag = "Лор / Знания", Title = "Вспомнить зацепку", ActionText = $"Сопоставляю происходящее с ранее известными фактами и проверяю, связана ли текущая ситуация с открытыми обещаниями." },
            new() { Index = 6, DomainTag = "Нестандартный ход", Title = "Неожиданное предложение", ActionText = $"Предлагаю {charLabel} неочевидную сделку или необычный способ решить задачу без прямой конфронтации." }
        };
    }

    private sealed class WrecResponseDto
    {
        [JsonPropertyName("suggestions")]
        public List<WrecSuggestionDto>? Suggestions { get; set; }
    }

    private sealed class WrecSuggestionDto
    {
        [JsonPropertyName("update_id")] public int UpdateId { get; set; }
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("category")] public string? Category { get; set; }
        [JsonPropertyName("content")] public string? Content { get; set; }
        [JsonPropertyName("keywords")] public string? Keywords { get; set; }
        [JsonPropertyName("location")] public string? Location { get; set; }
        [JsonPropertyName("importance")] public double Importance { get; set; } = 0.75;
        [JsonPropertyName("rationale")] public string? Rationale { get; set; }
    }

    private sealed class RoadwayResponseDto
    {
        [JsonPropertyName("options")]
        public List<RoadwayOptionDto>? Options { get; set; }
    }

    private sealed class RoadwayOptionDto
    {
        [JsonPropertyName("domain")] public string? Domain { get; set; }
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("action")] public string? Action { get; set; }
    }
}
