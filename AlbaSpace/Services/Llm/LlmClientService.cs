using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public class LlmClientService
{
    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly HttpClient _httpClient;

    public LlmClientService()
    {
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(3)
        };
    }

    public async Task<string> SendChatAsync(
        ConnectionProfile profile,
        GenerationSettings genSettings,
        List<Message> history,
        string? characterPrompt = null,
        CancellationToken cancellationToken = default)
    {
        var variants = await SendChatVariantsAsync(profile, genSettings, history, characterPrompt, cancellationToken);
        return variants[0];
    }

    public PreparedLlmRequestPreview BuildChatRequestPreview(
        ConnectionProfile profile,
        GenerationSettings genSettings,
        List<Message> history,
        string? characterPrompt = null)
    {
        var built = BuildChatRequestPayload(profile, genSettings, history, characterPrompt, allowMissingUser: true);
        var rawJson = JsonSerializer.Serialize(built.Payload, PrettyJsonOptions);

        var transcript = new StringBuilder();
        foreach (var msg in built.InspectedMessages)
        {
            transcript.AppendLine($"=== [{msg.OrderNumber}] {msg.RoleUpper} ({msg.SourceLabel} · ~{msg.TokenCount} ток.) ===");
            transcript.AppendLine(msg.Content);
            transcript.AppendLine();
        }

        var totalTokens = built.InspectedMessages.Sum(m => m.TokenCount);
        var totalChars = built.InspectedMessages.Sum(m => m.CharCount);

        return new PreparedLlmRequestPreview
        {
            EndpointUrl = built.Url,
            Model = built.Payload.Model,
            Temperature = built.Payload.Temperature,
            MaxResponseTokens = built.Payload.MaxTokens,
            MaxContextTokens = genSettings.MaxContextTokens,
            TopP = built.Payload.TopP,
            FrequencyPenalty = built.Payload.FrequencyPenalty,
            PresencePenalty = built.Payload.PresencePenalty,
            Seed = built.Payload.Seed,
            VariantsCount = built.Payload.N ?? 1,
            TotalInputTokens = totalTokens,
            TotalInputChars = totalChars,
            TotalHistoryCount = built.TotalConversationCount,
            IncludedHistoryCount = built.IncludedConversationCount,
            RawJson = rawJson,
            PlainTextTranscript = transcript.ToString().TrimEnd(),
            Warning = built.Warning,
            Messages = built.InspectedMessages
        };
    }

    public async Task<List<string>> SendChatVariantsAsync(
        ConnectionProfile profile,
        GenerationSettings genSettings,
        List<Message> history,
        string? characterPrompt = null,
        CancellationToken cancellationToken = default)
    {
        var built = BuildChatRequestPayload(profile, genSettings, history, characterPrompt, allowMissingUser: false);

        using var request = new HttpRequestMessage(HttpMethod.Post, built.Url);
        if (!string.IsNullOrWhiteSpace(profile.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", profile.ApiKey.Trim());
        }
        request.Content = JsonContent.Create(built.Payload);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorText = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new Exception($"Ошибка API ({(int)response.StatusCode}): {errorText}");
        }

        var result = await response.Content.ReadFromJsonAsync<ChatCompletionResponse>(cancellationToken: cancellationToken);
        var replies = result?.Choices?
            .Select(c => c.Message?.Content)
            .Where(text => !string.IsNullOrEmpty(text))
            .Select(text => text!)
            .ToList();

        if (replies is null || replies.Count == 0)
        {
            throw new Exception("Сервер ответил успешно, но вернул пустой текст.");
        }

        return replies;
    }

    private static BuiltRequestResult BuildChatRequestPayload(
        ConnectionProfile profile,
        GenerationSettings genSettings,
        List<Message> history,
        string? characterPrompt,
        bool allowMissingUser)
    {
        var baseUrl = (profile.BaseUrl ?? string.Empty).Trim().TrimEnd('/');
        var url = string.IsNullOrWhiteSpace(baseUrl)
            ? "(Base URL не настроен)/chat/completions"
            : baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
                ? baseUrl
                : $"{baseUrl}/chat/completions";

        var apiMessages = new List<ApiMessage>();
        var inspectedDrafts = new List<(string Role, string Source, string Content)>();

        var historicalSystemMessages = history
            .Where(message => message.Role == MessageRole.System && !string.IsNullOrWhiteSpace(message.Content))
            .Select(message => message.Content.Trim())
            .ToList();

        var systemSegments = new List<(string Source, string Content)>();
        if (!string.IsNullOrWhiteSpace(genSettings.SystemPrompt))
            systemSegments.Add(("Системный промпт и Архив", genSettings.SystemPrompt.Trim()));
        if (!string.IsNullOrWhiteSpace(characterPrompt))
            systemSegments.Add(("Карточка персонажа", characterPrompt.Trim()));
        for (var i = 0; i < historicalSystemMessages.Count; i++)
            systemSegments.Add(($"Системное сообщение чата #{i + 1}", historicalSystemMessages[i]));

        var systemContent = string.Join(
            Environment.NewLine + Environment.NewLine,
            systemSegments.Select(s => s.Content));

        if (systemSegments.Count > 0)
        {
            if (genSettings.MergeSystemMessages)
            {
                var mergedSource = systemSegments.Count == 1
                    ? systemSegments[0].Source
                    : string.Join(" + ", systemSegments.Select(s => s.Source));
                apiMessages.Add(new ApiMessage
                {
                    Role = "system",
                    Content = systemContent
                });
                inspectedDrafts.Add(("system", mergedSource, systemContent));
            }
            else
            {
                foreach (var (source, content) in systemSegments)
                {
                    apiMessages.Add(new ApiMessage
                    {
                        Role = "system",
                        Content = content
                    });
                    inspectedDrafts.Add(("system", source, content));
                }
            }
        }

        var injections = genSettings.Injections
            .Select(i => i with { Content = ChatMacroProcessor.Apply(i.Content).Trim() })
            .Where(i => i.Content.Length > 0)
            .ToList();

        foreach (var i in injections.Where(i => i.Position == 2))
        {
            apiMessages.Add(new ApiMessage { Role = i.Role, Content = i.Content });
            var src = string.IsNullOrWhiteSpace(i.Source) ? "Инъекция перед историей" : $"{i.Source} (перед историей)";
            inspectedDrafts.Add((i.Role, src, i.Content));
        }

        var conversationHistory = history
            .Where(message => message.Role != MessageRole.System && !string.IsNullOrWhiteSpace(message.Content))
            .ToList();
        var trimmedHistory = TrimHistoryToContext(conversationHistory, genSettings, systemContent);
        if (!trimmedHistory.Any(message => message.Role == MessageRole.User && !string.IsNullOrWhiteSpace(message.Content)))
        {
            var latestUserIdx = conversationHistory.FindLastIndex(
                message => message.Role == MessageRole.User && !string.IsNullOrWhiteSpace(message.Content));
            if (latestUserIdx >= 0)
            {
                var latestUserMessage = conversationHistory[latestUserIdx];
                var firstIncludedIdx = trimmedHistory.Count > 0
                    ? conversationHistory.IndexOf(trimmedHistory[0])
                    : -1;
                if (firstIncludedIdx >= 0 && latestUserIdx < firstIncludedIdx)
                    trimmedHistory.Insert(0, latestUserMessage);
                else
                    trimmedHistory.Add(latestUserMessage);
            }
        }

        var historyMessages = new List<ApiMessage>();
        var historyDrafts = new List<(string Role, string Source, string Content)>();
        foreach (var m in trimmedHistory.Where(message => !string.IsNullOrWhiteSpace(message.Content)))
        {
            var role = m.Role switch
            {
                MessageRole.System => "system",
                MessageRole.User => "user",
                MessageRole.Assistant => "assistant",
                _ => "user"
            };
            var seqTag = m.SequenceNumber > 0 ? $" #{m.SequenceNumber}" : " (симуляция)";
            var pinTag = m.IsPinned ? " · закреплено" : string.Empty;
            var src = m.Role == MessageRole.User
                ? $"История · Игрок{seqTag}{pinTag}"
                : $"История · Персонаж{seqTag}{pinTag}";

            historyMessages.Add(new ApiMessage { Role = role, Content = m.Content });
            historyDrafts.Add((role, src, m.Content));
        }

        // Вставка на глубину: индексы считаются от исходного списка, обработка по возрастанию глубины
        var originalCount = historyMessages.Count;
        foreach (var group in injections.Where(i => i.Position == 1).GroupBy(i => Math.Max(0, i.Depth)).OrderBy(g => g.Key))
        {
            var index = Math.Clamp(originalCount - group.Key, 0, historyMessages.Count);
            historyMessages.InsertRange(index, group.Select(i => new ApiMessage { Role = i.Role, Content = i.Content }));
            historyDrafts.InsertRange(index, group.Select(i =>
            {
                var src = string.IsNullOrWhiteSpace(i.Source)
                    ? $"Инъекция на глубине {group.Key}"
                    : $"{i.Source} (глубина {group.Key})";
                return (i.Role, src, i.Content);
            }));
        }

        apiMessages.AddRange(historyMessages);
        inspectedDrafts.AddRange(historyDrafts);

        foreach (var i in injections.Where(i => i.Position == 3))
        {
            apiMessages.Add(new ApiMessage { Role = i.Role, Content = i.Content });
            var src = string.IsNullOrWhiteSpace(i.Source) ? "Инъекция в конце истории" : $"{i.Source} (в конце истории)";
            inspectedDrafts.Add((i.Role, src, i.Content));
        }

        var warning = string.Empty;
        if (!apiMessages.Any(message => message.Role == "user" && !string.IsNullOrWhiteSpace(message.Content)))
        {
            if (!allowMissingUser)
                throw new InvalidOperationException("Запрос не содержит пользовательского сообщения. Повторите отправку.");

            warning = "В истории пока нет пользовательского сообщения — введите фразу в поле «Симулировать ввод» выше или отправьте реплику в чат.";
        }

        var payload = new ChatCompletionRequest
        {
            Model = string.IsNullOrWhiteSpace(profile.ModelName) ? "default" : profile.ModelName.Trim(),
            Messages = apiMessages,
            Stream = false,
            Temperature = genSettings.Temperature,
            MaxTokens = genSettings.MaxTokens > 0 ? genSettings.MaxTokens : null,
            TopP = Math.Abs(genSettings.TopP - 1) < 1e-9 ? null : genSettings.TopP,
            FrequencyPenalty = genSettings.FrequencyPenalty == 0 ? null : genSettings.FrequencyPenalty,
            PresencePenalty = genSettings.PresencePenalty == 0 ? null : genSettings.PresencePenalty,
            Seed = genSettings.Seed >= 0 ? genSettings.Seed : null,
            N = genSettings.SwipesPerGeneration > 1 ? genSettings.SwipesPerGeneration : null
        };

        var inspected = new List<InspectedApiMessage>(inspectedDrafts.Count);
        for (var idx = 0; idx < inspectedDrafts.Count; idx++)
        {
            var (role, source, content) = inspectedDrafts[idx];
            inspected.Add(new InspectedApiMessage
            {
                OrderNumber = idx + 1,
                Role = role,
                SourceLabel = source,
                Content = content,
                TokenCount = EstimateTokens(content) + 4,
                CharCount = content.Length
            });
        }

        return new BuiltRequestResult(url, payload, inspected, conversationHistory.Count, trimmedHistory.Count, warning);
    }

    private sealed record BuiltRequestResult(
        string Url,
        ChatCompletionRequest Payload,
        List<InspectedApiMessage> InspectedMessages,
        int TotalConversationCount,
        int IncludedConversationCount,
        string Warning);

    private static List<Message> TrimHistoryToContext(
        List<Message> history,
        GenerationSettings settings,
        string? systemPrompt)
    {
        history = history.Where(message => !string.IsNullOrWhiteSpace(message.Content)).ToList();
        if (settings.MaxContextTokens <= 0)
            return history;

        var reservedTokens = EstimateTokens(systemPrompt)
            + Math.Max(0, settings.MaxTokens);
        var availableTokens = settings.MaxContextTokens - reservedTokens;
        if (availableTokens <= 0)
            return new List<Message>();

        var selected = new List<Message>();
        var usedTokens = 0;
        for (var index = history.Count - 1; index >= 0; index--)
        {
            var message = history[index];
            var messageTokens = EstimateTokens(message.Content) + 4;
            if (usedTokens + messageTokens > availableTokens)
            {
                if (selected.Count == 0 && availableTokens > 4)
                {
                    var maxCharacters = Math.Max(0, (int)((availableTokens - 4) * 3.5));
                    selected.Add(new Message
                    {
                        Role = message.Role,
                        Content = message.Content.Length <= maxCharacters
                            ? message.Content
                            : message.Content[^maxCharacters..]
                    });
                }
                break;
            }

            selected.Add(message);
            usedTokens += messageTokens;
        }

        selected.Reverse();
        return selected;
    }

    private static int EstimateTokens(string? text) => string.IsNullOrEmpty(text)
        ? 0
        : (int)Math.Ceiling(text.Length / 3.5);

    public async Task<List<string>> GetModelsAsync(ConnectionProfile profile, CancellationToken cancellationToken = default)
    {
        var baseUrl = (profile.BaseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("Не указан Base URL.");

        if (baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            baseUrl = baseUrl[..^"/chat/completions".Length];
        else if (baseUrl.EndsWith("/embeddings", StringComparison.OrdinalIgnoreCase))
            baseUrl = baseUrl[..^"/embeddings".Length];

        var url = baseUrl.EndsWith("/models", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : $"{baseUrl}/models";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(profile.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", profile.ApiKey.Trim());
        }

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorText = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new Exception($"Не удалось получить модели ({(int)response.StatusCode}): {errorText}");
        }

        var result = await response.Content.ReadFromJsonAsync<ModelsListResponse>(cancellationToken: cancellationToken);
        var models = result?.Data?
            .Select(m => m.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .OrderBy(id => id)
            .ToList();

        return models ?? new List<string>();
    }

    /// <summary>Лёгкий служебный вызов chat/completions (например, для дешёвой модели автосаммари и извлечения фактов).</summary>
    public async Task<string> SendRawCompletionAsync(
        ConnectionProfile profile,
        string systemPrompt,
        string userPrompt,
        double temperature = 0.25,
        int maxTokens = 900,
        string? modelOverride = null,
        CancellationToken cancellationToken = default)
    {
        var baseUrl = profile.BaseUrl.Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("Не указан Base URL для служебной модели памяти.");

        var url = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : $"{baseUrl}/chat/completions";

        var model = !string.IsNullOrWhiteSpace(modelOverride)
            ? modelOverride.Trim()
            : (string.IsNullOrWhiteSpace(profile.ModelName) ? "default" : profile.ModelName.Trim());

        var payload = new ChatCompletionRequest
        {
            Model = model,
            Stream = false,
            Temperature = temperature,
            MaxTokens = maxTokens,
            Messages = new List<ApiMessage>
            {
                new() { Role = "system", Content = systemPrompt },
                new() { Role = "user", Content = userPrompt }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (!string.IsNullOrWhiteSpace(profile.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", profile.ApiKey.Trim());
        request.Content = JsonContent.Create(payload);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorText = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new Exception($"Ошибка API памяти ({(int)response.StatusCode}): {errorText}");
        }

        var result = await response.Content.ReadFromJsonAsync<ChatCompletionResponse>(cancellationToken: cancellationToken);
        var reply = result?.Choices?.FirstOrDefault()?.Message?.Content;
        if (string.IsNullOrWhiteSpace(reply))
            throw new Exception("Служебная модель памяти вернула пустой ответ.");

        return reply.Trim();
    }

    /// <summary>Получение плотных векторов через OpenAI-совместимый эндпоинт /embeddings.</summary>
    public async Task<List<float[]>> GetEmbeddingsAsync(
        ConnectionProfile profile,
        IReadOnlyList<string> inputs,
        string? modelOverride = null,
        CancellationToken cancellationToken = default)
    {
        if (inputs.Count == 0)
            return new List<float[]>();

        var baseUrl = profile.BaseUrl.Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("Не указан Base URL для эндпоинта эмбеддингов.");

        if (baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            baseUrl = baseUrl[..^"/chat/completions".Length];

        var url = baseUrl.EndsWith("/embeddings", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : $"{baseUrl}/embeddings";

        var model = !string.IsNullOrWhiteSpace(modelOverride)
            ? modelOverride.Trim()
            : (string.IsNullOrWhiteSpace(profile.ModelName) ? "text-embedding-3-small" : profile.ModelName.Trim());

        var payload = new EmbeddingRequest
        {
            Model = model,
            Input = inputs.ToList()
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (!string.IsNullOrWhiteSpace(profile.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", profile.ApiKey.Trim());
        request.Content = JsonContent.Create(payload);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorText = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new Exception($"Ошибка API эмбеддингов ({(int)response.StatusCode}): {errorText}");
        }

        var result = await response.Content.ReadFromJsonAsync<EmbeddingResponse>(cancellationToken: cancellationToken);
        if (result?.Data is null || result.Data.Count == 0)
            throw new Exception("Эндпоинт /embeddings вернул пустой список векторов.");

        return result.Data
            .OrderBy(d => d.Index)
            .Select(d => d.Embedding ?? Array.Empty<float>())
            .ToList();
    }

    private class ChatCompletionRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("messages")]
        public List<ApiMessage> Messages { get; set; } = new();

        [JsonPropertyName("stream")]
        public bool Stream { get; set; }

        [JsonPropertyName("temperature")]
        public double Temperature { get; set; } = 0.7;

        [JsonPropertyName("max_tokens")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? MaxTokens { get; set; } = 1024;

        [JsonPropertyName("top_p")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? TopP { get; set; }

        [JsonPropertyName("frequency_penalty")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? FrequencyPenalty { get; set; }

        [JsonPropertyName("presence_penalty")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? PresencePenalty { get; set; }

        [JsonPropertyName("seed")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? Seed { get; set; }

        [JsonPropertyName("n")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? N { get; set; }
    }

    private class ApiMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;
    }

    private class ChatCompletionResponse
    {
        [JsonPropertyName("choices")]
        public List<Choice>? Choices { get; set; }
    }

    private class Choice
    {
        [JsonPropertyName("message")]
        public ApiMessage? Message { get; set; }
    }

    private class ModelsListResponse
    {
        [JsonPropertyName("data")]
        public List<ModelItem>? Data { get; set; }
    }

    private class ModelItem
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;
    }

    private class EmbeddingRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("input")]
        public List<string> Input { get; set; } = new();
    }

    private class EmbeddingResponse
    {
        [JsonPropertyName("data")]
        public List<EmbeddingItem>? Data { get; set; }
    }

    private class EmbeddingItem
    {
        [JsonPropertyName("index")]
        public int Index { get; set; }

        [JsonPropertyName("embedding")]
        public float[]? Embedding { get; set; }
    }
}
