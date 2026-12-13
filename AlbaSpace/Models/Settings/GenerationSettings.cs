using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AlbaSpace.Models;

public class GenerationSettings
{
    public int Id { get; set; }
    public double Temperature { get; set; } = 0.60;
    public int MaxTokens { get; set; } = 8192;
    public int MaxContextTokens { get; set; } = 200000;
    public bool UncapContext { get; set; } = true;
    public int SwipesPerGeneration { get; set; } = 1;
    public bool StreamResponse { get; set; } = false;
    public double TopP { get; set; } = 0.90;
    public double FrequencyPenalty { get; set; } = 0.0;
    public double PresencePenalty { get; set; } = 0.0;
    public long Seed { get; set; } = -1;
    public string CharacterNameInsertion { get; set; } = "(По умолчанию)";
    public string ContinuePostfix { get; set; } = "(Пробел)";
    public bool ContinuePrefill { get; set; } = false;
    public bool MergeSystemMessages { get; set; } = true;
    public bool EnableTools { get; set; } = false;
    public string InterleavedThinking { get; set; } = "С момента последнего сообщения пользователя";
    public bool SendInlineMedia { get; set; } = false;
    public string InlineImageQuality { get; set; } = "Автоопределение";
    public bool RequestReasoning { get; set; } = false;
    public string ReasoningEffort { get; set; } = "Авто";
    public string Verbosity { get; set; } = "Auto";
    public string LogitBiasPreset { get; set; } = "Default (none)";
    public string LogitBiasData { get; set; } = "[]";
    public bool EnableMediaSending { get; set; } = true;
    public bool AllowModelMedia { get; set; }
    public bool EnableInlineImageGeneration { get; set; }
    public string ImageGenerationProvider { get; set; } = "OpenAI";
    public string ImageGenerationBaseUrl { get; set; } = "https://api.openai.com/v1";
    public bool ImageGenerationRawEndpoint { get; set; }
    public string ImageGenerationApiKey { get; set; } = string.Empty;
    public string ImageGenerationModel { get; set; } = "gpt-image-1";
    public string ImageGenerationSize { get; set; } = "1024x1024";
    public string ImageGenerationQuality { get; set; } = "medium";
    public string ImageGenerationAspectRatio { get; set; } = "1:1";
    public string ImageGenerationImageSize { get; set; } = "1K";
    public string ImageGenerationNegativePrompt { get; set; } = string.Empty;
    public int ImageGenerationSteps { get; set; } = 23;
    public string ImageGenerationSampler { get; set; } = "k_euler_ancestral";
    public double ImageGenerationGuidanceScale { get; set; } = 7;
    public double ImageGenerationGuidanceRescale { get; set; }
    public int ImageGenerationPollIntervalSeconds { get; set; } = 3;
    public int ImageGenerationPollTimeoutSeconds { get; set; } = 600;
    public bool EnableHtmlGeneration { get; set; }
    public int HtmlAggressiveness { get; set; } = 50;
    public string HtmlGenerationMode { get; set; } = "Минимум";
    public string SystemPrompt { get; set; } = string.Empty;
    public List<PromptInjection> Injections { get; set; } = new();
    public string UserAvatarPath { get; set; } = string.Empty;
    public string BackgroundImagePath { get; set; } = string.Empty;
    public string UserInterfaceFontFamily { get; set; } = "Inter";
    public bool OfferStartupMessageTranslation { get; set; } = true;
    public string StartupTranslationProvider { get; set; } = "Google Translate";
    public string MainCharacterName { get; set; } = string.Empty;
    [JsonIgnore]
    public ChatMacroContext MacroContext { get; set; }

    // --- Настраиваемые шаблоны инъекций основного промпта ---
    public string CharacterPromptTemplate { get; set; } = string.Empty;
    public string HtmlPromptMinimum { get; set; } = string.Empty;
    public string HtmlPromptNormal { get; set; } = string.Empty;
    public string HtmlPromptMaximum { get; set; } = string.Empty;
    public string HtmlPromptAlways { get; set; } = string.Empty;
    public string PostHistoryInstruction { get; set; } = string.Empty;
    public string PostHistoryRole { get; set; } = "system";
    public int PostHistoryDepth { get; set; } = 0;
    public string DescriptionExpansionPrompt { get; set; } = string.Empty;
    public string FirstMessageExpansionPrompt { get; set; } = string.Empty;

    public const string DefaultCharacterPromptTemplate = """
        Имя персонажа: {{char}}
        Полное имя персонажа: {{bio}}
        Теги персонажа: {{tags}}

        {{description}}
        """;

    public const string DefaultHtmlPromptMinimum =
        "При необходимости можешь изредка использовать простые безопасные inline HTML-теги (<b>, <i>, <u>, <br>, <span>) только для акцентов. Не используй <script> и тяжёлые блоки.";

    public const string DefaultHtmlPromptNormal =
        "Можешь уместно использовать аккуратную безопасную HTML-разметку (<b>, <i>, <br>, <span>, <font>, аккуратные вставки статуса) там, где это усиливает атмосферу сцены. Без <script>.";

    public const string DefaultHtmlPromptMaximum =
        "Активно оформляй ключевые элементы ответа (сообщения, записки, HUD-статус, акценты) с помощью выразительной безопасной HTML-разметки. Без <script>.";

    public const string DefaultHtmlPromptAlways =
        "Всегда оформляй каждый свой ответ с использованием структурированной безопасной HTML-разметки (акценты, карточки состояния или стилизованные реплики). Без <script>.";
}
