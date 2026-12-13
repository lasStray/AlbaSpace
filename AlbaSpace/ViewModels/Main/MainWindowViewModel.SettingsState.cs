using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;
using AlbaSpace.Services;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private void UpdateChatPromptStats()
    {
        if (!_isLoadingChatFields)
            UpdateContextStats();
    }

    // Вид ленты и плотность
    [ObservableProperty] private bool _isBookMode;
    [ObservableProperty] private bool _isCompactDensity;
    public double MessageCardVerticalSpacing => IsCompactDensity ? 0 : 0;

    partial void OnIsCompactDensityChanged(bool value) => OnPropertyChanged(nameof(MessageCardVerticalSpacing));

    // Composer: Quick Replies & UI-персона
    [ObservableProperty] private bool _isQuickRepliesVisible;
    [ObservableProperty] private string _activePersonaName = "Алекс";

    // Выбранный профиль
    [ObservableProperty] private ConnectionProfile? _selectedProfile;
    [ObservableProperty] private string _profileName = string.Empty;
    [ObservableProperty] private string _baseUrl = string.Empty;
    [ObservableProperty] private string _apiKey = string.Empty;
    [ObservableProperty] private string _modelName = string.Empty;

    // Пинг / статус провайдера
    [ObservableProperty] private string _pingStatus = "Не проверено";
    [ObservableProperty] private string _pingStatusColor = "#2B2B2B";
    [ObservableProperty] private string _selectedProviderKey = "custom";

    // Генерация и пресеты (SillyTavern structure)
    [ObservableProperty] private double _temperature = 0.60;
    [ObservableProperty] private double _maxTokens = 8192;
    [ObservableProperty] private bool _uncapContext = true;
    [ObservableProperty] private int _swipesPerGeneration = 1;
    [ObservableProperty] private bool _streamResponse;
    [ObservableProperty] private double _frequencyPenalty;
    [ObservableProperty] private double _presencePenalty;
    [ObservableProperty] private double _topP = 0.90;
    [ObservableProperty] private long _seed = -1;
    [ObservableProperty] private string _characterNameInsertion = "(По умолчанию)";
    [ObservableProperty] private string _continuePostfix = "(Пробел)";
    [ObservableProperty] private bool _continuePrefill;
    [ObservableProperty] private bool _mergeSystemMessages = true;
    [ObservableProperty] private bool _enableTools;
    [ObservableProperty] private string _interleavedThinking = "С момента последнего сообщения пользователя";
    [ObservableProperty] private bool _sendInlineMedia;
    [ObservableProperty] private string _inlineImageQuality = "Автоопределение";
    [ObservableProperty] private bool _requestReasoning;
    [ObservableProperty] private string _reasoningEffort = "Авто";
    [ObservableProperty] private string _verbosity = "Auto";
    [ObservableProperty] private string _logitBiasPreset = "Default (none)";
    [ObservableProperty] private string _logitBiasData = "[]";
    [ObservableProperty] private bool _isLogitBiasEditorExpanded;
    [ObservableProperty] private int _selectedGenerationTab;
    [ObservableProperty] private bool _isPresetNameEditorOpen;
    [ObservableProperty] private bool _isCreatingPresetName;

    public bool IsGenTabBasic => SelectedGenerationTab == 0;
    public bool IsGenTabSampling => SelectedGenerationTab == 1;
    public bool IsGenTabPrompts => SelectedGenerationTab == 2;
    public bool IsGenTabModel => SelectedGenerationTab == 3;
    public bool IsGenTabArchive => SelectedGenerationTab == 4;

    public string PresetNameEditorTitle => IsCreatingPresetName
        ? "Название нового пресета"
        : "Новое название пресета";
    public string PresetNameEditorConfirmLabel => IsCreatingPresetName
        ? "Создать"
        : "Сохранить";

    partial void OnSelectedGenerationTabChanged(int value)
    {
        OnPropertyChanged(nameof(IsGenTabBasic));
        OnPropertyChanged(nameof(IsGenTabSampling));
        OnPropertyChanged(nameof(IsGenTabPrompts));
        OnPropertyChanged(nameof(IsGenTabModel));
        OnPropertyChanged(nameof(IsGenTabArchive));
    }

    partial void OnIsCreatingPresetNameChanged(bool value)
    {
        OnPropertyChanged(nameof(PresetNameEditorTitle));
        OnPropertyChanged(nameof(PresetNameEditorConfirmLabel));
    }

    [ObservableProperty] private bool _isMediaSendingEnabled = true;
    [ObservableProperty] private bool _allowModelMedia;
    private bool _enableInlineImageGeneration;
    private string _imageGenerationProvider = "OpenAI";
    private string _imageGenerationBaseUrl = "https://api.openai.com/v1";
    private bool _imageGenerationRawEndpoint;
    private string _imageGenerationApiKey = string.Empty;
    private string _imageGenerationModel = "gpt-image-1";
    private string _imageGenerationSize = "1024x1024";
    private string _imageGenerationQuality = "medium";
    private string _imageGenerationAspectRatio = "1:1";
    private string _imageGenerationImageSize = "1K";
    private string _imageGenerationNegativePrompt = string.Empty;
    private int _imageGenerationSteps = 23;
    private string _imageGenerationSampler = "k_euler_ancestral";
    private double _imageGenerationGuidanceScale = 7;
    private double _imageGenerationGuidanceRescale;
    private int _imageGenerationPollIntervalSeconds = 3;
    private int _imageGenerationPollTimeoutSeconds = 600;
    private bool _isImageGenerationSettingsOpen;
    private bool _isImageGenerationDialogOpen;
    private string _imageGenerationPrompt = string.Empty;
    private string _imageGenerationStatus = string.Empty;
    private bool _isImageGenerating;

    public bool EnableInlineImageGeneration
    {
        get => _enableInlineImageGeneration;
        set
        {
            if (!SetProperty(ref _enableInlineImageGeneration, value)) return;
            OnManualGenerationSettingModified();
            UpdateContextStats();
        }
    }

    public string ImageGenerationProvider
    {
        get => _imageGenerationProvider;
        set
        {
            if (!SetProperty(ref _imageGenerationProvider, value)) return;
            if (value == "OpenAI") ImageGenerationBaseUrl = "https://api.openai.com/v1";
            else if (value == "OpenRouter") ImageGenerationBaseUrl = "https://openrouter.ai/api/v1";
            else if (value == "Gemini") ImageGenerationBaseUrl = "https://generativelanguage.googleapis.com";
            else if (value == "Naistera") ImageGenerationBaseUrl = "https://naistera.org";
            OnManualGenerationSettingModified();
            OnPropertyChanged(nameof(IsImageApiProvider));
            OnPropertyChanged(nameof(IsExternalImageProvider));
            OnPropertyChanged(nameof(IsPerchanceProvider));
            OnPropertyChanged(nameof(IsNaisteraProvider));
        }
    }
    public string ImageGenerationBaseUrl { get => _imageGenerationBaseUrl; set { if (SetProperty(ref _imageGenerationBaseUrl, value)) OnManualGenerationSettingModified(); } }
    public bool ImageGenerationRawEndpoint { get => _imageGenerationRawEndpoint; set { if (SetProperty(ref _imageGenerationRawEndpoint, value)) OnManualGenerationSettingModified(); } }
    public string ImageGenerationApiKey { get => _imageGenerationApiKey; set { if (SetProperty(ref _imageGenerationApiKey, value)) OnManualGenerationSettingModified(); } }
    public string ImageGenerationModel { get => _imageGenerationModel; set { if (SetProperty(ref _imageGenerationModel, value)) OnManualGenerationSettingModified(); } }
    public string ImageGenerationSize { get => _imageGenerationSize; set { if (SetProperty(ref _imageGenerationSize, value)) OnManualGenerationSettingModified(); } }
    public string ImageGenerationQuality { get => _imageGenerationQuality; set { if (SetProperty(ref _imageGenerationQuality, value)) OnManualGenerationSettingModified(); } }
    public string ImageGenerationAspectRatio { get => _imageGenerationAspectRatio; set { if (SetProperty(ref _imageGenerationAspectRatio, value)) OnManualGenerationSettingModified(); } }
    public string ImageGenerationImageSize { get => _imageGenerationImageSize; set { if (SetProperty(ref _imageGenerationImageSize, value)) OnManualGenerationSettingModified(); } }
    public string ImageGenerationNegativePrompt { get => _imageGenerationNegativePrompt; set { if (SetProperty(ref _imageGenerationNegativePrompt, value)) OnManualGenerationSettingModified(); } }
    public int ImageGenerationSteps { get => _imageGenerationSteps; set { if (SetProperty(ref _imageGenerationSteps, value)) OnManualGenerationSettingModified(); } }
    public string ImageGenerationSampler { get => _imageGenerationSampler; set { if (SetProperty(ref _imageGenerationSampler, value)) OnManualGenerationSettingModified(); } }
    public double ImageGenerationGuidanceScale { get => _imageGenerationGuidanceScale; set { if (SetProperty(ref _imageGenerationGuidanceScale, value)) OnManualGenerationSettingModified(); } }
    public double ImageGenerationGuidanceRescale { get => _imageGenerationGuidanceRescale; set { if (SetProperty(ref _imageGenerationGuidanceRescale, value)) OnManualGenerationSettingModified(); } }
    public int ImageGenerationPollIntervalSeconds { get => _imageGenerationPollIntervalSeconds; set { if (SetProperty(ref _imageGenerationPollIntervalSeconds, value)) OnManualGenerationSettingModified(); } }
    public int ImageGenerationPollTimeoutSeconds { get => _imageGenerationPollTimeoutSeconds; set { if (SetProperty(ref _imageGenerationPollTimeoutSeconds, value)) OnManualGenerationSettingModified(); } }
    public bool IsImageGenerationSettingsOpen { get => _isImageGenerationSettingsOpen; set => SetProperty(ref _isImageGenerationSettingsOpen, value); }
    public bool IsImageGenerationDialogOpen { get => _isImageGenerationDialogOpen; set => SetProperty(ref _isImageGenerationDialogOpen, value); }
    public string ImageGenerationPrompt { get => _imageGenerationPrompt; set => SetProperty(ref _imageGenerationPrompt, value); }
    public string ImageGenerationStatus { get => _imageGenerationStatus; set => SetProperty(ref _imageGenerationStatus, value); }
    public bool IsImageGenerating { get => _isImageGenerating; set => SetProperty(ref _isImageGenerating, value); }
    [ObservableProperty] private bool _isHtmlGenerationEnabled;

    public string[] ImageGenerationProviders { get; } = { "OpenAI", "OpenAI-совместимый API", "OpenRouter", "Gemini", "Naistera", "Perchance (веб)" };
    public ObservableCollection<string> ImageGenerationModelOptions { get; } = new() { "gpt-image-1", "dall-e-3", "dall-e-2" };
    public string[] ImageGenerationSizes { get; } = { "1024x1024", "1024x1536", "1536x1024" };
    public string[] ImageGenerationQualities { get; } = { "low", "medium", "high", "auto" };
    public string[] ImageGenerationAspectRatios { get; } = { "1:1", "2:3", "3:2", "3:4", "4:3", "4:5", "5:4", "9:16", "16:9", "21:9" };
    public string[] ImageGenerationImageSizes { get; } = { "1K", "2K", "4K" };
    public bool CanConfigureImageGeneration => IsMediaSendingEnabled;
    public bool IsImageApiProvider => ImageGenerationProvider is "OpenAI" or "OpenAI-совместимый API" or "OpenRouter" or "Gemini" or "Naistera" or "Naistera (веб)";
    public bool IsExternalImageProvider => !IsImageApiProvider;
    public bool IsPerchanceProvider => ImageGenerationProvider == "Perchance (веб)";
    public bool IsNaisteraProvider => ImageGenerationProvider is "Naistera" or "Naistera (веб)";

    [ObservableProperty] private double _htmlAggressiveness = 50;
    [ObservableProperty] private string _htmlGenerationMode = "Минимум";
    [ObservableProperty] private GenerationPreset? _selectedGenerationPreset;
    [ObservableProperty] private string _generationPresetName = string.Empty;
    [ObservableProperty] private string _systemPrompt = string.Empty;
    [ObservableProperty] private string _activePresetName = "Roleplay";

    // Настраиваемые шаблоны инъекций основного промпта
    [ObservableProperty] private string _characterPromptTemplate = GenerationSettings.DefaultCharacterPromptTemplate;
    [ObservableProperty] private string _htmlPromptMinimum = GenerationSettings.DefaultHtmlPromptMinimum;
    [ObservableProperty] private string _htmlPromptNormal = GenerationSettings.DefaultHtmlPromptNormal;
    [ObservableProperty] private string _htmlPromptMaximum = GenerationSettings.DefaultHtmlPromptMaximum;
    [ObservableProperty] private string _htmlPromptAlways = GenerationSettings.DefaultHtmlPromptAlways;
    [ObservableProperty] private string _postHistoryInstruction = string.Empty;
    [ObservableProperty] private string _postHistoryRole = "system";
    [ObservableProperty] private int _postHistoryDepth;
    [ObservableProperty] private bool _isHtmlPromptEditorExpanded;
    [ObservableProperty] private bool _isCharacterPromptEditorExpanded;
    [ObservableProperty] private bool _isPostHistoryEditorExpanded;

    public string ActiveHtmlPromptText
    {
        get => HtmlGenerationMode switch
        {
            "Минимум" => HtmlPromptMinimum,
            "Обычно" => HtmlPromptNormal,
            "Максимум" => HtmlPromptMaximum,
            "Постоянно" => HtmlPromptAlways,
            _ => HtmlPromptMinimum
        };
        set
        {
            var v = value ?? string.Empty;
            switch (HtmlGenerationMode)
            {
                case "Минимум": HtmlPromptMinimum = v; break;
                case "Обычно": HtmlPromptNormal = v; break;
                case "Максимум": HtmlPromptMaximum = v; break;
                case "Постоянно": HtmlPromptAlways = v; break;
                default: HtmlPromptMinimum = v; break;
            }
            OnPropertyChanged(nameof(ActiveHtmlPromptText));
            UpdateContextStats();
        }
    }

    public string ActiveHtmlPromptHeading => $"Промпт для режима «{HtmlGenerationMode}»";

    public string[] HtmlGenerationModes { get; } = { "Минимум", "Обычно", "Максимум", "Постоянно" };
    public string[] InjectionRoleOptions { get; } = { "system", "user", "assistant" };
    public string[] CharacterNameInsertionOptions { get; } = { "(По умолчанию)", "(В квадратных скобках)", "(В XML-тегах)", "(Отключено)" };
    public string[] ContinuePostfixOptions { get; } = { "(Пробел)", "(Новая строка)", "(Двойная новая строка)", "(Нет)" };
    public string[] InterleavedThinkingOptions { get; } = { "С момента последнего сообщения пользователя", "Всегда", "Отключено" };
    public string[] InlineImageQualityOptions { get; } = { "Автоопределение", "Низкое", "Высокое" };
    public string[] ReasoningEffortOptions { get; } = { "Авто", "Низкое", "Среднее", "Высокое" };
    public string[] VerbosityOptions { get; } = { "Auto", "Low", "Medium", "High" };
    public ObservableCollection<string> LogitBiasPresets { get; } = new() { "Default (none)", "Anti-Repetition", "Creative Words" };

    // Инспектор контекста
    [ObservableProperty] private bool _isCharacterMuted;
    [ObservableProperty] private bool _isLorebookExpanded = true;
    [ObservableProperty] private int _systemTokens;
    [ObservableProperty] private int _historyTokens;
    [ObservableProperty] private int _estimatedTokens;
    [ObservableProperty] private int _contextLimit = 200000;
    [ObservableProperty] private double _tokenUsagePercent;

    public string ActiveLorebooksBadge
    {
        get
        {
            var activeCount = PreviewLorebooks.Count(l => l.IsEnabled);
            return activeCount switch
            {
                1 => "1 активен",
                2 or 3 or 4 => $"{activeCount} активны",
                _ => $"{activeCount} активных"
            };
        }
    }

    // Состояние чата и модальные окна
    [ObservableProperty] private string _inputText = string.Empty;
    [ObservableProperty] private bool _isSettingsOpen;
    [ObservableProperty] private int _selectedSettingsTab;
    [ObservableProperty] private bool _isCommandPaletteOpen;
    [ObservableProperty] private string _commandSearchQuery = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isGenerating;
    [ObservableProperty] private bool _offerStartupMessageTranslation = true;
    [ObservableProperty] private bool _isStartupTranslationPromptOpen;
    [ObservableProperty] private string _startupTranslationError = string.Empty;
    [ObservableProperty] private bool _isTyping;
    [ObservableProperty] private string _statusMessage = string.Empty;

    // Окно выбора альтернативного приветствия (ALT).
    [ObservableProperty] private bool _isAlternateGreetingsOpen;
    public ObservableCollection<AlternateGreetingTile> AlternateGreetingTiles { get; } = new();
    public bool HasAlternateGreetings => AlternateGreetingTiles.Count > 0;

    public string PendingCharacterCardName => _pendingCharacterCardImport?.Name ?? string.Empty;
    public string PendingStartupMessage => _pendingCharacterCardImport?.FirstMessage ?? string.Empty;
    public bool HasStartupTranslationError => !string.IsNullOrWhiteSpace(StartupTranslationError);

    partial void OnStartupTranslationErrorChanged(string value) => OnPropertyChanged(nameof(HasStartupTranslationError));

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    // Свайпы
    [ObservableProperty] private string _swipeGroupId = string.Empty;
    [ObservableProperty] private int _swipeCount;
    [ObservableProperty] private int _swipePosition;

    public string SwipeCounter => string.IsNullOrEmpty(SwipeGroupId) ? "" : $"{SwipePosition + 1} / {SwipeCount}";
    public string TemperatureLabel => $"{Temperature:0.00}";
    public string FrequencyPenaltyLabel => $"{FrequencyPenalty:0.00}";
    public string PresencePenaltyLabel => $"{PresencePenalty:0.00}";
    public string TopPLabel => $"{TopP:0.00}";
    public string TemperatureText
    {
        get => FormatDecimalValue(Temperature);
        set
        {
            if (TryParseFlexibleDouble(value, out var parsed))
                Temperature = Math.Round(Math.Clamp(parsed, 0.0, 2.0), 2);
            else
                OnPropertyChanged(nameof(TemperatureText));
        }
    }
    public string FrequencyPenaltyText
    {
        get => FormatDecimalValue(FrequencyPenalty);
        set
        {
            if (TryParseFlexibleDouble(value, out var parsed))
                FrequencyPenalty = Math.Round(Math.Clamp(parsed, -2.0, 2.0), 2);
            else
                OnPropertyChanged(nameof(FrequencyPenaltyText));
        }
    }
    public string PresencePenaltyText
    {
        get => FormatDecimalValue(PresencePenalty);
        set
        {
            if (TryParseFlexibleDouble(value, out var parsed))
                PresencePenalty = Math.Round(Math.Clamp(parsed, -2.0, 2.0), 2);
            else
                OnPropertyChanged(nameof(PresencePenaltyText));
        }
    }
    public string TopPText
    {
        get => FormatDecimalValue(TopP);
        set
        {
            if (TryParseFlexibleDouble(value, out var parsed))
                TopP = Math.Round(Math.Clamp(parsed, 0.0, 1.0), 2);
            else
                OnPropertyChanged(nameof(TopPText));
        }
    }
    private static string FormatDecimalValue(double value) =>
        value.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');
    private static bool TryParseFlexibleDouble(string? text, out double value)
    {
        var normalized = (text ?? string.Empty).Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
    public string MaxTokensLabel => $"{MaxTokens:0}";
    public string ContextLimitLabel => ContextLimit <= 0 ? "Без ограничения" : ContextLimit.ToString("N0");
    public double MaxContextSliderLimit => UncapContext ? 2_000_000 : 128_000;
    public string PresetHeaderTitle => string.IsNullOrWhiteSpace(ModelName) ? "Пресеты для OpenAI" : $"Пресеты для {ModelName}";
    public string ActiveModelBadgeLabel => string.IsNullOrWhiteSpace(ModelName) ? "OpenAI" : ModelName.Trim();
    public int TotalPromptTokens => PromptModules
        .Where(p => p.IsEnabled)
        .Where(p => _promptMetadataProvider.GetMetadata(p).Role is not (PromptItemRole.Container or PromptItemRole.Switch))
        .Sum(p => EstimateTokens(_promptMetadataProvider.RemoveMetadata(p.Content)));
    public string PresetSummary => $"{ActivePresetName} · temp {Temperature:0.00} · max {MaxTokens:0}";
    public string TokenUsageLabel => ContextLimit <= 0
        ? $"{EstimatedTokens:N0} ток."
        : $"{EstimatedTokens:N0} / {ContextLimit:N0} ток.";
    public string ContextMeterSummary => ContextLimit <= 0
        ? $"Контекст: {EstimatedTokens:N0} токенов · без ограничения (Пресет: {ActivePresetName})"
        : $"Контекст: {EstimatedTokens:N0} / {ContextLimit:N0} токенов (Пресет: {ActivePresetName})";
    public string TokenBreakdownLabel => $"системный промпт и карточка {SystemTokens} · история {HistoryTokens} · резерв {(int)MaxTokens}";

    public string ApiHeaderLabel => string.IsNullOrWhiteSpace(BaseUrl)
        ? "API не настроен"
        : string.IsNullOrWhiteSpace(ModelName) ? "API · Connected" : $"{ModelName} · Connected";

    public string ApiDotColor => string.IsNullOrWhiteSpace(BaseUrl) ? "#9CA3AF" : "#16A34A";
    public string ApiPillBackground => "#FFFFFF";
    public string ApiPillBorder => "#6F4CC4";
    public string ApiPillTextColor => "#2B2B2B";
    public string[] UserInterfaceFontOptions { get; } = new[] { "Inter", "Segoe UI", "Arial", "Cascadia Code", "Consolas", "Verdana", "Tahoma", "Georgia", "Times New Roman", "Calibri" };

    public string DbFilePath => _db.GetDbPath();
    public string SystemPromptPreview => string.IsNullOrWhiteSpace(SystemPrompt)
        ? "Системный промпт не задан"
        : SystemPrompt.Trim();

    // Вкладки настроек
    public bool IsTabConnections => SelectedSettingsTab == 0;
    public bool IsTabAppearance => SelectedSettingsTab == 1;
    public bool IsTabPresets => SelectedSettingsTab == 2;
    public bool IsTabBehavior => SelectedSettingsTab == 3;
    public bool IsTabData => SelectedSettingsTab == 4;
    public bool IsTabUserSettings => SelectedSettingsTab == 5;

    partial void OnSelectedSettingsTabChanged(int value)
    {
        OnPropertyChanged(nameof(IsTabConnections));
        OnPropertyChanged(nameof(IsTabAppearance));
        OnPropertyChanged(nameof(IsTabPresets));
        OnPropertyChanged(nameof(IsTabBehavior));
        OnPropertyChanged(nameof(IsTabData));
        OnPropertyChanged(nameof(IsTabUserSettings));
    }

    partial void OnSwipeGroupIdChanged(string value) => OnPropertyChanged(nameof(SwipeCounter));
    partial void OnSwipeCountChanged(int value) => OnPropertyChanged(nameof(SwipeCounter));
    partial void OnSwipePositionChanged(int value) => OnPropertyChanged(nameof(SwipeCounter));
    partial void OnShowFavoritesOnlyChanged(bool value) => RebuildChatGroups();

    partial void OnBaseUrlChanged(string value)
    {
        OnPropertyChanged(nameof(ApiDotColor));
        OnPropertyChanged(nameof(ApiHeaderLabel));
        OnPropertyChanged(nameof(ApiPillBackground));
        OnPropertyChanged(nameof(ApiPillBorder));
        OnPropertyChanged(nameof(ApiPillTextColor));
        OnPropertyChanged(nameof(HomeApiShortcutSubtitle));
    }

    partial void OnModelNameChanged(string value)
    {
        OnPropertyChanged(nameof(ApiHeaderLabel));
        OnPropertyChanged(nameof(PresetHeaderTitle));
        OnPropertyChanged(nameof(ActiveModelBadgeLabel));
        OnPropertyChanged(nameof(HomeApiShortcutSubtitle));
    }

    partial void OnGlobalSearchQueryChanged(string value) => _ = RunSearchAsync(value);

    partial void OnCommandSearchQueryChanged(string value) => RebuildCommandPalette();

    partial void OnIsCommandPaletteOpenChanged(bool value)
    {
        if (value)
        {
            CommandSearchQuery = string.Empty;
            RebuildCommandPalette();
        }
    }

    partial void OnStatusMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasStatusMessage));
        ScheduleToastDismiss(value);
    }

    partial void OnIsBusyChanged(bool value)
    {
        if (!value && !string.IsNullOrWhiteSpace(StatusMessage))
        {
            ScheduleToastDismiss(StatusMessage);
        }
    }

    private bool _isApplyingPreset;

    private void OnManualGenerationSettingModified()
    {
        if (!_isInitializing && !_isApplyingPreset && SelectedGenerationPreset is not null)
        {
            SelectedGenerationPreset = null;
        }
    }

    partial void OnUncapContextChanged(bool value)
    {
        OnManualGenerationSettingModified();
        OnPropertyChanged(nameof(MaxContextSliderLimit));
    }

    partial void OnFrequencyPenaltyChanged(double value)
    {
        OnManualGenerationSettingModified();
        OnPropertyChanged(nameof(FrequencyPenaltyLabel));
        OnPropertyChanged(nameof(FrequencyPenaltyText));
    }

    partial void OnPresencePenaltyChanged(double value)
    {
        OnManualGenerationSettingModified();
        OnPropertyChanged(nameof(PresencePenaltyLabel));
        OnPropertyChanged(nameof(PresencePenaltyText));
    }

    partial void OnTopPChanged(double value)
    {
        OnManualGenerationSettingModified();
        OnPropertyChanged(nameof(TopPLabel));
        OnPropertyChanged(nameof(TopPText));
    }

    partial void OnTemperatureChanged(double value)
    {
        OnManualGenerationSettingModified();
        OnPropertyChanged(nameof(TemperatureLabel));
        OnPropertyChanged(nameof(TemperatureText));
        OnPropertyChanged(nameof(PresetSummary));
    }

    partial void OnMaxTokensChanged(double value)
    {
        OnManualGenerationSettingModified();
        OnPropertyChanged(nameof(MaxTokensLabel));
        OnPropertyChanged(nameof(PresetSummary));
        UpdateContextStats();
    }

    partial void OnContextLimitChanged(int value)
    {
        OnManualGenerationSettingModified();
        OnPropertyChanged(nameof(ContextLimitLabel));
        UpdateContextStats();
    }

    partial void OnSwipesPerGenerationChanged(int value) => OnManualGenerationSettingModified();
    partial void OnStreamResponseChanged(bool value) => OnManualGenerationSettingModified();
    partial void OnSeedChanged(long value) => OnManualGenerationSettingModified();
    partial void OnCharacterNameInsertionChanged(string value) => OnManualGenerationSettingModified();
    partial void OnContinuePostfixChanged(string value) => OnManualGenerationSettingModified();
    partial void OnContinuePrefillChanged(bool value) => OnManualGenerationSettingModified();
    partial void OnMergeSystemMessagesChanged(bool value) => OnManualGenerationSettingModified();
    partial void OnEnableToolsChanged(bool value) => OnManualGenerationSettingModified();
    partial void OnInterleavedThinkingChanged(string value) => OnManualGenerationSettingModified();
    partial void OnInlineImageQualityChanged(string value) => OnManualGenerationSettingModified();
    partial void OnSendInlineMediaChanged(bool value) => OnManualGenerationSettingModified();
    partial void OnRequestReasoningChanged(bool value) => OnManualGenerationSettingModified();
    partial void OnReasoningEffortChanged(string value) => OnManualGenerationSettingModified();
    partial void OnVerbosityChanged(string value) => OnManualGenerationSettingModified();
    partial void OnLogitBiasPresetChanged(string value) => OnManualGenerationSettingModified();
    partial void OnLogitBiasDataChanged(string value) => OnManualGenerationSettingModified();
    partial void OnIsMediaSendingEnabledChanged(bool value)
    {
        OnManualGenerationSettingModified();
        OnPropertyChanged(nameof(CanConfigureImageGeneration));
        if (!value) EnableInlineImageGeneration = false;
    }
    partial void OnAllowModelMediaChanged(bool value) => OnManualGenerationSettingModified();

    partial void OnHtmlGenerationModeChanged(string value)
    {
        OnManualGenerationSettingModified();
        HtmlAggressiveness = GetHtmlAggressivenessValue(value);
        OnPropertyChanged(nameof(ActiveHtmlPromptText));
        OnPropertyChanged(nameof(ActiveHtmlPromptHeading));
        UpdateContextStats();
    }

    partial void OnIsHtmlGenerationEnabledChanged(bool value)
    {
        OnManualGenerationSettingModified();
        UpdateContextStats();
    }

    partial void OnCharacterPromptTemplateChanged(string value) => UpdateContextStats();
    partial void OnPostHistoryInstructionChanged(string value) => UpdateContextStats();

    partial void OnSelectedGenerationPresetChanged(GenerationPreset? value)
    {
        if (value is null) return;

        _isApplyingPreset = true;
        try
        {
            GenerationPresetName = value.Name;
            ActivePresetName = value.Name;
            Temperature = value.Temperature;
            MaxTokens = Math.Clamp(value.MaxTokens, 0, 2_000_000);
            ContextLimit = Math.Clamp(value.MaxContextTokens, 0, 2_000_000);
            UncapContext = value.UncapContext;
            SwipesPerGeneration = Math.Max(1, value.SwipesPerGeneration);
            StreamResponse = value.StreamResponse;
            TopP = value.TopP;
            FrequencyPenalty = value.FrequencyPenalty;
            PresencePenalty = value.PresencePenalty;
            Seed = value.Seed;
            CharacterNameInsertion = string.IsNullOrWhiteSpace(value.CharacterNameInsertion) ? "(По умолчанию)" : value.CharacterNameInsertion;
            ContinuePostfix = string.IsNullOrWhiteSpace(value.ContinuePostfix) ? "(Пробел)" : value.ContinuePostfix;
            ContinuePrefill = value.ContinuePrefill;
            MergeSystemMessages = value.MergeSystemMessages;
            EnableTools = value.EnableTools;
            InterleavedThinking = string.IsNullOrWhiteSpace(value.InterleavedThinking) ? "С момента последнего сообщения пользователя" : value.InterleavedThinking;
            SendInlineMedia = value.SendInlineMedia;
            InlineImageQuality = string.IsNullOrWhiteSpace(value.InlineImageQuality) ? "Автоопределение" : value.InlineImageQuality;
            RequestReasoning = value.RequestReasoning;
            ReasoningEffort = string.IsNullOrWhiteSpace(value.ReasoningEffort) ? "Авто" : value.ReasoningEffort;
            Verbosity = string.IsNullOrWhiteSpace(value.Verbosity) ? "Auto" : value.Verbosity;
            LogitBiasPreset = string.IsNullOrWhiteSpace(value.LogitBiasPreset) ? "Default (none)" : value.LogitBiasPreset;
            LogitBiasData = string.IsNullOrWhiteSpace(value.LogitBiasData) ? "[]" : value.LogitBiasData;

            IsMediaSendingEnabled = value.EnableMediaSending;
            AllowModelMedia = value.AllowModelMedia;
            IsHtmlGenerationEnabled = value.EnableHtmlGeneration;
            HtmlAggressiveness = Math.Clamp(value.HtmlAggressiveness, 0, 100);
            HtmlGenerationMode = NormalizeHtmlGenerationMode(value.HtmlGenerationMode, value.HtmlAggressiveness);
            HtmlAggressiveness = GetHtmlAggressivenessValue(HtmlGenerationMode);
            SystemPrompt = value.SystemPrompt;
            UpdateContextStats();
        }
        finally
        {
            _isApplyingPreset = false;
        }
    }

    partial void OnActivePresetNameChanged(string value)
    {
        OnPropertyChanged(nameof(PresetSummary));
        OnPropertyChanged(nameof(ContextMeterSummary));
    }

    partial void OnSystemPromptChanged(string value)
    {
        OnManualGenerationSettingModified();
        OnPropertyChanged(nameof(SystemPromptPreview));
        UpdateContextStats();
    }

    partial void OnSelectedProfileChanged(ConnectionProfile? value)
    {
        OnPropertyChanged(nameof(HomeApiShortcutTitle));
        OnPropertyChanged(nameof(HomeApiShortcutSubtitle));
        if (value is null) return;

        ProfileName = value.Name;
        BaseUrl = value.BaseUrl;
        ApiKey = value.ApiKey;
        ModelName = value.ModelName ?? string.Empty;

        AvailableModels.Clear();
        if (!string.IsNullOrWhiteSpace(ModelName))
        {
            AvailableModels.Add(ModelName);
        }

        if (!_isInitializing && !_isUpdatingProfileList)
        {
            _ = _db.SetActiveProfileAsync(value.Id);
        }
    }
}
