using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public class LlmClientService
{
    private const string AnthropicApiVersion = "2023-06-01";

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

    public async Task<string> ContinueChatAsync(
        ConnectionProfile profile,
        GenerationSettings genSettings,
        List<Message> history,
        string? characterPrompt = null,
        CancellationToken cancellationToken = default)
    {
        var settingsCopy = CloneSettingsForSingleVariant(genSettings);
        var built = BuildChatRequestPayload(profile, settingsCopy, history, characterPrompt, allowMissingUser: true, isContinue: true);

        using var request = CreateHttpRequest(profile, built, stream: false);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorText = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new Exception($"Ошибка API ({(int)response.StatusCode}): {errorText}");
        }

        if (built.IsAnthropic)
        {
            var reply = await ParseAnthropicResponseAsync(response, cancellationToken);
            if (string.IsNullOrEmpty(reply))
                throw new Exception("Сервер ответил успешно, но вернул пустой текст.");
            return reply;
        }

        var result = await response.Content.ReadFromJsonAsync<ChatCompletionResponse>(cancellationToken: cancellationToken);
        var openAiReply = result?.Choices?
            .Select(FormatOpenAiChoice)
            .FirstOrDefault(text => !string.IsNullOrEmpty(text));

        if (string.IsNullOrEmpty(openAiReply))
            throw new Exception("Сервер ответил успешно, но вернул пустой текст.");

        return openAiReply;
    }

    public async Task<string> StreamChatAsync(
        ConnectionProfile profile,
        GenerationSettings genSettings,
        List<Message> history,
        string? characterPrompt,
        Action<string> onContentUpdated,
        CancellationToken cancellationToken = default)
    {
        return await StreamChatCoreAsync(profile, genSettings, history, characterPrompt, isContinue: false, onContentUpdated, cancellationToken);
    }

    public async Task<string> StreamContinueChatAsync(
        ConnectionProfile profile,
        GenerationSettings genSettings,
        List<Message> history,
        string? characterPrompt,
        Action<string> onContentUpdated,
        CancellationToken cancellationToken = default)
    {
        return await StreamChatCoreAsync(profile, genSettings, history, characterPrompt, isContinue: true, onContentUpdated, cancellationToken);
    }

    private async Task<string> StreamChatCoreAsync(
        ConnectionProfile profile,
        GenerationSettings genSettings,
        List<Message> history,
        string? characterPrompt,
        bool isContinue,
        Action<string> onContentUpdated,
        CancellationToken cancellationToken)
    {
        var settingsCopy = CloneSettingsForSingleVariant(genSettings);
        var built = BuildChatRequestPayload(
            profile,
            settingsCopy,
            history,
            characterPrompt,
            allowMissingUser: isContinue,
            isContinue: isContinue);

        using var request = CreateHttpRequest(profile, built, stream: true);
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorText = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new Exception($"Ошибка API ({(int)response.StatusCode}): {errorText}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var finalText = built.IsAnthropic
            ? await ReadAnthropicSseAsync(reader, onContentUpdated, cancellationToken)
            : await ReadOpenAiSseAsync(reader, onContentUpdated, cancellationToken);

        if (string.IsNullOrEmpty(finalText))
            throw new Exception("Сервер завершил поток, но вернул пустой текст.");

        return finalText;
    }

    public PreparedLlmRequestPreview BuildChatRequestPreview(
        ConnectionProfile profile,
        GenerationSettings genSettings,
        List<Message> history,
        string? characterPrompt = null)
    {
        var built = BuildChatRequestPayload(profile, genSettings, history, characterPrompt, allowMissingUser: true, isContinue: false);
        var rawJson = built.IsAnthropic
            ? JsonSerializer.Serialize(built.AnthropicPayload, PrettyJsonOptions)
            : JsonSerializer.Serialize(built.OpenAiPayload, PrettyJsonOptions);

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
            Model = built.IsAnthropic ? built.AnthropicPayload!.Model : built.OpenAiPayload.Model,
            Temperature = built.IsAnthropic
                ? (built.AnthropicPayload!.Temperature ?? 1.0)
                : (built.OpenAiPayload.Temperature ?? 1.0),
            MaxResponseTokens = built.IsAnthropic
                ? built.AnthropicPayload!.MaxTokens
                : (built.OpenAiPayload.MaxCompletionTokens ?? built.OpenAiPayload.MaxTokens),
            MaxContextTokens = genSettings.MaxContextTokens,
            TopP = built.IsAnthropic ? built.AnthropicPayload!.TopP : built.OpenAiPayload.TopP,
            FrequencyPenalty = built.IsAnthropic ? null : built.OpenAiPayload.FrequencyPenalty,
            PresencePenalty = built.IsAnthropic ? null : built.OpenAiPayload.PresencePenalty,
            Seed = built.IsAnthropic ? null : built.OpenAiPayload.Seed,
            VariantsCount = built.IsAnthropic ? 1 : (built.OpenAiPayload.N ?? 1),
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
        var built = BuildChatRequestPayload(profile, genSettings, history, characterPrompt, allowMissingUser: false, isContinue: false);

        using var request = CreateHttpRequest(profile, built, stream: false);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorText = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new Exception($"Ошибка API ({(int)response.StatusCode}): {errorText}");
        }

        if (built.IsAnthropic)
        {
            var reply = await ParseAnthropicResponseAsync(response, cancellationToken);
            if (string.IsNullOrEmpty(reply))
                throw new Exception("Сервер ответил успешно, но вернул пустой текст.");
            return new List<string> { reply };
        }

        var result = await response.Content.ReadFromJsonAsync<ChatCompletionResponse>(cancellationToken: cancellationToken);
        var replies = result?.Choices?
            .Select(FormatOpenAiChoice)
            .Where(text => !string.IsNullOrEmpty(text))
            .Select(text => text!)
            .ToList();

        if (replies is null || replies.Count == 0)
        {
            throw new Exception("Сервер ответил успешно, но вернул пустой текст.");
        }

        return replies;
    }

    private BuiltRequestResult BuildChatRequestPayload(
        ConnectionProfile profile,
        GenerationSettings genSettings,
        List<Message> history,
        string? characterPrompt,
        bool allowMissingUser,
        bool isContinue)
    {
        var isAnthropic = IsAnthropicEndpoint(profile.BaseUrl);
        var normalizedBase = NormalizeBaseUrl(profile.BaseUrl);
        var url = string.IsNullOrWhiteSpace(normalizedBase)
            ? (isAnthropic ? "(Base URL не настроен)/messages" : "(Base URL не настроен)/chat/completions")
            : (isAnthropic ? $"{normalizedBase}/messages" : $"{normalizedBase}/chat/completions");

        var apiMessages = new List<ApiMessage>();
        var inspectedDrafts = new List<(string Role, string Source, string Content)>();

        var historicalSystemMessages = history
            .Where(message => message.Role == MessageRole.System && !string.IsNullOrWhiteSpace(message.Content))
            .Select(message => ChatMacroProcessor.Apply(message.Content.Trim(), genSettings.MacroContext))
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToList();

        var systemSegments = new List<(string Source, string Content)>();
        if (!string.IsNullOrWhiteSpace(genSettings.SystemPrompt))
        {
            var appliedSys = ChatMacroProcessor.Apply(genSettings.SystemPrompt.Trim(), genSettings.MacroContext);
            if (!string.IsNullOrWhiteSpace(appliedSys))
                systemSegments.Add(("Системный промпт и Архив", appliedSys));
        }

        if (!string.IsNullOrWhiteSpace(characterPrompt))
        {
            var appliedChar = ChatMacroProcessor.Apply(characterPrompt.Trim(), genSettings.MacroContext);
            if (!string.IsNullOrWhiteSpace(appliedChar))
                systemSegments.Add(("Карточка персонажа", appliedChar));
        }

        for (var i = 0; i < historicalSystemMessages.Count; i++)
            systemSegments.Add(($"Системное сообщение чата #{i + 1}", historicalSystemMessages[i]));

        var systemContent = string.Join(
            Environment.NewLine + Environment.NewLine,
            systemSegments.Select(s => s.Content));

        if (systemSegments.Count > 0)
        {
            if (genSettings.MergeSystemMessages || isAnthropic)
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
            .Select(i => i with { Content = ChatMacroProcessor.Apply(i.Content, genSettings.MacroContext).Trim() })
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

        var trimmedHistory = TrimHistoryToContext(
            conversationHistory,
            genSettings,
            systemContent,
            systemSegments.Count,
            injections);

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

        var charSpeaker = string.IsNullOrWhiteSpace(genSettings.MacroContext.CharacterName) ? "Персонаж" : genSettings.MacroContext.CharacterName.Trim();
        var userSpeaker = string.IsNullOrWhiteSpace(genSettings.MacroContext.UserName) ? "Пользователь" : genSettings.MacroContext.UserName.Trim();

        var historyMessages = new List<ApiMessage>();
        var historyDrafts = new List<(string Role, string Source, string Content)>();
        for (var idx = 0; idx < trimmedHistory.Count; idx++)
        {
            var m = trimmedHistory[idx];
            if (string.IsNullOrWhiteSpace(m.Content))
                continue;

            var role = m.Role switch
            {
                MessageRole.System => "system",
                MessageRole.User => "user",
                MessageRole.Assistant => "assistant",
                _ => "user"
            };

            var appliedContent = ChatMacroProcessor.Apply(m.Content, genSettings.MacroContext);
            var isPrefillTrailing = isContinue && genSettings.ContinuePrefill && idx == trimmedHistory.Count - 1 && m.Role == MessageRole.Assistant;
            var formattedContent = ApplyCharacterNameInsertion(
                appliedContent,
                m.Role == MessageRole.User ? userSpeaker : charSpeaker,
                genSettings.CharacterNameInsertion,
                isPrefillTrailing);

            var seqTag = m.SequenceNumber > 0 ? $" #{m.SequenceNumber}" : " (симуляция)";
            var pinTag = m.IsPinned ? " · закреплено" : string.Empty;
            var src = m.Role == MessageRole.User
                ? $"История · Игрок{seqTag}{pinTag}"
                : $"История · Персонаж{seqTag}{pinTag}";

            historyMessages.Add(new ApiMessage { Role = role, Content = formattedContent });
            historyDrafts.Add((role, src, formattedContent));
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

        if (isContinue)
        {
            if (genSettings.ContinuePrefill)
            {
                var lastAssistantIdx = apiMessages.FindLastIndex(m => m.Role == "assistant");
                if (lastAssistantIdx >= 0)
                {
                    if (lastAssistantIdx != apiMessages.Count - 1)
                    {
                        var assistantMsg = apiMessages[lastAssistantIdx];
                        apiMessages.RemoveAt(lastAssistantIdx);
                        apiMessages.Add(assistantMsg);
                    }

                    var postfix = ResolveContinuePostfix(genSettings.ContinuePostfix);
                    if (!isAnthropic && !string.IsNullOrEmpty(postfix) && !apiMessages[^1].Content.EndsWith(postfix, StringComparison.Ordinal))
                    {
                        apiMessages[^1].Content += postfix;
                    }
                    else if (isAnthropic)
                    {
                        apiMessages[^1].Content = apiMessages[^1].Content.TrimEnd();
                    }
                }
            }
            else
            {
                const string continueInstruction = "Продолжи своё предыдущее сообщение точно с того места, где оно остановилось. Не повторяй уже написанный текст и сохраняй стиль и формат.";
                var continueRole = isAnthropic ? "user" : "system";
                apiMessages.Add(new ApiMessage { Role = continueRole, Content = continueInstruction });
                inspectedDrafts.Add((continueRole, "Инструкция продолжения", continueInstruction));
            }
        }

        var warning = string.Empty;
        if (!apiMessages.Any(message => message.Role == "user" && !string.IsNullOrWhiteSpace(message.Content)))
        {
            if (!allowMissingUser)
                throw new InvalidOperationException("Запрос не содержит пользовательского сообщения. Повторите отправку.");

            warning = "В истории пока нет пользовательского сообщения — введите фразу в поле «Симулировать ввод» выше или отправьте реплику в чат.";
        }

        var model = string.IsNullOrWhiteSpace(profile.ModelName) ? "default" : profile.ModelName.Trim();
        var maxTokens = genSettings.MaxTokens > 0 ? genSettings.MaxTokens : (int?)null;
        var useMaxCompletionTokens = UsesMaxCompletionTokens(model);
        var effort = genSettings.RequestReasoning ? MapReasoningEffort(genSettings.ReasoningEffort) : null;
        var logitBias = isAnthropic ? null : ParseLogitBias(genSettings.LogitBiasData);

        var openAiPayload = new ChatCompletionRequest
        {
            Model = model,
            Messages = apiMessages,
            Stream = false,
            Temperature = genSettings.Temperature,
            MaxTokens = useMaxCompletionTokens ? null : maxTokens,
            MaxCompletionTokens = useMaxCompletionTokens ? maxTokens : null,
            TopP = Math.Abs(genSettings.TopP - 1) < 1e-9 ? null : genSettings.TopP,
            FrequencyPenalty = genSettings.FrequencyPenalty == 0 ? null : genSettings.FrequencyPenalty,
            PresencePenalty = genSettings.PresencePenalty == 0 ? null : genSettings.PresencePenalty,
            Seed = genSettings.Seed >= 0 ? genSettings.Seed : null,
            N = genSettings.SwipesPerGeneration > 1 ? genSettings.SwipesPerGeneration : null,
            ReasoningEffort = effort,
            LogitBias = logitBias
        };

        AnthropicMessagesRequest? anthropicPayload = null;
        if (isAnthropic)
        {
            anthropicPayload = BuildAnthropicPayload(apiMessages, model, genSettings, effort, isContinue);
        }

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

        return new BuiltRequestResult(
            url,
            isAnthropic,
            openAiPayload,
            anthropicPayload,
            inspected,
            conversationHistory.Count,
            trimmedHistory.Count,
            warning);
    }

    private static AnthropicMessagesRequest BuildAnthropicPayload(
        List<ApiMessage> apiMessages,
        string model,
        GenerationSettings genSettings,
        string? mappedEffort,
        bool isContinue)
    {
        var systemParts = apiMessages
            .Where(m => string.Equals(m.Role, "system", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(m.Content))
            .Select(m => m.Content.Trim())
            .ToList();
        var systemText = systemParts.Count > 0
            ? string.Join(Environment.NewLine + Environment.NewLine, systemParts)
            : null;

        // Автослияние подряд идущих сообщений одной роли (требование Anthropic Messages API)
        var mergedMessages = new List<ApiMessage>();
        foreach (var msg in apiMessages)
        {
            if (string.Equals(msg.Role, "system", StringComparison.OrdinalIgnoreCase))
                continue;

            var normalizedRole = string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? "assistant"
                : "user";
            var content = isContinue && genSettings.ContinuePrefill && normalizedRole == "assistant"
                ? msg.Content.TrimEnd()
                : msg.Content;

            if (string.IsNullOrWhiteSpace(content))
                continue;

            if (mergedMessages.Count > 0 && mergedMessages[^1].Role == normalizedRole)
            {
                mergedMessages[^1].Content = $"{mergedMessages[^1].Content}{Environment.NewLine}{Environment.NewLine}{content}";
            }
            else
            {
                mergedMessages.Add(new ApiMessage { Role = normalizedRole, Content = content });
            }
        }

        // Anthropic требует, чтобы первым сообщением в массиве было user
        if (mergedMessages.Count > 0 && mergedMessages[0].Role != "user")
        {
            mergedMessages.Insert(0, new ApiMessage
            {
                Role = "user",
                Content = "(Начало диалога)"
            });
        }

        var maxTokens = genSettings.MaxTokens > 0 ? genSettings.MaxTokens : 4096;
        AnthropicThinkingConfig? thinking = null;
        double? temperature = Math.Clamp(genSettings.Temperature, 0.0, 1.0);
        double? topP = null;

        if (genSettings.RequestReasoning)
        {
            var budget = mappedEffort switch
            {
                "low" => 2048,
                "medium" => 8192,
                "high" => 16384,
                _ => 4096
            };

            if (maxTokens <= budget)
            {
                maxTokens = budget + 2048;
            }

            thinking = new AnthropicThinkingConfig
            {
                Type = "enabled",
                BudgetTokens = budget
            };
            // Для Anthropic thinking-режима температура должна быть 1.0, а top_p не передаётся
            temperature = 1.0;
            topP = null;
        }
        else if (Math.Abs(genSettings.TopP - 1.0) >= 1e-9 && Math.Abs(genSettings.TopP - 0.90) >= 1e-9)
        {
            // Claude 4+ не допускает одновременной передачи temperature и top_p
            // Если пользователь явно настроил нестандартный top_p, оставляем температуру в приоритете или null?
            // Сохраняем temperature и не отправляем конфликтующий top_p, если temperature задана.
            topP = null;
        }

        return new AnthropicMessagesRequest
        {
            Model = model,
            MaxTokens = maxTokens,
            System = systemText,
            Messages = mergedMessages,
            Stream = false,
            Temperature = temperature,
            TopP = topP,
            Thinking = thinking
        };
    }

    private static HttpRequestMessage CreateHttpRequest(ConnectionProfile profile, BuiltRequestResult built, bool stream)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, built.Url);
        var apiKey = (profile.ApiKey ?? string.Empty).Trim();

        if (built.IsAnthropic)
        {
            if (!string.IsNullOrWhiteSpace(apiKey))
                request.Headers.Add("x-api-key", apiKey);
            request.Headers.Add("anthropic-version", AnthropicApiVersion);

            var payload = built.AnthropicPayload!;
            payload.Stream = stream;
            request.Content = JsonContent.Create(payload);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(apiKey))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            var payload = built.OpenAiPayload;
            payload.Stream = stream;
            request.Content = JsonContent.Create(payload);
        }

        return request;
    }

    private static async Task<string> ParseAnthropicResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;

        if (!root.TryGetProperty("content", out var contentArr) || contentArr.ValueKind != JsonValueKind.Array)
            return string.Empty;

        var thinkingSb = new StringBuilder();
        var textSb = new StringBuilder();

        foreach (var block in contentArr.EnumerateArray())
        {
            var type = block.TryGetProperty("type", out var typeEl) ? typeEl.GetString() : null;
            if (string.Equals(type, "thinking", StringComparison.OrdinalIgnoreCase))
            {
                if (block.TryGetProperty("thinking", out var thinkEl) && thinkEl.ValueKind == JsonValueKind.String)
                    thinkingSb.Append(thinkEl.GetString());
            }
            else if (string.Equals(type, "text", StringComparison.OrdinalIgnoreCase))
            {
                if (block.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
                    textSb.Append(textEl.GetString());
            }
        }

        return CombineThinkingAndContent(thinkingSb.ToString(), textSb.ToString());
    }

    private static async Task<string> ReadOpenAiSseAsync(
        StreamReader reader,
        Action<string> onContentUpdated,
        CancellationToken cancellationToken)
    {
        var thinkingSb = new StringBuilder();
        var contentSb = new StringBuilder();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
                break;

            if (line.Length == 0 || line.StartsWith(':'))
                continue;

            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                continue;

            var data = line[5..].Trim();
            if (data == "[DONE]")
                break;

            if (string.IsNullOrWhiteSpace(data))
                continue;

            try
            {
                using var doc = JsonDocument.Parse(data);
                var root = doc.RootElement;

                if (root.TryGetProperty("error", out var errorEl) && errorEl.ValueKind != JsonValueKind.Null)
                {
                    var errMsg = errorEl.ValueKind == JsonValueKind.Object && errorEl.TryGetProperty("message", out var msgEl)
                        ? msgEl.GetString()
                        : errorEl.GetRawText();
                    throw new Exception($"Ошибка потока API: {errMsg}");
                }

                if (!root.TryGetProperty("choices", out var choicesEl) || choicesEl.ValueKind != JsonValueKind.Array || choicesEl.GetArrayLength() == 0)
                    continue;

                var firstChoice = choicesEl[0];
                var changed = false;

                if (firstChoice.TryGetProperty("delta", out var deltaEl) && deltaEl.ValueKind == JsonValueKind.Object)
                {
                    var rChunk = GetStringProp(deltaEl, "reasoning_content") ?? GetStringProp(deltaEl, "reasoning");
                    if (!string.IsNullOrEmpty(rChunk))
                    {
                        thinkingSb.Append(rChunk);
                        changed = true;
                    }

                    var cChunk = GetStringProp(deltaEl, "content");
                    if (!string.IsNullOrEmpty(cChunk))
                    {
                        contentSb.Append(cChunk);
                        changed = true;
                    }
                }
                else if (firstChoice.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.Object)
                {
                    var rFull = GetStringProp(msgEl, "reasoning_content") ?? GetStringProp(msgEl, "reasoning");
                    if (!string.IsNullOrEmpty(rFull))
                    {
                        thinkingSb.Append(rFull);
                        changed = true;
                    }

                    var cFull = GetStringProp(msgEl, "content");
                    if (!string.IsNullOrEmpty(cFull))
                    {
                        contentSb.Append(cFull);
                        changed = true;
                    }
                }

                if (changed)
                {
                    onContentUpdated(CombineThinkingAndContent(thinkingSb.ToString(), contentSb.ToString()));
                }
            }
            catch (JsonException)
            {
                // Игнорируем неполные/служебные SSE-события
            }
        }

        return CombineThinkingAndContent(thinkingSb.ToString(), contentSb.ToString());
    }

    private static async Task<string> ReadAnthropicSseAsync(
        StreamReader reader,
        Action<string> onContentUpdated,
        CancellationToken cancellationToken)
    {
        var thinkingSb = new StringBuilder();
        var contentSb = new StringBuilder();
        var currentEvent = string.Empty;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
                break;

            if (line.Length == 0)
            {
                currentEvent = string.Empty;
                continue;
            }

            if (line.StartsWith("event:", StringComparison.OrdinalIgnoreCase))
            {
                currentEvent = line[6..].Trim();
                continue;
            }

            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                continue;

            var data = line[5..].Trim();
            if (string.IsNullOrWhiteSpace(data))
                continue;

            try
            {
                using var doc = JsonDocument.Parse(data);
                var root = doc.RootElement;
                var type = GetStringProp(root, "type") ?? currentEvent;

                if (string.Equals(type, "error", StringComparison.OrdinalIgnoreCase))
                {
                    var errMsg = root.TryGetProperty("error", out var errObj) && errObj.TryGetProperty("message", out var mEl)
                        ? mEl.GetString()
                        : data;
                    throw new Exception($"Ошибка потока Anthropic: {errMsg}");
                }

                if (string.Equals(type, "message_stop", StringComparison.OrdinalIgnoreCase))
                    break;

                if (string.Equals(type, "content_block_delta", StringComparison.OrdinalIgnoreCase) &&
                    root.TryGetProperty("delta", out var deltaEl) &&
                    deltaEl.ValueKind == JsonValueKind.Object)
                {
                    var deltaType = GetStringProp(deltaEl, "type");
                    var changed = false;

                    if (string.Equals(deltaType, "thinking_delta", StringComparison.OrdinalIgnoreCase))
                    {
                        var tChunk = GetStringProp(deltaEl, "thinking");
                        if (!string.IsNullOrEmpty(tChunk))
                        {
                            thinkingSb.Append(tChunk);
                            changed = true;
                        }
                    }
                    else if (string.Equals(deltaType, "text_delta", StringComparison.OrdinalIgnoreCase))
                    {
                        var cChunk = GetStringProp(deltaEl, "text");
                        if (!string.IsNullOrEmpty(cChunk))
                        {
                            contentSb.Append(cChunk);
                            changed = true;
                        }
                    }

                    if (changed)
                    {
                        onContentUpdated(CombineThinkingAndContent(thinkingSb.ToString(), contentSb.ToString()));
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        return CombineThinkingAndContent(thinkingSb.ToString(), contentSb.ToString());
    }

    private static string? FormatOpenAiChoice(Choice choice)
    {
        var content = choice.Message?.Content ?? string.Empty;
        var reasoning = choice.Message?.ReasoningContent ?? choice.Message?.Reasoning ?? string.Empty;
        var combined = CombineThinkingAndContent(reasoning, content);
        return string.IsNullOrEmpty(combined) ? null : combined;
    }

    private static string CombineThinkingAndContent(string? thinking, string? content)
    {
        var hasThink = !string.IsNullOrWhiteSpace(thinking);
        var hasContent = !string.IsNullOrEmpty(content);

        if (!hasThink)
            return content ?? string.Empty;

        var trimmedContent = content ?? string.Empty;
        if (trimmedContent.TrimStart().StartsWith("<think>", StringComparison.OrdinalIgnoreCase))
            return trimmedContent;

        var thinkBlock = $"<think>\n{thinking!.Trim()}\n</think>";
        return hasContent ? $"{thinkBlock}\n\n{trimmedContent}" : thinkBlock;
    }

    private static string? GetStringProp(JsonElement obj, string propertyName)
    {
        return obj.ValueKind == JsonValueKind.Object &&
               obj.TryGetProperty(propertyName, out var prop) &&
               prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static GenerationSettings CloneSettingsForSingleVariant(GenerationSettings s) => new()
    {
        Id = s.Id,
        Temperature = s.Temperature,
        MaxTokens = s.MaxTokens,
        MaxContextTokens = s.MaxContextTokens,
        UncapContext = s.UncapContext,
        SwipesPerGeneration = 1,
        StreamResponse = s.StreamResponse,
        TopP = s.TopP,
        FrequencyPenalty = s.FrequencyPenalty,
        PresencePenalty = s.PresencePenalty,
        Seed = s.Seed,
        CharacterNameInsertion = s.CharacterNameInsertion,
        ContinuePostfix = s.ContinuePostfix,
        ContinuePrefill = s.ContinuePrefill,
        MergeSystemMessages = s.MergeSystemMessages,
        EnableTools = s.EnableTools,
        InterleavedThinking = s.InterleavedThinking,
        SendInlineMedia = s.SendInlineMedia,
        InlineImageQuality = s.InlineImageQuality,
        RequestReasoning = s.RequestReasoning,
        ReasoningEffort = s.ReasoningEffort,
        Verbosity = s.Verbosity,
        LogitBiasPreset = s.LogitBiasPreset,
        LogitBiasData = s.LogitBiasData,
        EnableMediaSending = s.EnableMediaSending,
        AllowModelMedia = s.AllowModelMedia,
        EnableInlineImageGeneration = s.EnableInlineImageGeneration,
        EnableHtmlGeneration = s.EnableHtmlGeneration,
        HtmlAggressiveness = s.HtmlAggressiveness,
        HtmlGenerationMode = s.HtmlGenerationMode,
        SystemPrompt = s.SystemPrompt,
        Injections = s.Injections.ToList(),
        CharacterPromptTemplate = s.CharacterPromptTemplate,
        PostHistoryInstruction = s.PostHistoryInstruction,
        PostHistoryRole = s.PostHistoryRole,
        PostHistoryDepth = s.PostHistoryDepth
    };

    public static string ResolveContinuePostfix(string? option) => (option ?? string.Empty).Trim() switch
    {
        "(Новая строка)" => "\n",
        "(Двойная новая строка)" => "\n\n",
        "(Нет)" => string.Empty,
        _ => " "
    };

    private static string ApplyCharacterNameInsertion(
        string content,
        string speakerName,
        string? mode,
        bool isPrefillTrailing)
    {
        if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(speakerName))
            return content;

        var trimmedMode = (mode ?? string.Empty).Trim();
        if (trimmedMode == "(В квадратных скобках)")
        {
            var prefix = $"[{speakerName}]: ";
            return content.TrimStart().StartsWith($"[{speakerName}]", StringComparison.OrdinalIgnoreCase)
                ? content
                : $"{prefix}{content}";
        }

        if (trimmedMode == "(В XML-тегах)")
        {
            var tag = Regex.Replace(speakerName.Trim(), @"[^A-Za-zА-Яа-яЁё0-9_-]", "_");
            if (string.IsNullOrWhiteSpace(tag) || char.IsDigit(tag[0]))
                tag = $"char_{tag}";
            if (content.TrimStart().StartsWith($"<{tag}>", StringComparison.OrdinalIgnoreCase))
                return content;
            return isPrefillTrailing
                ? $"<{tag}>\n{content}"
                : $"<{tag}>\n{content}\n</{tag}>";
        }

        return content;
    }

    private static string? MapReasoningEffort(string? effort) => (effort ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "низкое" or "low" => "low",
        "среднее" or "medium" => "medium",
        "высокое" or "high" => "high",
        _ => null
    };

    private static bool UsesMaxCompletionTokens(string? model)
    {
        if (string.IsNullOrWhiteSpace(model))
            return false;

        var normalized = model.Trim().ToLowerInvariant();
        var slashIdx = normalized.LastIndexOf('/');
        if (slashIdx >= 0 && slashIdx + 1 < normalized.Length)
            normalized = normalized[(slashIdx + 1)..];

        return normalized == "o1" || normalized.StartsWith("o1-", StringComparison.Ordinal)
            || normalized == "o3" || normalized.StartsWith("o3-", StringComparison.Ordinal)
            || normalized == "o4" || normalized.StartsWith("o4-", StringComparison.Ordinal)
            || normalized == "gpt-5" || normalized.StartsWith("gpt-5-", StringComparison.Ordinal)
            || normalized.StartsWith("gpt-5.", StringComparison.Ordinal);
    }

    private static Dictionary<string, double>? ParseLogitBias(string? rawData)
    {
        if (string.IsNullOrWhiteSpace(rawData))
            return null;

        var trimmed = rawData.Trim();
        if (trimmed == "[]" || trimmed == "{}")
            return null;

        try
        {
            using var doc = JsonDocument.Parse(trimmed, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });

            var result = new Dictionary<string, double>(StringComparer.Ordinal);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out var bias))
                    {
                        result[prop.Name.Trim()] = Math.Clamp(bias, -100.0, 100.0);
                    }
                    else if (prop.Value.ValueKind == JsonValueKind.String &&
                             double.TryParse(prop.Value.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedBias))
                    {
                        result[prop.Name.Trim()] = Math.Clamp(parsedBias, -100.0, 100.0);
                    }
                }
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var idNum))
                    {
                        result[idNum.ToString(CultureInfo.InvariantCulture)] = -100.0;
                    }
                    else if (item.ValueKind == JsonValueKind.String)
                    {
                        var idStr = item.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(idStr))
                            result[idStr] = -100.0;
                    }
                }
            }

            return result.Count > 0 ? result : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsAnthropicEndpoint(string? rawBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(rawBaseUrl))
            return false;

        var trimmed = rawBaseUrl.Trim().TrimEnd('/');
        return trimmed.Contains("api.anthropic.com", StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith("/messages", StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeBaseUrl(string? rawBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(rawBaseUrl))
            return string.Empty;

        var baseUrl = rawBaseUrl.Trim().TrimEnd('/');
        var suffixes = new[] { "/chat/completions", "/completions", "/messages", "/embeddings", "/models" };
        bool stripped;
        do
        {
            stripped = false;
            foreach (var suffix in suffixes)
            {
                if (baseUrl.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    baseUrl = baseUrl[..^suffix.Length].TrimEnd('/');
                    stripped = true;
                    break;
                }
            }
        }
        while (stripped);

        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
        {
            var path = uri.AbsolutePath.TrimEnd('/');
            if (string.IsNullOrEmpty(path) &&
                (uri.Host.Equals("api.anthropic.com", StringComparison.OrdinalIgnoreCase) ||
                 uri.Host.Equals("api.openai.com", StringComparison.OrdinalIgnoreCase)))
            {
                baseUrl = $"{baseUrl}/v1";
            }
        }

        return baseUrl;
    }

    private sealed record BuiltRequestResult(
        string Url,
        bool IsAnthropic,
        ChatCompletionRequest OpenAiPayload,
        AnthropicMessagesRequest? AnthropicPayload,
        List<InspectedApiMessage> InspectedMessages,
        int TotalConversationCount,
        int IncludedConversationCount,
        string Warning);

    private static List<Message> TrimHistoryToContext(
        List<Message> history,
        GenerationSettings settings,
        string? systemPrompt,
        int systemSegmentCount,
        IReadOnlyList<PromptInjection> injections)
    {
        history = history.Where(message => !string.IsNullOrWhiteSpace(message.Content)).ToList();
        if (settings.MaxContextTokens <= 0)
            return history;

        var effectiveContextLimit = settings.UncapContext
            ? settings.MaxContextTokens
            : Math.Min(settings.MaxContextTokens, 128_000);

        var systemHeaderTokens = Math.Max(0, systemSegmentCount) * 4;
        var injectionTokens = injections.Sum(i => EstimateTokens(i.Content) + 4);
        var reservedTokens = EstimateTokens(systemPrompt)
            + systemHeaderTokens
            + injectionTokens
            + Math.Max(0, settings.MaxTokens);

        var availableTokens = effectiveContextLimit - reservedTokens;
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
                    var maxCharacters = Math.Max(0, (int)Math.Floor((availableTokens - 4) * 3.5));
                    if (maxCharacters > 0)
                    {
                        var content = message.Content;
                        if (content.Length > maxCharacters)
                        {
                            var startIdx = content.Length - maxCharacters;
                            if (startIdx < content.Length && char.IsLowSurrogate(content[startIdx]))
                                startIdx++;
                            content = startIdx < content.Length ? "…" + content[startIdx..] : string.Empty;
                        }

                        if (!string.IsNullOrWhiteSpace(content))
                        {
                            selected.Add(new Message
                            {
                                Id = message.Id,
                                ChatId = message.ChatId,
                                Role = message.Role,
                                Content = content,
                                SequenceNumber = message.SequenceNumber,
                                CreatedAt = message.CreatedAt,
                                IsPinned = message.IsPinned
                            });
                        }
                    }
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
        var isAnthropic = IsAnthropicEndpoint(profile.BaseUrl);
        var baseUrl = NormalizeBaseUrl(profile.BaseUrl);
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("Не указан Base URL.");

        var url = $"{baseUrl}/models";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        var apiKey = (profile.ApiKey ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            if (isAnthropic)
            {
                request.Headers.Add("x-api-key", apiKey);
                request.Headers.Add("anthropic-version", AnthropicApiVersion);
            }
            else
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }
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

    /// <summary>Лёгкий служебный вызов chat/completions или /v1/messages (для автосаммари и извлечения фактов).</summary>
    public async Task<string> SendRawCompletionAsync(
        ConnectionProfile profile,
        string systemPrompt,
        string userPrompt,
        double temperature = 0.25,
        int maxTokens = 900,
        string? modelOverride = null,
        CancellationToken cancellationToken = default)
    {
        var isAnthropic = IsAnthropicEndpoint(profile.BaseUrl);
        var baseUrl = NormalizeBaseUrl(profile.BaseUrl);
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("Не указан Base URL для служебной модели памяти.");

        var url = isAnthropic ? $"{baseUrl}/messages" : $"{baseUrl}/chat/completions";
        var model = !string.IsNullOrWhiteSpace(modelOverride)
            ? modelOverride.Trim()
            : (string.IsNullOrWhiteSpace(profile.ModelName) ? "default" : profile.ModelName.Trim());

        var apiKey = (profile.ApiKey ?? string.Empty).Trim();
        using var request = new HttpRequestMessage(HttpMethod.Post, url);

        if (isAnthropic)
        {
            if (!string.IsNullOrWhiteSpace(apiKey))
                request.Headers.Add("x-api-key", apiKey);
            request.Headers.Add("anthropic-version", AnthropicApiVersion);

            var anthropicPayload = new AnthropicMessagesRequest
            {
                Model = model,
                MaxTokens = Math.Max(200, maxTokens),
                System = string.IsNullOrWhiteSpace(systemPrompt) ? null : systemPrompt,
                Messages = new List<ApiMessage>
                {
                    new() { Role = "user", Content = userPrompt }
                },
                Stream = false,
                Temperature = Math.Clamp(temperature, 0.0, 1.0)
            };
            request.Content = JsonContent.Create(anthropicPayload);

            using var anthropicResp = await _httpClient.SendAsync(request, cancellationToken);
            if (!anthropicResp.IsSuccessStatusCode)
            {
                var errorText = await anthropicResp.Content.ReadAsStringAsync(cancellationToken);
                throw new Exception($"Ошибка API памяти ({(int)anthropicResp.StatusCode}): {errorText}");
            }

            var anthropicReply = await ParseAnthropicResponseAsync(anthropicResp, cancellationToken);
            if (string.IsNullOrWhiteSpace(anthropicReply))
                throw new Exception("Служебная модель памяти вернула пустой ответ.");

            return anthropicReply.Trim();
        }

        if (!string.IsNullOrWhiteSpace(apiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var useMaxCompletionTokens = UsesMaxCompletionTokens(model);
        var payload = new ChatCompletionRequest
        {
            Model = model,
            Stream = false,
            Temperature = temperature,
            MaxTokens = useMaxCompletionTokens ? null : maxTokens,
            MaxCompletionTokens = useMaxCompletionTokens ? maxTokens : null,
            Messages = new List<ApiMessage>
            {
                new() { Role = "system", Content = systemPrompt },
                new() { Role = "user", Content = userPrompt }
            }
        };
        request.Content = JsonContent.Create(payload);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorText = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new Exception($"Ошибка API памяти ({(int)response.StatusCode}): {errorText}");
        }

        var result = await response.Content.ReadFromJsonAsync<ChatCompletionResponse>(cancellationToken: cancellationToken);
        var reply = result?.Choices?.Select(FormatOpenAiChoice).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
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

        var baseUrl = NormalizeBaseUrl(profile.BaseUrl);
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("Не указан Base URL для эндпоинта эмбеддингов.");

        var url = $"{baseUrl}/embeddings";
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
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Temperature { get; set; } = 0.7;

        [JsonPropertyName("max_tokens")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? MaxTokens { get; set; }

        [JsonPropertyName("max_completion_tokens")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? MaxCompletionTokens { get; set; }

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

        [JsonPropertyName("reasoning_effort")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ReasoningEffort { get; set; }

        [JsonPropertyName("logit_bias")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, double>? LogitBias { get; set; }
    }

    private class AnthropicMessagesRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("max_tokens")]
        public int MaxTokens { get; set; } = 4096;

        [JsonPropertyName("system")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? System { get; set; }

        [JsonPropertyName("messages")]
        public List<ApiMessage> Messages { get; set; } = new();

        [JsonPropertyName("stream")]
        public bool Stream { get; set; }

        [JsonPropertyName("temperature")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Temperature { get; set; }

        [JsonPropertyName("top_p")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? TopP { get; set; }

        [JsonPropertyName("thinking")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public AnthropicThinkingConfig? Thinking { get; set; }
    }

    private class AnthropicThinkingConfig
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "enabled";

        [JsonPropertyName("budget_tokens")]
        public int BudgetTokens { get; set; } = 4096;
    }

    private class ApiMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;

        [JsonPropertyName("reasoning_content")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ReasoningContent { get; set; }

        [JsonPropertyName("reasoning")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Reasoning { get; set; }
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
