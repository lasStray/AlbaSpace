using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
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
    private const double CharacterMarqueeCardStride = 226;
    private readonly DatabaseService _db;
    private readonly LlmClientService _llm;
    private readonly GoogleTranslateService _googleTranslateService;
    private readonly IPromptMetadataProvider _promptMetadataProvider;
    private readonly PromptCompiler _promptCompiler;
    private readonly PromptStateManager _promptStateManager;
    private readonly HumanMemoryEngine _memoryEngine;
    private readonly SceneStateEngine _sceneEngine;
    private readonly WrecAndRoadwayService _wrecAndRoadway;
    private readonly ImageGenerationService _imageGenerationService = new();
    private readonly Random _rng = new();
    private readonly HashSet<Message> _observedMessages = new();
    private Chat? _currentChat;
    private readonly Dictionary<int, int> _chatHistoryTokenCounts = new();
    private List<CharacterActivityStats> _characterActivityStats = new();
    private bool _isInitializing;
    private bool _isUpdatingProfileList;
    private bool _isLoadingChatFields;
    private int _searchVersion;
    private HashSet<int> _fullTextMatchedChatIds = new();
    private CancellationTokenSource? _toastCts;
    private CancellationTokenSource? _generationCts;
    private CharacterCardData? _pendingCharacterCardImport;
    private string? _pendingCharacterCardImportPath;
    private string _descriptionExpansionPrompt = CharacterConstructorViewModel.DefaultDescriptionExpansionPrompt;
    private string _firstMessageExpansionPrompt = CharacterConstructorViewModel.DefaultFirstMessageExpansionPrompt;


    public MainWindowViewModel()
        : this(new DatabaseService(), new LlmClientService(), new GoogleTranslateService(), new PromptMetadataCommentProvider())
    {
    }

    public MainWindowViewModel(
        DatabaseService databaseService,
        LlmClientService llmClientService,
        GoogleTranslateService googleTranslateService,
        IPromptMetadataProvider promptMetadataProvider)
    {
        _db = databaseService;
        _llm = llmClientService;
        _googleTranslateService = googleTranslateService;
        _promptMetadataProvider = promptMetadataProvider;
        _promptCompiler = new PromptCompiler(_promptMetadataProvider);
        _promptStateManager = new PromptStateManager(_promptMetadataProvider);
        PromptWorkspace = new PromptWorkspaceViewModel(
            new PromptModuleWorkspaceDataSource(
                PromptModules,
                _promptMetadataProvider,
                async (items, cancellationToken) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await _db.SavePromptModulesAsync(items.Cast<PromptModule>());
                    UpdateContextStats();
                }),
            _promptMetadataProvider,
            _promptStateManager);

        CharacterConstructor = new CharacterConstructorViewModel(
            CreateCharacterFromConstructorAsync,
            UpdateCharacterFromConstructorAsync,
            returnSection =>
            {
                if (!string.IsNullOrWhiteSpace(returnSection))
                {
                    ActiveRailSection = returnSection;
                    IsSectionPanelOpen = true;
                }
                else
                {
                    IsSectionPanelOpen = false;
                }
            },
            message => StatusMessage = message,
            () => OnPropertyChanged(nameof(SectionPanelTitle)),
            OpenLorebookFromCharacterEditor,
            ExpandCharacterDescriptionAsync,
            SaveCharacterDescriptionPromptAsync);

        PersonaEditor = new PersonaEditorViewModel(SaveEditedPersonaAsync);
        LorebookWorkspace = new LorebookWorkspaceViewModel(_db, message =>
        {
            StatusMessage = message;
            OnPropertyChanged(nameof(ActiveLorebooksBadge));
        }, () => CurrentChatMacroContext);
        LorebookWorkspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LorebookWorkspaceViewModel.EnabledBooksCount) or nameof(LorebookWorkspaceViewModel.Summary))
                OnPropertyChanged(nameof(ActiveLorebooksBadge));
        };
        LorebookWorkspace.Books.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ActiveLorebooksBadge));

        _memoryEngine = new HumanMemoryEngine(_db, _llm);
        _sceneEngine = new SceneStateEngine(_db, _llm);
        _wrecAndRoadway = new WrecAndRoadwayService(_db, _llm);

        void OpenMemorySection(int? tab = null)
        {
            IsSettingsOpen = false;
            ActiveRailSection = "memory";
            if (tab.HasValue)
                MemoryWorkspace.SelectedTab = tab.Value;
            IsLeftPanelCollapsed = true;
            IsSectionPanelOpen = true;
        }

        void OpenSceneSection()
        {
            IsSettingsOpen = false;
            ActiveRailSection = "scene";
            IsLeftPanelCollapsed = true;
            IsSectionPanelOpen = true;
        }

        SceneWorkspace = new SceneWorkspaceViewModel(
            _db,
            _sceneEngine,
            () => Messages.ToList(),
            () => Profiles.ToList(),
            BuildActiveProfile,
            () => ActivePersonaName,
            message => StatusMessage = message,
            () => _ = OpenPromptInspectorAsync(null),
            () => OpenMemorySection(0),
            async () =>
            {
                if (_currentChat is not null)
                    await MemoryWorkspace.LoadForChatAsync(_currentChat);
            });

        MemoryWorkspace = new MemoryWorkspaceViewModel(
            _db,
            _memoryEngine,
            () => _currentChat,
            () => Messages.ToList(),
            () => Profiles,
            BuildActiveProfile,
            () => ActivePersonaName,
            message => StatusMessage = message,
            () => _ = OpenPromptInspectorAsync(null),
            openSceneSection: OpenSceneSection,
            wrecService: _wrecAndRoadway,
            onMemorySceneSaved: async memState =>
            {
                if (_currentChat is not null)
                {
                    await _sceneEngine.MirrorMemoryStateToSceneAsync(_currentChat.Id, memState);
                    await SceneWorkspace.LoadForChatAsync(_currentChat);
                }
            });

        PromptInspector = new PromptInspectorViewModel(
            _db,
            _llm,
            _memoryEngine,
            _sceneEngine,
            BuildPromptInspectorSnapshot,
            message => StatusMessage = message,
            () =>
            {
                IsSettingsOpen = false;
                ActiveRailSection = "generation";
                SelectedGenerationTab = 1;
                IsLeftPanelCollapsed = true;
                IsSectionPanelOpen = true;
            },
            () => OpenMemorySection(5),
            OpenSceneSection);

        Messages.CollectionChanged += (_, e) =>
        {
            if (e.OldItems is null && e.NewItems is null)
            {
                foreach (var message in _observedMessages)
                    message.PropertyChanged -= CurrentChatMessage_PropertyChanged;
                _observedMessages.Clear();
            }

            if (e.OldItems is not null)
            {
                foreach (Message message in e.OldItems)
                {
                    if (_observedMessages.Remove(message))
                        message.PropertyChanged -= CurrentChatMessage_PropertyChanged;
                }
            }

            if (e.NewItems is not null)
            {
                foreach (Message message in e.NewItems)
                {
                    if (_observedMessages.Add(message))
                        message.PropertyChanged += CurrentChatMessage_PropertyChanged;
                }
            }

            UpdateContextStats();
            UpdateSelectedChatMessageSummary();
            if (SelectedChat is not null)
                UpdateGalleryTokenCount(SelectedChat, Messages.Sum(message => EstimateTokens(message.Content)));
            RefreshCharacterGalleryItems();
            OnPropertyChanged(nameof(IsEmptyChatState));
        };

        Chats.CollectionChanged += (_, e) =>
        {
            OnPropertyChanged(nameof(ChatsCount));

            if (e.OldItems is not null)
            {
                foreach (Chat chat in e.OldItems)
                {
                    chat.PropertyChanged -= CharacterGalleryChat_PropertyChanged;
                    _chatHistoryTokenCounts.Remove(chat.Id);
                }
            }

            if (e.NewItems is not null)
            {
                foreach (Chat chat in e.NewItems)
                {
                    chat.PropertyChanged += CharacterGalleryChat_PropertyChanged;
                    chat.AvatarBitmap ??= LocalMediaStorageService.TryLoadBitmap(chat.AvatarPath);
                }
            }

            RefreshCharacterGalleryItems();
            RefreshCurrentCharacterChats();
            LorebookWorkspace.RefreshCharacters(CharacterGalleryItems
                .Where(item => !item.IsAddCard)
                .Select(item => item.Name));
        };

        SeedUiPreviewCollections();
        InitializePersonaGallery(syncWithSettingsAvatar: false);
        _ = InitializeAsync();
    }

    private void ScheduleToastDismiss(string value)
    {
        var previous = _toastCts;
        _toastCts = null;
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }

        if (string.IsNullOrWhiteSpace(value) || IsBusy)
            return;

        var cts = new CancellationTokenSource();
        _toastCts = cts;
        var delayMs = value.Contains("Ошибка", StringComparison.OrdinalIgnoreCase) ||
                      value.Contains("Не удалось", StringComparison.OrdinalIgnoreCase)
            ? 6000
            : 3200;

        _ = AutoDismissToastAsync(delayMs, cts.Token);
    }

    private async Task AutoDismissToastAsync(int delayMs, CancellationToken token)
    {
        try
        {
            await Task.Delay(delayMs, token);
            if (!token.IsCancellationRequested && !IsBusy)
            {
                StatusMessage = string.Empty;
            }
        }
        catch (TaskCanceledException)
        {
        }
    }

    private async Task InitializeAsync()
    {
        _isInitializing = true;
        try
        {
            IsBusy = true;
            StatusMessage = "Загрузка базы...";

            await _db.InitializeAsync();

            var loadedProfiles = await _db.GetProfilesAsync();
            foreach (var p in loadedProfiles)
            {
                Profiles.Add(p);
            }

            SelectedProfile = Profiles.FirstOrDefault(p => p.IsActive) ?? Profiles.FirstOrDefault();

            var gen = await _db.GetGenerationSettingsAsync();
            _descriptionExpansionPrompt = string.IsNullOrWhiteSpace(gen.DescriptionExpansionPrompt)
                ? CharacterConstructorViewModel.DefaultDescriptionExpansionPrompt
                : gen.DescriptionExpansionPrompt;
            _firstMessageExpansionPrompt = string.IsNullOrWhiteSpace(gen.FirstMessageExpansionPrompt)
                ? CharacterConstructorViewModel.DefaultFirstMessageExpansionPrompt
                : gen.FirstMessageExpansionPrompt;
            CharacterConstructor.DescriptionExpansionPrompt = _descriptionExpansionPrompt;
            CharacterConstructor.FirstMessageExpansionPrompt = _firstMessageExpansionPrompt;
            var originalUserAvatarPath = gen.UserAvatarPath;
            gen.UserAvatarPath = LocalMediaStorageService.PersistExistingAvatar(gen.UserAvatarPath, "user");
            if (!string.Equals(originalUserAvatarPath, gen.UserAvatarPath, StringComparison.OrdinalIgnoreCase))
                await _db.SaveGenerationSettingsAsync(gen);

            Temperature = gen.Temperature;
            MaxTokens = Math.Clamp(gen.MaxTokens, 0, 2_000_000);
            ContextLimit = Math.Clamp(gen.MaxContextTokens, 0, 2_000_000);
            UncapContext = gen.UncapContext;
            SwipesPerGeneration = Math.Max(1, gen.SwipesPerGeneration);
            StreamResponse = gen.StreamResponse;
            TopP = gen.TopP;
            FrequencyPenalty = gen.FrequencyPenalty;
            PresencePenalty = gen.PresencePenalty;
            Seed = gen.Seed;
            CharacterNameInsertion = string.IsNullOrWhiteSpace(gen.CharacterNameInsertion) ? "(По умолчанию)" : gen.CharacterNameInsertion;
            ContinuePostfix = string.IsNullOrWhiteSpace(gen.ContinuePostfix) ? "(Пробел)" : gen.ContinuePostfix;
            ContinuePrefill = gen.ContinuePrefill;
            MergeSystemMessages = gen.MergeSystemMessages;
            EnableTools = gen.EnableTools;
            InterleavedThinking = string.IsNullOrWhiteSpace(gen.InterleavedThinking) ? "С момента последнего сообщения пользователя" : gen.InterleavedThinking;
            SendInlineMedia = gen.SendInlineMedia;
            InlineImageQuality = string.IsNullOrWhiteSpace(gen.InlineImageQuality) ? "Автоопределение" : gen.InlineImageQuality;
            RequestReasoning = gen.RequestReasoning;
            ReasoningEffort = string.IsNullOrWhiteSpace(gen.ReasoningEffort) ? "Авто" : gen.ReasoningEffort;
            Verbosity = string.IsNullOrWhiteSpace(gen.Verbosity) ? "Auto" : gen.Verbosity;
            LogitBiasPreset = string.IsNullOrWhiteSpace(gen.LogitBiasPreset) ? "Default (none)" : gen.LogitBiasPreset;
            LogitBiasData = string.IsNullOrWhiteSpace(gen.LogitBiasData) ? "[]" : gen.LogitBiasData;
            IsMediaSendingEnabled = gen.EnableMediaSending;
            AllowModelMedia = gen.AllowModelMedia;
            EnableInlineImageGeneration = gen.EnableInlineImageGeneration;
            ImageGenerationProvider = string.IsNullOrWhiteSpace(gen.ImageGenerationProvider) ? "OpenAI" : gen.ImageGenerationProvider;
            ImageGenerationBaseUrl = string.IsNullOrWhiteSpace(gen.ImageGenerationBaseUrl) ? "https://api.openai.com/v1" : gen.ImageGenerationBaseUrl;
            ImageGenerationRawEndpoint = gen.ImageGenerationRawEndpoint;
            ImageGenerationApiKey = gen.ImageGenerationApiKey ?? string.Empty;
            ImageGenerationModel = string.IsNullOrWhiteSpace(gen.ImageGenerationModel) ? "gpt-image-1" : gen.ImageGenerationModel;
            ImageGenerationSize = string.IsNullOrWhiteSpace(gen.ImageGenerationSize) ? "1024x1024" : gen.ImageGenerationSize;
            ImageGenerationQuality = string.IsNullOrWhiteSpace(gen.ImageGenerationQuality) ? "medium" : gen.ImageGenerationQuality;
            ImageGenerationAspectRatio = string.IsNullOrWhiteSpace(gen.ImageGenerationAspectRatio) ? "1:1" : gen.ImageGenerationAspectRatio;
            ImageGenerationImageSize = string.IsNullOrWhiteSpace(gen.ImageGenerationImageSize) ? "1K" : gen.ImageGenerationImageSize;
            ImageGenerationNegativePrompt = gen.ImageGenerationNegativePrompt ?? string.Empty;
            ImageGenerationSteps = Math.Clamp(gen.ImageGenerationSteps, 1, 150);
            ImageGenerationSampler = string.IsNullOrWhiteSpace(gen.ImageGenerationSampler) ? "k_euler_ancestral" : gen.ImageGenerationSampler;
            ImageGenerationGuidanceScale = Math.Clamp(gen.ImageGenerationGuidanceScale, 0, 50);
            ImageGenerationGuidanceRescale = Math.Clamp(gen.ImageGenerationGuidanceRescale, 0, 1);
            ImageGenerationPollIntervalSeconds = Math.Clamp(gen.ImageGenerationPollIntervalSeconds, 1, 30);
            ImageGenerationPollTimeoutSeconds = Math.Clamp(gen.ImageGenerationPollTimeoutSeconds, 30, 900);
            OfferStartupMessageTranslation = gen.OfferStartupMessageTranslation;
            _mainCharacterName = gen.MainCharacterName ?? string.Empty;
            IsHtmlGenerationEnabled = gen.EnableHtmlGeneration;
            HtmlAggressiveness = Math.Clamp(gen.HtmlAggressiveness, 0, 100);
            HtmlGenerationMode = NormalizeHtmlGenerationMode(gen.HtmlGenerationMode, gen.HtmlAggressiveness);
            SystemPrompt = gen.SystemPrompt;
            CharacterPromptTemplate = string.IsNullOrWhiteSpace(gen.CharacterPromptTemplate)
                ? GenerationSettings.DefaultCharacterPromptTemplate
                : gen.CharacterPromptTemplate;
            HtmlPromptMinimum = string.IsNullOrWhiteSpace(gen.HtmlPromptMinimum)
                ? GenerationSettings.DefaultHtmlPromptMinimum
                : gen.HtmlPromptMinimum;
            HtmlPromptNormal = string.IsNullOrWhiteSpace(gen.HtmlPromptNormal)
                ? GenerationSettings.DefaultHtmlPromptNormal
                : gen.HtmlPromptNormal;
            HtmlPromptMaximum = string.IsNullOrWhiteSpace(gen.HtmlPromptMaximum)
                ? GenerationSettings.DefaultHtmlPromptMaximum
                : gen.HtmlPromptMaximum;
            HtmlPromptAlways = string.IsNullOrWhiteSpace(gen.HtmlPromptAlways)
                ? GenerationSettings.DefaultHtmlPromptAlways
                : gen.HtmlPromptAlways;
            PostHistoryInstruction = gen.PostHistoryInstruction ?? string.Empty;
            PostHistoryRole = string.IsNullOrWhiteSpace(gen.PostHistoryRole) ? "system" : gen.PostHistoryRole;
            PostHistoryDepth = Math.Clamp(gen.PostHistoryDepth, 0, 50);
            UserAvatarPath = gen.UserAvatarPath;
            UserAvatarBitmap = LocalMediaStorageService.TryLoadBitmap(gen.UserAvatarPath);
            InitializePersonaGallery(syncWithSettingsAvatar: true);
            BackgroundImagePath = gen.BackgroundImagePath;
            BackgroundBitmap = LocalMediaStorageService.TryLoadBitmap(gen.BackgroundImagePath, maxDecodeWidth: 1920);
            UserInterfaceFontFamily = string.IsNullOrWhiteSpace(gen.UserInterfaceFontFamily)
                ? "Inter"
                : gen.UserInterfaceFontFamily;

            foreach (var preset in await _db.GetGenerationPresetsAsync())
                GenerationPresets.Add(preset);
            foreach (var module in await _db.GetPromptModulesAsync())
                PromptModules.Add(module);
            SortPromptModules();
            _promptStateManager.Initialize(PromptModules.Cast<IPromptItem>());
            _promptStateManager.ApplyDesiredStates(
                PromptModules.Cast<IPromptItem>(), GetPromptStateRequests());
            PromptWorkspace.RefreshItems();
            await LorebookWorkspace.LoadAsync();

            var chats = await _db.GetChatsAsync();
            var tokenCounts = await _db.GetChatTokenCountsAsync();
            var messageSummaries = await _db.GetChatMessageSummariesAsync();
            foreach (var c in chats)
            {
                var originalAvatarPath = c.AvatarPath;
                c.AvatarPath = LocalMediaStorageService.PersistExistingAvatar(c.AvatarPath, "characters");
                if (!string.Equals(originalAvatarPath, c.AvatarPath, StringComparison.OrdinalIgnoreCase))
                    await _db.UpdateChatDetailsAsync(c);

                UpdateGalleryTokenCount(c, tokenCounts.GetValueOrDefault(c.Id));
                if (messageSummaries.TryGetValue(c.Id, out var summary))
                {
                    c.MessageCount = summary.MessageCount;
                    c.LastMessagePreview = summary.LastMessagePreview;
                }
                Chats.Add(c);
            }
            RebuildChatGroups();

            var last = Chats.FirstOrDefault();
            if (last is not null)
            {
                await LoadChatAsync(last);
            }
            else
            {
                var now = DateTime.UtcNow;
                var newId = await _db.CreateChatAsync("Новый чат");
                var chat = new Chat
                {
                    Id = newId,
                    Title = "Новый чат",
                    CreatedAt = now,
                    UpdatedAt = now.ToString("O")
                };
                Chats.Add(chat);
                RebuildChatGroups();
                await LoadChatAsync(chat);
            }

            await MemoryWorkspace.InitializeAsync();
            RefreshHomeRecentCharacters();
            IsStartPageActive = true;
            UpdateContextStats();
            StatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка запуска: {ex.Message}";
        }
        finally
        {
            _isInitializing = false;
            IsBusy = false;
        }
    }
}
