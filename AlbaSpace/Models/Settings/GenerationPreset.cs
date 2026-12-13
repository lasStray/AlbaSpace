namespace AlbaSpace.Models;

public sealed class GenerationPreset
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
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
    public bool EnableHtmlGeneration { get; set; }
    public int HtmlAggressiveness { get; set; } = 50;
    public string HtmlGenerationMode { get; set; } = "Минимум";
    public string SystemPrompt { get; set; } = string.Empty;
}
