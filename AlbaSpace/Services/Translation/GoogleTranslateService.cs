using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace AlbaSpace.Services;

public sealed class GoogleTranslateService
{
    private const int MaxChunkLength = 4000;
    private const string RpcId = "MkEWBc";

    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    public async Task<string> TranslateToRussianAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text;

        var translated = new StringBuilder(text.Length);
        foreach (var (chunk, separator) in SplitIntoChunks(text))
        {
            if (!string.IsNullOrWhiteSpace(chunk))
                translated.Append(await TranslateChunkToRussianAsync(chunk));
            else
                translated.Append(chunk);

            translated.Append(separator);
        }

        return translated.ToString();
    }

    private static async Task<string> TranslateChunkToRussianAsync(string text)
    {
        var innerRequest = JsonSerializer.Serialize(new object?[]
        {
            new object?[] { text, "auto", "ru", false },
            new object?[] { null }
        });
        var requestPayload = JsonSerializer.Serialize(new object?[]
        {
            new object?[]
            {
                new object?[] { RpcId, innerRequest, null, "0" }
            }
        });
        var requestBody = $"f.req={Uri.EscapeDataString(requestPayload)}&";
        var endpoint = new Uri(
            "https://translate.google.com/_/TranslateWebserverUi/data/batchexecute" +
            $"?rpcids={RpcId}&source-path=%2F&f.sid=&bl=&hl=en-US&soc-app=1&soc-platform=1&soc-device=1&_reqid={Random.Shared.Next(1000, 10000)}&rt=c");

        using var content = new StringContent(requestBody, Encoding.UTF8, "application/x-www-form-urlencoded");
        using var response = await HttpClient.PostAsync(endpoint, content);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new HttpRequestException("Google Translate временно ограничил частоту запросов (HTTP 429). Попробуйте позже.");

            throw new HttpRequestException(
                $"Google Translate вернул ошибку HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
        }

        var responseBody = await response.Content.ReadAsStringAsync();
        var translation = ParseBatchResponse(responseBody);
        if (string.IsNullOrWhiteSpace(translation))
            throw new InvalidOperationException("Google Translate вернул пустой перевод.");

        return translation;
    }

    private static string ParseBatchResponse(string responseBody)
    {
        var body = responseBody.TrimStart();
        if (body.StartsWith(")]}'", StringComparison.Ordinal))
        {
            var firstLineBreak = body.IndexOf('\n');
            body = firstLineBreak >= 0 ? body[(firstLineBreak + 1)..] : body[4..];
        }

        foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var jsonLine = line.Trim();
            if (!jsonLine.StartsWith('['))
                continue;

            using var batchDocument = JsonDocument.Parse(jsonLine);
            foreach (var entry in batchDocument.RootElement.EnumerateArray())
            {
                if (!TryGetArrayElement(entry, 0, out var type) ||
                    type.ValueKind != JsonValueKind.String ||
                    type.GetString() != "wrb.fr")
                {
                    continue;
                }

                if (!TryGetArrayElement(entry, 2, out var translationJson) ||
                    translationJson.ValueKind != JsonValueKind.String)
                {
                    throw new InvalidOperationException("Google Translate вернул ответ без данных перевода.");
                }

                using var translationDocument = JsonDocument.Parse(translationJson.GetString()!);
                return ExtractTranslatedText(translationDocument.RootElement);
            }
        }

        throw new InvalidOperationException("Не удалось разобрать ответ Google Translate.");
    }

    private static string ExtractTranslatedText(JsonElement translation)
    {
        if (!TryGetArrayElement(translation, 1, out var translationData) ||
            !TryGetArrayElement(translationData, 0, out var firstSentence) ||
            !TryGetArrayElement(firstSentence, 0, out var translatedSentence))
        {
            throw new InvalidOperationException("Google Translate вернул ответ в неизвестном формате.");
        }

        if (TryGetArrayElement(translatedSentence, 5, out var translatedSegments) &&
            translatedSegments.ValueKind == JsonValueKind.Array)
        {
            var parts = new List<string>();
            foreach (var segment in translatedSegments.EnumerateArray())
            {
                if (TryGetArrayElement(segment, 0, out var part) && part.ValueKind == JsonValueKind.String)
                    parts.Add(part.GetString()!);
            }

            if (parts.Count > 0)
                return string.Join(" ", parts);
        }

        if (TryGetArrayElement(translatedSentence, 0, out var originalText) &&
            originalText.ValueKind == JsonValueKind.String)
        {
            return originalText.GetString()!;
        }

        throw new InvalidOperationException("Google Translate вернул ответ без переведённого текста.");
    }

    private static bool TryGetArrayElement(JsonElement parent, int index, out JsonElement value)
    {
        if (parent.ValueKind == JsonValueKind.Array && parent.GetArrayLength() > index)
        {
            value = parent[index];
            return true;
        }

        value = default;
        return false;
    }

    private static IEnumerable<(string Text, string Separator)> SplitIntoChunks(string text)
    {
        var start = 0;
        while (start < text.Length)
        {
            var end = Math.Min(start + MaxChunkLength, text.Length);
            if (end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
                end--;

            if (end < text.Length)
            {
                var minBoundary = start + MaxChunkLength / 2;
                var boundary = -1;
                for (var index = end - 1; index >= minBoundary; index--)
                {
                    if (char.IsWhiteSpace(text[index]))
                    {
                        boundary = index;
                        break;
                    }
                }

                if (boundary > start)
                {
                    var separatorEnd = boundary;
                    while (separatorEnd < text.Length && char.IsWhiteSpace(text[separatorEnd]))
                        separatorEnd++;

                    yield return (text[start..boundary], text[boundary..separatorEnd]);
                    start = separatorEnd;
                    continue;
                }
            }

            yield return (text[start..end], string.Empty);
            start = end;
        }
    }
}
