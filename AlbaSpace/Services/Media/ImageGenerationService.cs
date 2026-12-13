using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public sealed class ImageGenerationService
{
    private const int MaxImageBytes = 30_000_000;
    private const int MaxJsonBytes = 45_000_000;
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromMinutes(10) };

    public async Task<string> GenerateImageAsync(
        GenerationSettings settings,
        InlineImageInstruction instruction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(instruction);
        if (string.IsNullOrWhiteSpace(settings.ImageGenerationModel))
            throw new InvalidOperationException("Укажите модель генератора изображений.");
        var provider = NormalizeProvider(settings.ImageGenerationProvider);
        var prompt = BuildPrompt(settings, instruction, provider != "naistera");
        using var response = provider switch
        {
            "openrouter" => await GenerateOpenRouterAsync(settings, instruction, prompt, cancellationToken),
            "gemini" => await GenerateGeminiAsync(settings, instruction, prompt, cancellationToken),
            "naistera" => await GenerateNaisteraAsync(settings, instruction, prompt, cancellationToken),
            "openai" => await GenerateOpenAiCompatibleAsync(settings, instruction, prompt, cancellationToken),
            _ => throw new InvalidOperationException("Этот генератор не поддерживает автоматическую inline-генерацию. Используйте OpenAI-compatible API, OpenRouter или Naistera.")
        };

        var imageValue = FindImageValue(response.RootElement);
        if (string.IsNullOrWhiteSpace(imageValue))
            throw new InvalidOperationException("Провайдер завершил запрос, но не вернул изображение.");
        return await StoreImageValueAsync(imageValue, cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetModelsAsync(
        string providerName,
        string baseUrl,
        string apiKey,
        bool rawEndpoint,
        CancellationToken cancellationToken = default)
    {
        var provider = NormalizeProvider(providerName);
        if (provider == "perchance")
            return new[] { "Perchance web generator (manual import)" };

        var route = provider switch
        {
            "openrouter" => "/models?input_modalities=image%2Ctext&output_modalities=image",
            "gemini" => "/v1beta/models?pageSize=1000",
            "naistera" => "/api/models",
            _ => "/models"
        };
        var endpoint = rawEndpoint
            ? ValidateEndpoint(baseUrl)
            : BuildEndpoint(baseUrl, route);
        using var request = CreateRequest(HttpMethod.Get, endpoint, provider == "gemini" ? string.Empty : apiKey);
        if (provider == "gemini" && !string.IsNullOrWhiteSpace(apiKey))
            request.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey.Trim());
        using var response = await HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var jsonText = await ReadTextBoundedAsync(response, 5_000_000, cancellationToken);
        EnsureSuccess(response, jsonText, "загрузить модели");

        using var document = JsonDocument.Parse(jsonText);
        var models = new List<string>();
        AddModels(document.RootElement, models);
        return models.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(model => model, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public string ImportImage(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            throw new FileNotFoundException("Файл изображения не найден.", sourcePath);

        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp"))
            throw new InvalidDataException("Поддерживаются изображения PNG, JPG, WEBP и BMP.");
        var info = new FileInfo(sourcePath);
        if (info.Length > MaxImageBytes)
            throw new InvalidDataException("Изображение превышает лимит 30 МБ.");

        var directory = GetGeneratedImageDirectory();
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, $"{Guid.NewGuid():N}{extension}");
        File.Copy(sourcePath, destination);
        return destination;
    }

    private static async Task<JsonDocument> GenerateOpenAiCompatibleAsync(
        GenerationSettings settings,
        InlineImageInstruction instruction,
        string prompt,
        CancellationToken cancellationToken)
    {
        var model = settings.ImageGenerationModel.Trim();
        var requestedAspectRatio = string.IsNullOrWhiteSpace(instruction.AspectRatio)
            ? settings.ImageGenerationAspectRatio
            : instruction.AspectRatio;
        var size = NormalizeOpenAiSize(model, settings.ImageGenerationSize, requestedAspectRatio);
        var body = new Dictionary<string, object>
        {
            ["model"] = model,
            ["prompt"] = prompt,
            ["n"] = 1,
            ["size"] = size
        };
        var quality = string.IsNullOrWhiteSpace(instruction.Quality) ? settings.ImageGenerationQuality : instruction.Quality;
        if (!model.StartsWith("dall-e-2", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(quality))
            body["quality"] = model.StartsWith("dall-e-3", StringComparison.OrdinalIgnoreCase)
                ? quality.Equals("high", StringComparison.OrdinalIgnoreCase) || quality.Equals("hd", StringComparison.OrdinalIgnoreCase) ? "hd" : "standard"
                : quality.Trim();
        if (model.StartsWith("dall-e-", StringComparison.OrdinalIgnoreCase))
            body["response_format"] = "b64_json";

        var endpoint = settings.ImageGenerationRawEndpoint
            ? ValidateEndpoint(settings.ImageGenerationBaseUrl)
            : BuildEndpoint(settings.ImageGenerationBaseUrl, "/images/generations");
        return await PostJsonAsync(endpoint, settings.ImageGenerationApiKey, body, cancellationToken);
    }

    private static Task<JsonDocument> GenerateOpenRouterAsync(
        GenerationSettings settings,
        InlineImageInstruction instruction,
        string prompt,
        CancellationToken cancellationToken)
    {
        var aspectRatio = string.IsNullOrWhiteSpace(instruction.AspectRatio)
            ? settings.ImageGenerationAspectRatio
            : instruction.AspectRatio;
        var imageSize = string.IsNullOrWhiteSpace(instruction.ImageSize)
            ? settings.ImageGenerationImageSize
            : instruction.ImageSize;
        var imageConfig = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(aspectRatio)) imageConfig["aspect_ratio"] = aspectRatio;
        if (!string.IsNullOrWhiteSpace(imageSize)) imageConfig["image_size"] = imageSize;
        var model = settings.ImageGenerationModel.Trim();
        var modalities = model.Contains("gemini", StringComparison.OrdinalIgnoreCase)
            ? new[] { "image", "text" }
            : new[] { "image" };
        var body = new Dictionary<string, object>
        {
            ["model"] = model,
            ["modalities"] = modalities,
            ["messages"] = new[] { new { role = "user", content = prompt } }
        };
        if (imageConfig.Count > 0) body["image_config"] = imageConfig;
        var endpoint = settings.ImageGenerationRawEndpoint
            ? ValidateEndpoint(settings.ImageGenerationBaseUrl)
            : BuildEndpoint(settings.ImageGenerationBaseUrl, "/chat/completions");
        return PostJsonAsync(endpoint, settings.ImageGenerationApiKey, body, cancellationToken);
    }

    private static async Task<JsonDocument> GenerateGeminiAsync(
        GenerationSettings settings,
        InlineImageInstruction instruction,
        string prompt,
        CancellationToken cancellationToken)
    {
        var model = settings.ImageGenerationModel.Trim();
        if (model.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
            model = model["models/".Length..];
        var ratio = NormalizeAspectRatio(
            string.IsNullOrWhiteSpace(instruction.AspectRatio) ? settings.ImageGenerationAspectRatio : instruction.AspectRatio,
            "1:1");
        var size = NormalizeImageSize(
            string.IsNullOrWhiteSpace(instruction.ImageSize) ? settings.ImageGenerationImageSize : instruction.ImageSize);
        var imageConfig = new Dictionary<string, string> { ["aspectRatio"] = ratio };
        if (!model.Contains("2.5-flash-image", StringComparison.OrdinalIgnoreCase))
            imageConfig["imageSize"] = size;
        var body = new
        {
            contents = new[] { new { parts = new[] { new { text = prompt } } } },
            generationConfig = new
            {
                responseModalities = new[] { "IMAGE" },
                imageConfig
            }
        };
        var endpoint = settings.ImageGenerationRawEndpoint
            ? ValidateEndpoint(settings.ImageGenerationBaseUrl)
            : BuildEndpoint(settings.ImageGenerationBaseUrl, $"/v1beta/models/{Uri.EscapeDataString(model)}:generateContent");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        if (!string.IsNullOrWhiteSpace(settings.ImageGenerationApiKey))
            request.Headers.Add("x-goog-api-key", settings.ImageGenerationApiKey.Trim());
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var responseText = await ReadTextBoundedAsync(response, MaxJsonBytes, cancellationToken);
        EnsureSuccess(response, responseText, "сгенерировать изображение через Gemini");
        return JsonDocument.Parse(responseText);
    }

    private static async Task<JsonDocument> GenerateNaisteraAsync(
        GenerationSettings settings,
        InlineImageInstruction instruction,
        string prompt,
        CancellationToken cancellationToken)
    {
        var body = new Dictionary<string, object>
        {
            ["prompt"] = prompt,
            ["model"] = settings.ImageGenerationModel.Trim(),
            ["aspect_ratio"] = string.IsNullOrWhiteSpace(instruction.AspectRatio)
                ? settings.ImageGenerationAspectRatio
                : instruction.AspectRatio,
            ["sync"] = false,
            ["steps"] = instruction.Steps ?? Math.Clamp(settings.ImageGenerationSteps, 1, 150),
            ["sampler"] = string.IsNullOrWhiteSpace(instruction.Sampler) ? settings.ImageGenerationSampler : instruction.Sampler,
            ["scale"] = instruction.GuidanceScale ?? Math.Clamp(settings.ImageGenerationGuidanceScale, 0, 50)
        };
        var guidanceRescale = Math.Clamp(settings.ImageGenerationGuidanceRescale, 0, 1);
        if (guidanceRescale > 0) body["cfg_rescale"] = guidanceRescale;
        var negativePrompt = string.IsNullOrWhiteSpace(instruction.NegativePrompt)
            ? settings.ImageGenerationNegativePrompt
            : instruction.NegativePrompt;
        if (!string.IsNullOrWhiteSpace(negativePrompt)) body["negative_prompt"] = negativePrompt.Trim();

        var endpoint = settings.ImageGenerationRawEndpoint
            ? ValidateEndpoint(settings.ImageGenerationBaseUrl)
            : BuildEndpoint(settings.ImageGenerationBaseUrl, "/api/generate");
        var result = await PostJsonAsync(endpoint, settings.ImageGenerationApiKey, body, cancellationToken);
        if (!string.IsNullOrWhiteSpace(FindImageValue(result.RootElement)) ||
            !TryGetString(result.RootElement, "job_id", out var jobId))
            return result;

        result.Dispose();
        var baseUri = new Uri(endpoint);
        var jobEndpoint = new Uri(baseUri, $"/api/generate/jobs/{Uri.EscapeDataString(jobId)}");
        var expiresAt = DateTime.UtcNow.AddSeconds(Math.Clamp(settings.ImageGenerationPollTimeoutSeconds, 30, 900));
        var delay = TimeSpan.FromSeconds(Math.Clamp(settings.ImageGenerationPollIntervalSeconds, 1, 30));
        while (DateTime.UtcNow < expiresAt)
        {
            await Task.Delay(delay, cancellationToken);
            using var request = CreateRequest(HttpMethod.Get, jobEndpoint.AbsoluteUri, settings.ImageGenerationApiKey);
            using var response = await HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var jsonText = await ReadTextBoundedAsync(response, MaxJsonBytes, cancellationToken);
            EnsureSuccess(response, jsonText, "проверить статус Naistera");
            var polled = JsonDocument.Parse(jsonText);
            if (IsJobFailed(polled.RootElement))
            {
                var detail = TryGetString(polled.RootElement, "error", out var error) ? error : "Провайдер сообщил об ошибке задания.";
                polled.Dispose();
                throw new InvalidOperationException($"Naistera: {detail}");
            }
            if (!string.IsNullOrWhiteSpace(FindImageValue(polled.RootElement)))
                return polled;
            polled.Dispose();
        }

        throw new TimeoutException("Naistera не завершила генерацию за отведённое время.");
    }

    private static async Task<JsonDocument> PostJsonAsync(
        string endpoint,
        string apiKey,
        object body,
        CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Post, endpoint, apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var jsonText = await ReadTextBoundedAsync(response, MaxJsonBytes, cancellationToken);
        EnsureSuccess(response, jsonText, "сгенерировать изображение");
        return JsonDocument.Parse(jsonText);
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string endpoint, string apiKey)
    {
        var request = new HttpRequestMessage(method, endpoint);
        if (!string.IsNullOrWhiteSpace(apiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        return request;
    }

    private static async Task<string> StoreImageValueAsync(string value, CancellationToken cancellationToken)
    {
        if (value.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            var comma = value.IndexOf(',');
            if (comma < 0 || !value[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Провайдер вернул изображение в неподдерживаемом data URL формате.");
            var bytes = Convert.FromBase64String(value[(comma + 1)..]);
            return StoreImage(bytes, GetExtension(value[..comma]));
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var imageUri) &&
            imageUri.Scheme is "http" or "https")
        {
            using var response = await HttpClient.GetAsync(imageUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Не удалось скачать изображение: HTTP {(int)response.StatusCode}.");
            var contentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (!contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Ссылка провайдера не вернула изображение.");
            var bytes = await ReadBytesBoundedAsync(response, MaxImageBytes, cancellationToken);
            return StoreImage(bytes, GetExtension(contentType));
        }

        return StoreImage(Convert.FromBase64String(value), ".png");
    }

    private static string? FindImageValue(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (TryGetProperty(element, "inlineData", out var inlineData) && inlineData.ValueKind == JsonValueKind.Object &&
                TryGetString(inlineData, "mimeType", out var mimeType) && mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
                TryGetString(inlineData, "data", out var inlineBase64))
                return $"data:{mimeType};base64,{inlineBase64}";

            foreach (var key in new[] { "data_url", "b64_json", "image_url", "url", "image", "inlineData" })
            {
                if (TryGetProperty(element, key, out var property) && property.ValueKind == JsonValueKind.String)
                {
                    var candidate = property.GetString();
                    if (!string.IsNullOrWhiteSpace(candidate) &&
                        (key == "b64_json" || key == "image" || candidate.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) || Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
                        return candidate;
                }
                if (TryGetProperty(element, key, out property) && property.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
                {
                    var nested = FindImageValue(property);
                    if (!string.IsNullOrWhiteSpace(nested)) return nested;
                }
            }

            foreach (var property in element.EnumerateObject())
            {
                if (property.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
                {
                    var nested = FindImageValue(property.Value);
                    if (!string.IsNullOrWhiteSpace(nested)) return nested;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var nested = FindImageValue(item);
                if (!string.IsNullOrWhiteSpace(nested)) return nested;
            }
        }

        return null;
    }

    private static void AddModels(JsonElement element, ICollection<string> models)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var collectionName in new[] { "data", "models" })
                if (TryGetProperty(element, collectionName, out var collection) && collection.ValueKind == JsonValueKind.Array)
                    AddModels(collection, models);
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var value = item.GetString();
                    if (!string.IsNullOrWhiteSpace(value)) models.Add(value.Trim());
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    foreach (var propertyName in new[] { "id", "model", "name", "slug" })
                    {
                        if (TryGetProperty(item, propertyName, out var value) && value.ValueKind == JsonValueKind.String &&
                            !string.IsNullOrWhiteSpace(value.GetString()))
                        {
                            models.Add(value.GetString()!.Trim());
                            break;
                        }
                    }
                }
            }
        }
    }

    private static bool IsJobFailed(JsonElement root) =>
        TryGetString(root, "status", out var status) &&
        (status.Equals("failed", StringComparison.OrdinalIgnoreCase) ||
         status.Equals("error", StringComparison.OrdinalIgnoreCase) ||
         status.Equals("cancelled", StringComparison.OrdinalIgnoreCase));

    private static bool TryGetString(JsonElement element, string name, out string value)
    {
        value = string.Empty;
        if (TryGetProperty(element, name, out var property) && property.ValueKind == JsonValueKind.String)
        {
            value = property.GetString() ?? string.Empty;
            return true;
        }
        return false;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static string NormalizeProvider(string provider) => provider.Trim().ToLowerInvariant() switch
    {
        "openai" or "openai-compatible api" or "openai-совместимый api" or "openai images api" => "openai",
        "openrouter" => "openrouter",
        "gemini" or "google gemini" or "gemini-compatible" => "gemini",
        "naistera" or "naistera (api)" or "naistera (веб)" => "naistera",
        "perchance" or "perchance (веб)" => "perchance",
        _ => throw new InvalidOperationException($"Неизвестный image generation provider: {provider}")
    };

    private static string BuildPrompt(GenerationSettings settings, InlineImageInstruction instruction, bool includeNegativePrompt)
    {
        var prompt = instruction.Prompt.Trim();
        if (!string.IsNullOrWhiteSpace(instruction.Style))
            prompt = $"{instruction.Style.Trim()}\n\n{prompt}";

        var negativePrompt = string.IsNullOrWhiteSpace(instruction.NegativePrompt)
            ? settings.ImageGenerationNegativePrompt
            : instruction.NegativePrompt;
        if (includeNegativePrompt && !string.IsNullOrWhiteSpace(negativePrompt))
            prompt += $"\n\nAvoid including: {negativePrompt.Trim()}";
        return prompt;
    }

    private static string NormalizeOpenAiSize(string model, string size, string aspectRatio)
    {
        var landscape = IsLandscape(aspectRatio);
        var portrait = IsPortrait(aspectRatio);
        if (model.StartsWith("dall-e-3", StringComparison.OrdinalIgnoreCase))
            return landscape ? "1792x1024" : portrait ? "1024x1792" : "1024x1024";
        if (model.StartsWith("dall-e-2", StringComparison.OrdinalIgnoreCase))
            return "1024x1024";
        if (landscape) return "1536x1024";
        if (portrait) return "1024x1536";
        return size.Trim();
    }

    private static bool IsLandscape(string ratio) => ratio is "3:2" or "4:3" or "5:4" or "16:9" or "21:9";
    private static bool IsPortrait(string ratio) => ratio is "2:3" or "3:4" or "4:5" or "9:16";

    private static string NormalizeAspectRatio(string ratio, string fallback) =>
        ratio is "1:1" or "2:3" or "3:2" or "3:4" or "4:3" or "4:5" or "5:4" or "9:16" or "16:9" or "21:9"
            ? ratio
            : fallback;

    private static string NormalizeImageSize(string size) =>
        size is "1K" or "2K" or "4K" ? size : "1K";

    private static string BuildEndpoint(string baseUrl, string route)
    {
        var baseUri = new Uri(ValidateEndpoint(baseUrl));
        var basePath = baseUri.AbsolutePath.TrimEnd('/');
        var routePath = route.Split('?', 2)[0];
        var query = route.Contains('?') ? route[route.IndexOf('?')..] : string.Empty;
        if (basePath.EndsWith(routePath, StringComparison.OrdinalIgnoreCase))
            return baseUri.GetLeftPart(UriPartial.Authority) + basePath + query;
        if (routePath.StartsWith("/images/", StringComparison.OrdinalIgnoreCase) &&
            !basePath.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            routePath = "/v1" + routePath;
        return baseUri.GetLeftPart(UriPartial.Authority) + basePath + routePath + query;
    }

    private static string ValidateEndpoint(string endpoint)
    {
        if (!Uri.TryCreate(endpoint?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            throw new InvalidOperationException("Укажите корректный HTTP(S) endpoint генератора изображений.");
        return uri.AbsoluteUri.TrimEnd('/');
    }

    private static void EnsureSuccess(HttpResponseMessage response, string body, string action)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Не удалось {action}: HTTP {(int)response.StatusCode}: {Clip(body, 700)}");
    }

    private static async Task<string> ReadTextBoundedAsync(HttpResponseMessage response, int limit, CancellationToken cancellationToken)
    {
        var bytes = await ReadBytesBoundedAsync(response, limit, cancellationToken);
        return Encoding.UTF8.GetString(bytes);
    }

    private static async Task<byte[]> ReadBytesBoundedAsync(HttpResponseMessage response, int limit, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is > 0 && response.Content.Headers.ContentLength > limit)
            throw new InvalidDataException($"Ответ превышает лимит {limit / 1_000_000} МБ.");

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            if (output.Length + read > limit)
                throw new InvalidDataException($"Ответ превышает лимит {limit / 1_000_000} МБ.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static string GetExtension(string mediaType) => mediaType.ToLowerInvariant() switch
    {
        "image/jpeg" or "data:image/jpeg" => ".jpg",
        "image/webp" or "data:image/webp" => ".webp",
        "image/png" or "data:image/png" => ".png",
        "image/avif" or "data:image/avif" => ".avif",
        _ => ".png"
    };

    private static string StoreImage(byte[] bytes, string extension)
    {
        if (bytes.Length == 0 || bytes.Length > MaxImageBytes)
            throw new InvalidDataException("Размер изображения недопустим (лимит 30 МБ).");

        var directory = GetGeneratedImageDirectory();
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string GetGeneratedImageDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AlbaSpace", "media", "generated");

    private static string Clip(string text, int limit) => text.Length <= limit ? text : text[..limit] + "…";
}
