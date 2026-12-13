using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;
using AlbaSpace.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

/// <summary>
/// ViewModel для Блока Памяти: управление трёхслойной памятью, векторным RAG,
/// ультра-гибкими кейвордами, Data-Bank, автосаммари, сжатием и дорожной картой сюжета.
/// </summary>
public sealed partial class MemoryWorkspaceViewModel : ViewModelBase
{
    private readonly DatabaseService _db;
    private readonly HumanMemoryEngine _engine;
    private readonly Func<Chat?> _getCurrentChat;
    private readonly Func<List<Message>> _getCurrentMessages;
    private readonly Func<ObservableCollection<ConnectionProfile>> _getProfiles;
    private readonly Func<ConnectionProfile> _getActiveProfile;
    private readonly Func<string> _getUserName;
    private readonly Action<string> _setStatus;
    private readonly Action? _openPromptInspector;
    private readonly Action? _openSceneSection;
    private readonly WrecAndRoadwayService? _wrecService;
    private readonly Func<ChatMemoryState, Task>? _onMemorySceneSaved;

    private readonly List<MemoryEntry> _allMemories = new();
    private MemorySettings _settings = MemorySettings.CreateDefault();
    private ChatMemoryState _chatState = new();
    private MemoryEntry? _editingMemory;
    private PlotRoadmapNode? _editingRoadmapNode;
    private DataBankDocument? _editingDocument;
    private bool _suppressAutoSave;

    public ObservableCollection<MemoryEntry> FilteredMemories { get; } = new();
    public ObservableCollection<PlotRoadmapNode> RoadmapNodes { get; } = new();
    public ObservableCollection<DataBankDocument> DataBankDocuments { get; } = new();
    public ObservableCollection<DataBankGenerationDraft> DataBankGenerationDrafts { get; } = new();
    public ObservableCollection<MemoryRecallTraceItem> LastTraces { get; } = new();
    public ObservableCollection<MemorySuggestionItem> WrecSuggestions { get; } = new();
    public ObservableCollection<ConnectionProfile> AvailableProfiles => _getProfiles();

    public IReadOnlyList<string> MemoryTierFilterOptions { get; } = new[]
    {
        "Все", "Краткосрочная", "Долгосрочная", "Эпизод", "Факт мира", "Отношения", "Ядро", "Закреплённые"
    };

    public IReadOnlyList<string> MemoryTierEditOptions { get; } = new[]
    {
        "Краткосрочная", "Долгосрочная", "Эпизод", "Факт мира", "Отношения", "Ядро"
    };

    public IReadOnlyList<string> ScopeOptions { get; } = new[]
    {
        "Текущий чат", "Персонаж", "Глобально (все чаты)"
    };

    public IReadOnlyList<string> CompressionLevelOptions { get; } = new[]
    {
        "Выключено", "Лёгкое (~20%)", "Сбалансированное (~45%)", "Агрессивное (~65%)"
    };

    public IReadOnlyList<string> SummarizerModeOptions { get; } = new[]
    {
        "Только локальное сжатие (офлайн, 0₽)",
        "Текущее API-подключение чата",
        "Выделенный дешёвый профиль API"
    };

    public IReadOnlyList<string> EmbeddingModeOptions { get; } = new[]
    {
        "Встроенный гибридный вектор (из коробки, офлайн)",
        "OpenAI-совместимый /embeddings API"
    };

    public IReadOnlyList<string> RoadmapEventTypeOptions { get; } = new[]
    {
        "Событие", "Перемещение", "Диалог", "Конфликт", "Открытие", "Обещание"
    };

    public IReadOnlyList<string> InjectionRoleOptions { get; } = new[]
    {
        "system", "user", "assistant"
    };

    public IReadOnlyList<string> InjectionPositionOptions { get; } = new[]
    {
        "В системный промпт",
        "На глубину в истории (рекомендуется)",
        "Перед историей чата",
        "В конец истории"
    };

    // Вкладки Блока Памяти
    [ObservableProperty] private int _selectedTab;
    public bool IsTabOverview => SelectedTab == 0;
    public bool IsTabMemories => SelectedTab == 1;
    public bool IsTabRoadmap => SelectedTab == 2;
    public bool IsTabDataBank => SelectedTab == 3;
    public bool IsTabSettings => SelectedTab == 4;
    public bool IsTabPrompts => SelectedTab == 5;
    public bool IsTabWrec => SelectedTab == 6;

    partial void OnSelectedTabChanged(int value)
    {
        OnPropertyChanged(nameof(IsTabOverview));
        OnPropertyChanged(nameof(IsTabMemories));
        OnPropertyChanged(nameof(IsTabRoadmap));
        OnPropertyChanged(nameof(IsTabDataBank));
        OnPropertyChanged(nameof(IsTabSettings));
        OnPropertyChanged(nameof(IsTabPrompts));
        OnPropertyChanged(nameof(IsTabWrec));
        if (value == 5)
            _ = RefreshSummarizerPreviewAsync();
        if (value == 6)
            _ = RefreshWrecBlacklistCountAsync();
    }

    // Общее состояние и статус работы
    [ObservableProperty] private bool _isProcessing;
    [ObservableProperty] private string _activityStatus = string.Empty;
    public bool HasActivityStatus => !string.IsNullOrWhiteSpace(ActivityStatus);
    partial void OnActivityStatusChanged(string value) => OnPropertyChanged(nameof(HasActivityStatus));

    // Оперативная сцена (Краткосрочная память)
    [ObservableProperty] private string _currentLocation = string.Empty;
    [ObservableProperty] private string _presentCharacters = string.Empty;
    [ObservableProperty] private string _activeMood = string.Empty;
    [ObservableProperty] private string _openThreads = string.Empty;
    [ObservableProperty] private string _activeSceneSummary = string.Empty;
    [ObservableProperty] private int _lastSummarizedSeq;
    [ObservableProperty] private long _totalTokensSaved;

    // Живая диагностика последнего RAG-запроса
    [ObservableProperty] private string _lastCompiledContextPreview = string.Empty;
    [ObservableProperty] private int _lastMemoryBlockTokens;
    [ObservableProperty] private int _lastEstimatedTokensSaved;
    [ObservableProperty] private int _lastOriginalHistoryTokens;
    [ObservableProperty] private int _lastOptimizedHistoryTokens;

    public bool HasLastPreview => !string.IsNullOrWhiteSpace(LastCompiledContextPreview);
    public bool HasLastTraces => LastTraces.Count > 0;
    public int TotalMemoriesCount => _allMemories.Count;
    public int ShortTermCount => _allMemories.Count(m => m.Tier == MemoryTier.ShortTerm);
    public int LongTermCount => _allMemories.Count(m => m.Tier != MemoryTier.ShortTerm);
    public int RoadmapNodesCount => RoadmapNodes.Count;
    public int DataBankDocsCount => DataBankDocuments.Count;
    public int DataBankChunksCount => DataBankDocuments.Sum(d => d.ChunkCount);
    public bool HasFilteredMemories => FilteredMemories.Count > 0;
    public bool HasRoadmapNodes => RoadmapNodes.Count > 0;
    public bool HasDataBankDocuments => DataBankDocuments.Count > 0;
    public bool HasDataBankGenerationDrafts => DataBankGenerationDrafts.Count > 0;
    public bool HasDataBankGenerationStatus => !string.IsNullOrWhiteSpace(DataBankGenerationStatus);
    public int SelectedDataBankDraftCount => DataBankGenerationDrafts.Count(d => d.IsIncluded);
    [ObservableProperty] private int _worldKnowledgeScopeIndex = (int)MemoryScope.Character;
    [ObservableProperty] private string _dataBankGenerationStatus = string.Empty;
    partial void OnDataBankGenerationStatusChanged(string value) => OnPropertyChanged(nameof(HasDataBankGenerationStatus));

    public string HeaderSummaryLabel => IsMemoryEnabled
        ? $"Активна · Воспоминаний: {TotalMemoriesCount} · Карта: {RoadmapNodesCount} · Data-Bank: {DataBankDocsCount} · Сэкономлено: ~{TotalTokensSaved} ток."
        : "Блок памяти приостановлен (история передаётся напрямую)";

    public string CompressionSummaryLabel => LastOriginalHistoryTokens > 0
        ? $"История: {LastOriginalHistoryTokens} → {LastOptimizedHistoryTokens} ток. (+{LastMemoryBlockTokens} память) · Экономия: {LastEstimatedTokensSaved} ток."
        : "Нажмите «Предпросмотр» или отправьте сообщение для расчёта экономии токенов";

    partial void OnLastCompiledContextPreviewChanged(string value) => OnPropertyChanged(nameof(HasLastPreview));
    partial void OnLastOriginalHistoryTokensChanged(int value) => OnPropertyChanged(nameof(CompressionSummaryLabel));
    partial void OnLastOptimizedHistoryTokensChanged(int value) => OnPropertyChanged(nameof(CompressionSummaryLabel));
    partial void OnLastMemoryBlockTokensChanged(int value) => OnPropertyChanged(nameof(CompressionSummaryLabel));
    partial void OnLastEstimatedTokensSavedChanged(int value) => OnPropertyChanged(nameof(CompressionSummaryLabel));
    partial void OnTotalTokensSavedChanged(long value) => OnPropertyChanged(nameof(HeaderSummaryLabel));

    // Фильтры и редактор воспоминаний
    [ObservableProperty] private string _memoryTierFilter = "Все";
    [ObservableProperty] private string _memorySearchQuery = string.Empty;
    [ObservableProperty] private bool _isMemoryEditorOpen;
    [ObservableProperty] private string _memoryEditorHeading = "Новое воспоминание";
    [ObservableProperty] private string _draftMemoryTitle = string.Empty;
    [ObservableProperty] private string _draftMemoryContent = string.Empty;
    [ObservableProperty] private string _draftMemoryKeywords = string.Empty;
    [ObservableProperty] private string _draftMemoryLocation = string.Empty;
    [ObservableProperty] private string _draftMemoryParticipants = string.Empty;
    [ObservableProperty] private double _draftMemoryImportance = 0.75;
    [ObservableProperty] private int _draftMemoryTierIndex = 1;
    [ObservableProperty] private int _draftMemoryScopeIndex;
    [ObservableProperty] private bool _draftMemoryIsPinned;
    [ObservableProperty] private int _draftMemoryCooldownTurns;
    [ObservableProperty] private int _draftMemoryStickyTurns;
    [ObservableProperty] private string _keywordTestInput = string.Empty;
    [ObservableProperty] private string _keywordTestResultLabel = "Введите пробную фразу, чтобы проверить правило кейвордов";

    partial void OnMemoryTierFilterChanged(string value) => ApplyMemoryFilter();
    partial void OnMemorySearchQueryChanged(string value) => ApplyMemoryFilter();
    partial void OnDraftMemoryKeywordsChanged(string value) => EvaluateKeywordTest();
    partial void OnKeywordTestInputChanged(string value) => EvaluateKeywordTest();

    // Редактор дорожной карты сюжета
    [ObservableProperty] private bool _isRoadmapEditorOpen;
    [ObservableProperty] private string _roadmapEditorHeading = "Новый узел дорожной карты";
    [ObservableProperty] private string _draftNodeTitle = string.Empty;
    [ObservableProperty] private string _draftNodeSummary = string.Empty;
    [ObservableProperty] private string _draftNodeInWorldTime = string.Empty;
    [ObservableProperty] private string _draftNodeLocationFrom = string.Empty;
    [ObservableProperty] private string _draftNodeLocationTo = string.Empty;
    [ObservableProperty] private string _draftNodeParticipants = string.Empty;
    [ObservableProperty] private string _draftNodeConsequences = string.Empty;
    [ObservableProperty] private int _draftNodeEventTypeIndex;
    [ObservableProperty] private int _draftNodeSignificance = 3;
    [ObservableProperty] private bool _draftNodeIsKeyMilestone;

    // Редактор Data-Bank
    [ObservableProperty] private bool _isDataBankEditorOpen;
    [ObservableProperty] private string _dataBankEditorHeading = "Новый документ Data-Bank";
    [ObservableProperty] private string _draftDocTitle = string.Empty;
    [ObservableProperty] private string _draftDocContent = string.Empty;
    [ObservableProperty] private string _draftDocKeywords = string.Empty;
    [ObservableProperty] private int _draftDocScopeIndex;

    // Настройки Блока Памяти (из коробки уже настроены оптимально)
    [ObservableProperty] private bool _isMemoryEnabled = true;
    [ObservableProperty] private int _workingMemoryMessages = 16;
    [ObservableProperty] private bool _enableHistoryWindowCompression = true;
    [ObservableProperty] private int _compressionLevelIndex = 2;
    [ObservableProperty] private int _memoryTokenBudget = 1800;
    [ObservableProperty] private int _injectionDepth = 4;
    [ObservableProperty] private bool _autoSummarizeEnabled = true;
    [ObservableProperty] private int _autoSummarizeEveryMessages = 8;
    [ObservableProperty] private int _summarizerModeIndex = 1;
    [ObservableProperty] private ConnectionProfile? _selectedSummarizerProfile;
    [ObservableProperty] private string _summarizerModelOverride = string.Empty;
    [ObservableProperty] private int _embeddingModeIndex;
    [ObservableProperty] private ConnectionProfile? _selectedEmbeddingProfile;
    [ObservableProperty] private string _embeddingModelOverride = "text-embedding-3-small";
    [ObservableProperty] private int _topKMemories = 6;
    [ObservableProperty] private int _topKDataBankChunks = 3;
    [ObservableProperty] private double _minRelevanceScore = 0.22;
    [ObservableProperty] private int _keywordScanDepth = 6;
    [ObservableProperty] private bool _enableRecursiveKeywords = true;
    [ObservableProperty] private bool _enableForgettingCurve = true;
    [ObservableProperty] private double _forgettingHalfLifeDays = 14.0;
    [ObservableProperty] private bool _includeRoadmapInContext = true;
    [ObservableProperty] private int _maxRoadmapNodesInContext = 10;
    [ObservableProperty] private int _dataBankChunkSize = 650;
    [ObservableProperty] private int _dataBankChunkOverlap = 120;

    // Настройки промптов и инжекта Блока Памяти
    [ObservableProperty] private string _injectionRole = "system";
    [ObservableProperty] private int _injectionPositionIndex = 1;
    [ObservableProperty] private double _summarizerTemperature = 0.2;
    [ObservableProperty] private int _summarizerMaxTokens = 1100;
    [ObservableProperty] private string _summarizerSystemPrompt = MemorySettings.DefaultSummarizerSystemPrompt;
    [ObservableProperty] private string _summarizerUserPromptTemplate = MemorySettings.DefaultSummarizerUserPromptTemplate;
    [ObservableProperty] private string _memoryInjectionWrapperTemplate = MemorySettings.DefaultMemoryInjectionWrapperTemplate;
    [ObservableProperty] private string _sceneSectionHeader = MemorySettings.DefaultSceneSectionHeader;
    [ObservableProperty] private string _roadmapSectionHeader = MemorySettings.DefaultRoadmapSectionHeader;
    [ObservableProperty] private string _longTermSectionHeader = MemorySettings.DefaultLongTermSectionHeader;
    [ObservableProperty] private string _dataBankSectionHeader = MemorySettings.DefaultDataBankSectionHeader;

    // Продвинутые механики (Multi-Query RAG, Turn-Based Aging, Core Promotion, Consolidation, Delay, Protect/Query, Separate Data-Bank, Popup+Fade, Continuity Guard)
    [ObservableProperty] private bool _enableMultiQueryRag = true;
    [ObservableProperty] private int _multiQueryCount = 4;
    [ObservableProperty] private bool _useTurnBasedAging = true;
    [ObservableProperty] private int _agingGraceMessages = 80;
    [ObservableProperty] private double _agingRatePerInterval = 0.08;
    [ObservableProperty] private double _agingFloor = 0.35;
    [ObservableProperty] private bool _enableAutoCorePromotion = true;
    [ObservableProperty] private int _corePromotionMinMessages = 20;
    [ObservableProperty] private double _corePromotionImportanceThreshold = 0.90;
    [ObservableProperty] private bool _enableAutoConsolidation = true;
    [ObservableProperty] private int _consolidationMinRecords = 6;
    [ObservableProperty] private int _summarizationDelayMessages = 1;
    [ObservableProperty] private int _ragProtectRecentMessages = 5;
    [ObservableProperty] private int _ragQueryRecentMessages = 3;
    [ObservableProperty] private bool _separateDataBankInjection;
    [ObservableProperty] private string _dataBankInjectionRole = "system";
    [ObservableProperty] private int _dataBankInjectionPositionIndex = 1;
    [ObservableProperty] private int _dataBankInjectionDepth = 5;
    [ObservableProperty] private string _dataBankInjectionWrapperTemplate = MemorySettings.DefaultDataBankInjectionWrapperTemplate;
    [ObservableProperty] private bool _enablePopupMemories = true;
    [ObservableProperty] private int _popupMemoryChancePercent = 10;
    [ObservableProperty] private int _popupMemoryFadePercent = 3;
    [ObservableProperty] private bool _stripMainNamesFromKeywords = true;
    [ObservableProperty] private bool _enableContinuityGuard = true;
    [ObservableProperty] private string _ragQueryRewritePrompt = MemorySettings.DefaultRagQueryRewritePrompt;
    [ObservableProperty] private string _wrecSuggestionsSystemPrompt = MemorySettings.DefaultWrecSuggestionsSystemPrompt;
    [ObservableProperty] private string _roadwaySystemPrompt = MemorySettings.DefaultRoadwaySystemPrompt;
    [ObservableProperty] private string _roadwayImpersonatePrompt = MemorySettings.DefaultRoadwayImpersonatePrompt;

    // WREC AI-предложения (Update-by-ID + Blacklist + Revise)
    [ObservableProperty] private string _wrecReviseInstruction = string.Empty;
    [ObservableProperty] private int _wrecBlacklistCount;
    public bool HasWrecSuggestions => WrecSuggestions.Count > 0;

    // Предпросмотр реального запроса к модели автосаммаризации
    [ObservableProperty] private string _summarizerPreviewMeta = "Нажмите «Обновить предпросмотр», чтобы увидеть точный запрос к модели саммари";
    [ObservableProperty] private string _summarizerPreviewUserPrompt = string.Empty;
    public bool HasSummarizerPreview => !string.IsNullOrWhiteSpace(SummarizerPreviewUserPrompt);
    partial void OnSummarizerPreviewUserPromptChanged(string value) => OnPropertyChanged(nameof(HasSummarizerPreview));

    public bool IsDedicatedSummarizerMode => SummarizerModeIndex == (int)SummarizerProviderMode.DedicatedCheapProfile;
    public bool IsApiEmbeddingMode => EmbeddingModeIndex == (int)EmbeddingProviderMode.OpenAiCompatibleApi;

    partial void OnSummarizerModeIndexChanged(int value) => OnPropertyChanged(nameof(IsDedicatedSummarizerMode));
    partial void OnEmbeddingModeIndexChanged(int value) => OnPropertyChanged(nameof(IsApiEmbeddingMode));

    partial void OnIsMemoryEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(HeaderSummaryLabel));
        if (!_suppressAutoSave)
            _ = PersistSettingsSilentlyAsync();
    }

    public MemoryWorkspaceViewModel(
        DatabaseService db,
        HumanMemoryEngine engine,
        Func<Chat?> getCurrentChat,
        Func<List<Message>> getCurrentMessages,
        Func<ObservableCollection<ConnectionProfile>> getProfiles,
        Func<ConnectionProfile> getActiveProfile,
        Func<string> getUserName,
        Action<string> setStatus,
        Action? openPromptInspector = null,
        Action? openSceneSection = null,
        WrecAndRoadwayService? wrecService = null,
        Func<ChatMemoryState, Task>? onMemorySceneSaved = null)
    {
        _db = db;
        _engine = engine;
        _getCurrentChat = getCurrentChat;
        _getCurrentMessages = getCurrentMessages;
        _getProfiles = getProfiles;
        _getActiveProfile = getActiveProfile;
        _getUserName = getUserName;
        _setStatus = setStatus;
        _openPromptInspector = openPromptInspector;
        _openSceneSection = openSceneSection;
        _wrecService = wrecService;
        _onMemorySceneSaved = onMemorySceneSaved;

        FilteredMemories.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasFilteredMemories));
        WrecSuggestions.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasWrecSuggestions));
        RoadmapNodes.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasRoadmapNodes));
            OnPropertyChanged(nameof(RoadmapNodesCount));
            OnPropertyChanged(nameof(HeaderSummaryLabel));
        };
        DataBankDocuments.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasDataBankDocuments));
            OnPropertyChanged(nameof(DataBankDocsCount));
            OnPropertyChanged(nameof(DataBankChunksCount));
            OnPropertyChanged(nameof(HeaderSummaryLabel));
        };
        DataBankGenerationDrafts.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasDataBankGenerationDrafts));
            OnPropertyChanged(nameof(SelectedDataBankDraftCount));
        };
        LastTraces.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasLastTraces));
    }

    public async Task InitializeAsync()
    {
        _settings = await _db.GetMemorySettingsAsync();
        ApplySettingsToProperties(_settings);
        if (_getCurrentChat() is { } chat)
            await LoadForChatAsync(chat);
    }

    public async Task LoadForChatAsync(Chat? chat)
    {
        _allMemories.Clear();
        FilteredMemories.Clear();
        RoadmapNodes.Clear();
        DataBankDocuments.Clear();
        DataBankGenerationDrafts.Clear();
        DataBankGenerationStatus = string.Empty;
        LastTraces.Clear();
        LastCompiledContextPreview = string.Empty;
        LastMemoryBlockTokens = 0;
        LastEstimatedTokensSaved = 0;
        LastOriginalHistoryTokens = 0;
        LastOptimizedHistoryTokens = 0;

        if (chat is null)
        {
            _chatState = new ChatMemoryState();
            ApplyChatStateToProperties(_chatState);
            NotifyCountsChanged();
            return;
        }

        _chatState = await _db.GetChatMemoryStateAsync(chat.Id);
        ApplyChatStateToProperties(_chatState);

        var memories = await _db.GetMemoryEntriesForChatAsync(chat.Id, chat.CharacterName);
        _allMemories.AddRange(memories);
        ApplyMemoryFilter();

        var roadmap = await _db.GetRoadmapNodesAsync(chat.Id);
        foreach (var node in roadmap)
            RoadmapNodes.Add(node);

        var docs = await _db.GetDataBankDocumentsAsync(chat.Id, chat.CharacterName);
        foreach (var doc in docs)
            DataBankDocuments.Add(doc);

        NotifyCountsChanged();
    }

    public void ApplyLiveContextResult(MemoryContextResult result)
    {
        Dispatcher.UIThread.Post(() =>
        {
            LastCompiledContextPreview = result.CompiledMemoryBlock;
            LastMemoryBlockTokens = result.MemoryBlockTokens;
            LastOriginalHistoryTokens = result.OriginalHistoryTokens;
            LastOptimizedHistoryTokens = result.OptimizedHistoryTokens;
            LastEstimatedTokensSaved = result.EstimatedTokensSaved;

            LastTraces.Clear();
            foreach (var trace in result.Traces)
                LastTraces.Add(trace);

            if (result.EstimatedTokensSaved > 0)
            {
                _chatState.TotalTokensSaved += result.EstimatedTokensSaved;
                TotalTokensSaved = _chatState.TotalTokensSaved;
            }
        });
    }

    [RelayCommand]
    private void SelectTab(string? tabIndex)
    {
        if (int.TryParse(tabIndex, out var idx))
            SelectedTab = Math.Clamp(idx, 0, 6);
    }

    [RelayCommand]
    private void OpenPromptInspector() => _openPromptInspector?.Invoke();

    [RelayCommand]
    private void OpenSceneSummary() => _openSceneSection?.Invoke();

    // --- WREC AI-предложения (Update-by-ID + Blacklist + Revise) ---

    private async Task RefreshWrecBlacklistCountAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null) { WrecBlacklistCount = 0; return; }
        var scene = await _db.GetChatSceneStateAsync(chat.Id);
        WrecBlacklistCount = scene.RejectedSuggestionKeys.Count;
    }

    [RelayCommand]
    private async Task ScanWrecSuggestionsAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null || _wrecService is null || IsProcessing) return;

        IsProcessing = true;
        ActivityStatus = "WREC анализирует переписку и ищет новые записи / обновления по ID…";
        try
        {
            var (items, status) = await _wrecService.GenerateMemorySuggestionsAsync(
                chat, _getCurrentMessages(), AvailableProfiles.ToList(), _getActiveProfile(), _getUserName());
            WrecSuggestions.Clear();
            foreach (var it in items) WrecSuggestions.Add(it);
            await RefreshWrecBlacklistCountAsync();
            ActivityStatus = status;
            _setStatus(status);
        }
        catch (Exception ex)
        {
            ActivityStatus = $"Ошибка WREC: {ex.Message}";
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private async Task ReviseWrecSuggestionsAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null || _wrecService is null || IsProcessing) return;
        if (string.IsNullOrWhiteSpace(WrecReviseInstruction))
        {
            ActivityStatus = "Введите инструкцию, как переработать предложения (например: «объедини записи о таверне»)";
            return;
        }

        IsProcessing = true;
        ActivityStatus = "WREC пересматривает предложения по вашей инструкции…";
        try
        {
            var (items, status) = await _wrecService.GenerateMemorySuggestionsAsync(
                chat,
                _getCurrentMessages(),
                AvailableProfiles.ToList(),
                _getActiveProfile(),
                _getUserName(),
                reviseInstruction: WrecReviseInstruction.Trim(),
                previousSuggestions: WrecSuggestions.ToList());
            WrecSuggestions.Clear();
            foreach (var it in items) WrecSuggestions.Add(it);
            WrecReviseInstruction = string.Empty;
            ActivityStatus = status;
        }
        catch (Exception ex)
        {
            ActivityStatus = $"Ошибка Revise: {ex.Message}";
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private async Task AcceptWrecSuggestionAsync(MemorySuggestionItem? item)
    {
        var chat = _getCurrentChat();
        if (chat is null || item is null) return;

        MemoryEntry entry;
        if (item.TargetMemoryId is > 0 && _allMemories.FirstOrDefault(m => m.Id == item.TargetMemoryId.Value) is { } existing)
        {
            entry = existing;
            entry.Title = item.Title.Trim();
            entry.Content = item.Content.Trim();
            entry.Keywords = item.Keywords.Trim();
            if (!string.IsNullOrWhiteSpace(item.Location)) entry.Location = item.Location.Trim();
            entry.Importance = Math.Clamp(item.Importance, 0.1, 1.0);
            entry.LastAccessedAt = DateTime.UtcNow;
        }
        else
        {
            entry = new MemoryEntry
            {
                ChatId = chat.Id,
                CharacterName = chat.CharacterName,
                Scope = MemoryScope.Chat,
                Tier = item.Tier,
                Title = item.Title.Trim(),
                Content = item.Content.Trim(),
                Keywords = item.Keywords.Trim(),
                Location = item.Location.Trim(),
                Importance = Math.Clamp(item.Importance, 0.1, 1.0),
                DecayStrength = 1.0,
                PopupChancePercent = PopupMemoryChancePercent,
                SourceType = "wrec",
                IsEnabled = true
            };
            _allMemories.Insert(0, entry);
        }

        var embProfile = HumanMemoryEngine.ResolveEmbeddingProfile(_settings, AvailableProfiles.ToList(), _getActiveProfile());
        await _engine.SaveMemoryWithEmbeddingAsync(entry, _settings, embProfile);
        WrecSuggestions.Remove(item);
        ApplyMemoryFilter();
        NotifyCountsChanged();
        ActivityStatus = item.IsUpdate
            ? $"Запись #{entry.Id} «{entry.Title}» обновлена (WREC)"
            : $"Запись «{entry.Title}» добавлена в память (WREC)";
    }

    [RelayCommand]
    private async Task RejectWrecSuggestionAsync(MemorySuggestionItem? item)
    {
        var chat = _getCurrentChat();
        if (chat is null || item is null) return;

        var scene = await _db.GetChatSceneStateAsync(chat.Id);
        var key = string.IsNullOrWhiteSpace(item.SuggestionKey)
            ? WrecAndRoadwayService.NormalizeSuggestionKey(item.Title)
            : item.SuggestionKey;
        if (!scene.RejectedSuggestionKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
        {
            scene.RejectedSuggestionKeys.Add(key);
            await _db.SaveChatSceneStateAsync(scene);
        }
        WrecSuggestions.Remove(item);
        WrecBlacklistCount = scene.RejectedSuggestionKeys.Count;
        ActivityStatus = $"Тема «{item.Title}» добавлена в чёрный список WREC";
    }

    [RelayCommand]
    private async Task ClearWrecBlacklistAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null) return;
        var scene = await _db.GetChatSceneStateAsync(chat.Id);
        scene.RejectedSuggestionKeys.Clear();
        await _db.SaveChatSceneStateAsync(scene);
        WrecBlacklistCount = 0;
        ActivityStatus = "Чёрный список отклонённых предложений WREC очищен";
    }

    [RelayCommand]
    private async Task RefreshSummarizerPreviewAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null)
        {
            SummarizerPreviewMeta = "Откройте чат, чтобы увидеть реальный промпт саммаризатора";
            SummarizerPreviewUserPrompt = string.Empty;
            return;
        }

        try
        {
            var draftSettings = BuildSettingsFromProperties();
            var preview = await _engine.BuildSummarizerPreviewAsync(
                chat,
                _getCurrentMessages(),
                AvailableProfiles.ToList(),
                _getActiveProfile(),
                _getUserName(),
                draftSettings);

            SummarizerPreviewMeta = $"{preview.ModeLabel} · Модель: {preview.ModelName} · Сообщений в порции: {preview.BatchMessageCount} · ~{preview.EstimatedTokens:N0} ток. (temp {preview.Temperature:0.00}, max {preview.MaxTokens})";
            SummarizerPreviewUserPrompt = preview.UserPrompt;
        }
        catch (Exception ex)
        {
            SummarizerPreviewMeta = $"Не удалось собрать предпросмотр: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ResetMemoryPromptsToDefaultAsync()
    {
        InjectionRole = "system";
        InjectionPositionIndex = 1;
        SummarizerTemperature = 0.2;
        SummarizerMaxTokens = 1100;
        SummarizerSystemPrompt = MemorySettings.DefaultSummarizerSystemPrompt;
        SummarizerUserPromptTemplate = MemorySettings.DefaultSummarizerUserPromptTemplate;
        MemoryInjectionWrapperTemplate = MemorySettings.DefaultMemoryInjectionWrapperTemplate;
        SceneSectionHeader = MemorySettings.DefaultSceneSectionHeader;
        RoadmapSectionHeader = MemorySettings.DefaultRoadmapSectionHeader;
        LongTermSectionHeader = MemorySettings.DefaultLongTermSectionHeader;
        DataBankSectionHeader = MemorySettings.DefaultDataBankSectionHeader;
        DataBankInjectionRole = "system";
        DataBankInjectionPositionIndex = 1;
        DataBankInjectionDepth = 5;
        DataBankInjectionWrapperTemplate = MemorySettings.DefaultDataBankInjectionWrapperTemplate;
        RagQueryRewritePrompt = MemorySettings.DefaultRagQueryRewritePrompt;
        WrecSuggestionsSystemPrompt = MemorySettings.DefaultWrecSuggestionsSystemPrompt;
        RoadwaySystemPrompt = MemorySettings.DefaultRoadwaySystemPrompt;
        RoadwayImpersonatePrompt = MemorySettings.DefaultRoadwayImpersonatePrompt;

        await SaveSettingsAsync();
        await RefreshSummarizerPreviewAsync();
        ActivityStatus = "Промпты и шаблоны Блока Памяти сброшены к стандартным";
    }

    // --- Обзор, ручной запуск саммари, предпросмотр, реиндексация ---

    [RelayCommand]
    private async Task SaveSceneStateAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null) return;

        _chatState.ChatId = chat.Id;
        _chatState.CurrentLocation = CurrentLocation.Trim();
        _chatState.PresentCharacters = PresentCharacters.Trim();
        _chatState.ActiveMood = ActiveMood.Trim();
        _chatState.OpenThreads = OpenThreads.Trim();
        _chatState.ActiveSceneSummary = ActiveSceneSummary.Trim();

        await _db.SaveChatMemoryStateAsync(_chatState);
        if (_onMemorySceneSaved is not null)
            await _onMemorySceneSaved(_chatState);
        ActivityStatus = "Оперативная сцена сохранена и синхронизирована со Сводкой текущей сцены";
        _setStatus("Состояние текущей сцены обновлено");
    }

    [RelayCommand]
    private async Task RefreshLivePreviewAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null || IsProcessing) return;

        IsProcessing = true;
        ActivityStatus = "Расчёт контекста памяти…";
        try
        {
            var result = await _engine.PrepareContextAsync(
                chat,
                _getCurrentMessages(),
                AvailableProfiles.ToList(),
                _getActiveProfile(),
                recordUsage: false);

            ApplyLiveContextResult(result);
            ActivityStatus = result.WasApplied
                ? $"Собрано {result.Traces.Count} блоков памяти ({result.MemoryBlockTokens} ток.)"
                : "Память пока пуста — отправьте несколько сообщений или нажмите «Обновить память сейчас»";
        }
        catch (Exception ex)
        {
            ActivityStatus = $"Ошибка предпросмотра: {ex.Message}";
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private async Task ConsolidateNowAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null || IsProcessing) return;

        IsProcessing = true;
        ActivityStatus = "Анализ диалога, извлечение фактов и обновление дорожной карты…";
        try
        {
            var report = await _engine.ConsolidateIfNeededAsync(
                chat,
                _getCurrentMessages(),
                AvailableProfiles.ToList(),
                _getActiveProfile(),
                _getUserName(),
                force: true);

            if (!report.WasExecuted)
            {
                ActivityStatus = "Новых необработанных сообщений для суммаризации пока нет";
                return;
            }

            await LoadForChatAsync(chat);
            await RefreshLivePreviewInternalAsync(chat);

            var msg = $"Память обновлена ({report.ModeUsedLabel}): +{report.NewMemoriesAdded} зап., +{report.NewRoadmapNodesAdded} узлов карты";
            if (!string.IsNullOrWhiteSpace(report.Warning))
                msg += $" · {report.Warning}";
            ActivityStatus = msg;
            _setStatus(msg);
        }
        catch (Exception ex)
        {
            ActivityStatus = $"Ошибка обновления памяти: {ex.Message}";
            _setStatus(ActivityStatus);
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private async Task ReindexVectorsAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null || IsProcessing) return;

        IsProcessing = true;
        ActivityStatus = "Переиндексация векторного хранилища…";
        try
        {
            var (memCount, chunkCount) = await _engine.ReindexChatVectorsAsync(
                chat,
                AvailableProfiles.ToList(),
                _getActiveProfile());

            await LoadForChatAsync(chat);
            var msg = $"Векторы переиндексированы: воспоминаний {memCount}, чанков Data-Bank {chunkCount}";
            ActivityStatus = msg;
            _setStatus(msg);
        }
        catch (Exception ex)
        {
            ActivityStatus = $"Ошибка переиндексации: {ex.Message}";
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private async Task ClearChatMemoryAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null || IsProcessing) return;

        await _db.ClearChatMemoryAsync(chat.Id);
        await LoadForChatAsync(chat);
        ActivityStatus = "Память и дорожная карта текущего чата очищены";
        _setStatus(ActivityStatus);
    }

    // --- CRUD Воспоминаний ---

    [RelayCommand]
    private void BeginNewMemory()
    {
        _editingMemory = null;
        MemoryEditorHeading = "Новое воспоминание";
        DraftMemoryTitle = string.Empty;
        DraftMemoryContent = string.Empty;
        DraftMemoryKeywords = string.Empty;
        DraftMemoryLocation = CurrentLocation;
        DraftMemoryParticipants = PresentCharacters;
        DraftMemoryImportance = 0.75;
        DraftMemoryTierIndex = (int)MemoryTier.LongTerm;
        DraftMemoryScopeIndex = (int)MemoryScope.Chat;
        DraftMemoryIsPinned = false;
        DraftMemoryCooldownTurns = 0;
        DraftMemoryStickyTurns = 0;
        KeywordTestInput = string.Empty;
        KeywordTestResultLabel = "Введите пробную фразу, чтобы проверить правило кейвордов";
        IsMemoryEditorOpen = true;
    }

    [RelayCommand]
    private void EditMemory(MemoryEntry? entry)
    {
        if (entry is null) return;
        _editingMemory = entry;
        MemoryEditorHeading = $"Редактирование: {(string.IsNullOrWhiteSpace(entry.Title) ? entry.TierLabel : entry.Title)}";
        DraftMemoryTitle = entry.Title;
        DraftMemoryContent = entry.Content;
        DraftMemoryKeywords = entry.Keywords;
        DraftMemoryLocation = entry.Location;
        DraftMemoryParticipants = entry.Participants;
        DraftMemoryImportance = entry.Importance;
        DraftMemoryTierIndex = (int)entry.Tier;
        DraftMemoryScopeIndex = (int)entry.Scope;
        DraftMemoryIsPinned = entry.IsPinned;
        DraftMemoryCooldownTurns = entry.CooldownTurns;
        DraftMemoryStickyTurns = entry.StickyTurns;
        EvaluateKeywordTest();
        IsMemoryEditorOpen = true;
    }

    [RelayCommand]
    private void CancelDraftMemory()
    {
        _editingMemory = null;
        IsMemoryEditorOpen = false;
    }

    [RelayCommand]
    private void AutoGenerateKeywordsForDraft()
    {
        var source = $"{DraftMemoryTitle} {DraftMemoryContent} {DraftMemoryLocation}";
        DraftMemoryKeywords = KeywordRuleEngine.ExtractAutoKeywords(source, 6);
    }

    [RelayCommand]
    private async Task SaveDraftMemoryAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null) return;

        var content = DraftMemoryContent.Trim();
        if (string.IsNullOrWhiteSpace(content))
        {
            ActivityStatus = "Введите текст воспоминания";
            return;
        }

        var entry = _editingMemory ?? new MemoryEntry
        {
            ChatId = chat.Id,
            CharacterName = chat.CharacterName,
            CreatedAt = DateTime.UtcNow
        };

        entry.ChatId = chat.Id;
        entry.CharacterName = chat.CharacterName;
        entry.Title = string.IsNullOrWhiteSpace(DraftMemoryTitle)
            ? (content.Length > 48 ? content[..48].Trim() + "…" : content)
            : DraftMemoryTitle.Trim();
        entry.Content = content;
        entry.CompressedContent = ProgrammaticTextCompressor.Compress(content, _settings.CompressionLevel);
        entry.Keywords = string.IsNullOrWhiteSpace(DraftMemoryKeywords)
            ? KeywordRuleEngine.ExtractAutoKeywords($"{entry.Title} {content}", 5)
            : DraftMemoryKeywords.Trim();
        entry.Location = DraftMemoryLocation.Trim();
        entry.Participants = DraftMemoryParticipants.Trim();
        entry.Importance = Math.Clamp(DraftMemoryImportance, 0.05, 1.0);
        entry.Tier = (MemoryTier)Math.Clamp(DraftMemoryTierIndex, 0, 5);
        entry.Scope = (MemoryScope)Math.Clamp(DraftMemoryScopeIndex, 0, 2);
        entry.IsPinned = DraftMemoryIsPinned;
        entry.CooldownTurns = Math.Clamp(DraftMemoryCooldownTurns, 0, 50);
        entry.StickyTurns = Math.Clamp(DraftMemoryStickyTurns, 0, 20);
        entry.DecayStrength = 1.0;
        entry.LastAccessedAt = DateTime.UtcNow;

        var embProfile = HumanMemoryEngine.ResolveEmbeddingProfile(_settings, AvailableProfiles.ToList(), _getActiveProfile());
        await _engine.SaveMemoryWithEmbeddingAsync(entry, _settings, embProfile);

        if (_editingMemory is null)
            _allMemories.Insert(0, entry);

        _editingMemory = null;
        IsMemoryEditorOpen = false;
        ApplyMemoryFilter();
        NotifyCountsChanged();
        ActivityStatus = $"Воспоминание «{entry.Title}» сохранено и проиндексировано";
    }

    [RelayCommand]
    private async Task ToggleMemoryPinAsync(MemoryEntry? entry)
    {
        if (entry is null) return;
        entry.IsPinned = !entry.IsPinned;
        await _db.SaveMemoryEntryAsync(entry);
        ApplyMemoryFilter();
    }

    [RelayCommand]
    private async Task ToggleMemoryEnabledAsync(MemoryEntry? entry)
    {
        if (entry is null) return;
        entry.IsEnabled = !entry.IsEnabled;
        await _db.SaveMemoryEntryAsync(entry);
    }

    [RelayCommand]
    private async Task DeleteMemoryAsync(MemoryEntry? entry)
    {
        if (entry is null) return;
        await _db.DeleteMemoryEntryAsync(entry.Id);
        _allMemories.Remove(entry);
        ApplyMemoryFilter();
        NotifyCountsChanged();
        ActivityStatus = "Воспоминание удалено";
    }

    // --- CRUD Дорожной карты сюжета ---

    [RelayCommand]
    private void BeginNewRoadmapNode()
    {
        _editingRoadmapNode = null;
        RoadmapEditorHeading = "Новый этап дорожной карты";
        DraftNodeTitle = string.Empty;
        DraftNodeSummary = string.Empty;
        DraftNodeInWorldTime = string.Empty;
        DraftNodeLocationFrom = CurrentLocation;
        DraftNodeLocationTo = string.Empty;
        DraftNodeParticipants = PresentCharacters;
        DraftNodeConsequences = string.Empty;
        DraftNodeEventTypeIndex = (int)RoadmapEventType.Event;
        DraftNodeSignificance = 3;
        DraftNodeIsKeyMilestone = false;
        IsRoadmapEditorOpen = true;
    }

    [RelayCommand]
    private void EditRoadmapNode(PlotRoadmapNode? node)
    {
        if (node is null) return;
        _editingRoadmapNode = node;
        RoadmapEditorHeading = $"Редактирование этапа #{node.OrderIndex}";
        DraftNodeTitle = node.Title;
        DraftNodeSummary = node.Summary;
        DraftNodeInWorldTime = node.InWorldTime;
        DraftNodeLocationFrom = node.LocationFrom;
        DraftNodeLocationTo = node.LocationTo;
        DraftNodeParticipants = node.Participants;
        DraftNodeConsequences = node.Consequences;
        DraftNodeEventTypeIndex = (int)node.EventType;
        DraftNodeSignificance = node.Significance;
        DraftNodeIsKeyMilestone = node.IsKeyMilestone;
        IsRoadmapEditorOpen = true;
    }

    [RelayCommand]
    private void CancelDraftRoadmapNode()
    {
        _editingRoadmapNode = null;
        IsRoadmapEditorOpen = false;
    }

    [RelayCommand]
    private async Task SaveDraftRoadmapNodeAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null) return;

        var title = DraftNodeTitle.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            ActivityStatus = "Укажите название события или перемещения";
            return;
        }

        var node = _editingRoadmapNode ?? new PlotRoadmapNode
        {
            ChatId = chat.Id,
            OrderIndex = RoadmapNodes.Count == 0 ? 1 : RoadmapNodes.Max(n => n.OrderIndex) + 1,
            CreatedAt = DateTime.UtcNow
        };

        node.Title = title;
        node.Summary = DraftNodeSummary.Trim();
        node.InWorldTime = DraftNodeInWorldTime.Trim();
        node.LocationFrom = DraftNodeLocationFrom.Trim();
        node.LocationTo = DraftNodeLocationTo.Trim();
        node.Participants = DraftNodeParticipants.Trim();
        node.Consequences = DraftNodeConsequences.Trim();
        node.EventType = (RoadmapEventType)Math.Clamp(DraftNodeEventTypeIndex, 0, 5);
        node.Significance = Math.Clamp(DraftNodeSignificance, 1, 5);
        node.IsKeyMilestone = DraftNodeIsKeyMilestone;

        await _db.SaveRoadmapNodeAsync(node);
        if (_editingRoadmapNode is null)
            RoadmapNodes.Add(node);

        // Если задана новая локация назначения — синхронизируем текущую локацию сцены
        if (!string.IsNullOrWhiteSpace(node.LocationTo) && ReferenceEquals(RoadmapNodes.LastOrDefault(), node))
        {
            CurrentLocation = node.LocationTo;
            _chatState.ChatId = chat.Id;
            _chatState.CurrentLocation = node.LocationTo;
            await _db.SaveChatMemoryStateAsync(_chatState);
        }

        _editingRoadmapNode = null;
        IsRoadmapEditorOpen = false;
        ActivityStatus = $"Узел «{node.Title}» добавлен в дорожную карту";
    }

    [RelayCommand]
    private async Task ToggleRoadmapMilestoneAsync(PlotRoadmapNode? node)
    {
        if (node is null) return;
        node.IsKeyMilestone = !node.IsKeyMilestone;
        await _db.SaveRoadmapNodeAsync(node);
    }

    [RelayCommand]
    private async Task MoveRoadmapNodeUpAsync(PlotRoadmapNode? node)
    {
        if (node is null) return;
        var idx = RoadmapNodes.IndexOf(node);
        if (idx <= 0) return;

        var prev = RoadmapNodes[idx - 1];
        (node.OrderIndex, prev.OrderIndex) = (prev.OrderIndex, node.OrderIndex);
        RoadmapNodes.Move(idx, idx - 1);
        await _db.SaveRoadmapNodeAsync(node);
        await _db.SaveRoadmapNodeAsync(prev);
    }

    [RelayCommand]
    private async Task MoveRoadmapNodeDownAsync(PlotRoadmapNode? node)
    {
        if (node is null) return;
        var idx = RoadmapNodes.IndexOf(node);
        if (idx < 0 || idx >= RoadmapNodes.Count - 1) return;

        var next = RoadmapNodes[idx + 1];
        (node.OrderIndex, next.OrderIndex) = (next.OrderIndex, node.OrderIndex);
        RoadmapNodes.Move(idx, idx + 1);
        await _db.SaveRoadmapNodeAsync(node);
        await _db.SaveRoadmapNodeAsync(next);
    }

    [RelayCommand]
    private async Task DeleteRoadmapNodeAsync(PlotRoadmapNode? node)
    {
        if (node is null) return;
        await _db.DeleteRoadmapNodeAsync(node.Id);
        RoadmapNodes.Remove(node);
        ActivityStatus = "Узел дорожной карты удалён";
    }

    // --- CRUD Data-Bank ---

    [RelayCommand]
    private async Task GenerateWorldKnowledgeDraftsAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null || IsProcessing)
        {
            if (chat is null)
                ActivityStatus = "Откройте чат, чтобы собрать базу знаний мира";
            return;
        }
        if (_wrecService is null)
        {
            ActivityStatus = "Сервис генерации базы мира недоступен";
            return;
        }

        IsProcessing = true;
        DataBankGenerationDrafts.Clear();
        DataBankGenerationStatus = "Собираю карточку, память, хронологию, состояние сцены, лорбуки и существующую базу…";
        ActivityStatus = DataBankGenerationStatus;
        WorldKnowledgeScopeIndex = (int)(string.IsNullOrWhiteSpace(chat.CharacterName) ? MemoryScope.Chat : MemoryScope.Character);
        try
        {
            var drafts = await _wrecService.GenerateWorldKnowledgeDraftsAsync(
                chat,
                _getCurrentMessages(),
                AvailableProfiles.ToList(),
                _getActiveProfile());
            if (_getCurrentChat()?.Id != chat.Id)
            {
                DataBankGenerationStatus = "Генерация завершена для прежнего чата. Откройте его снова, чтобы проверить черновики.";
                ActivityStatus = DataBankGenerationStatus;
                return;
            }

            foreach (var draft in drafts)
            {
                draft.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(DataBankGenerationDraft.IsIncluded))
                        OnPropertyChanged(nameof(SelectedDataBankDraftCount));
                };
                DataBankGenerationDrafts.Add(draft);
            }

            DataBankGenerationStatus = drafts.Count == 0
                ? "Новых подтверждённых сведений не найдено. Существующие документы не менялись."
                : $"Подготовлено черновиков: {drafts.Count}. Проверьте и отредактируйте их перед индексацией.";
            ActivityStatus = DataBankGenerationStatus;
            _setStatus(ActivityStatus);
        }
        catch (Exception ex)
        {
            DataBankGenerationStatus = $"Ошибка генерации базы мира: {ex.Message}";
            ActivityStatus = DataBankGenerationStatus;
            _setStatus(ActivityStatus);
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private async Task SaveSelectedWorldKnowledgeDraftsAsync()
    {
        var chat = _getCurrentChat();
        var selectedDrafts = DataBankGenerationDrafts.Where(d => d.IsIncluded).ToList();
        if (chat is null || selectedDrafts.Count == 0 || IsProcessing)
            return;

        var scope = (MemoryScope)Math.Clamp(WorldKnowledgeScopeIndex, 0, 2);
        var existingTitles = DataBankDocuments.Select(d => NormalizeDocumentTitleForComparison(d.Title))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var skippedTitles = new List<string>();
        var savedCount = 0;
        IsProcessing = true;
        try
        {
            foreach (var draft in selectedDrafts)
            {
                if (_getCurrentChat()?.Id != chat.Id)
                {
                    DataBankGenerationStatus = $"Сохранено документов: {savedCount}. Остальные черновики оставлены без изменений, так как активный чат сменился.";
                    ActivityStatus = DataBankGenerationStatus;
                    return;
                }

                var title = draft.Title.Trim();
                var content = draft.Content.Trim();
                var comparisonTitle = NormalizeDocumentTitleForComparison(title);
                if (title.Length == 0 || content.Length < 40)
                {
                    skippedTitles.Add(string.IsNullOrWhiteSpace(title) ? "без названия" : title);
                    continue;
                }
                if (comparisonTitle.Length == 0 || !existingTitles.Add(comparisonTitle))
                {
                    skippedTitles.Add(title);
                    continue;
                }

                var doc = new DataBankDocument
                {
                    Scope = scope,
                    ChatId = scope == MemoryScope.Chat ? chat.Id : null,
                    CharacterName = scope == MemoryScope.Character ? chat.CharacterName : string.Empty,
                    Title = title,
                    Content = content,
                    Keywords = draft.Keywords.Trim(),
                    IsEnabled = true
                };
                await _engine.SaveDataBankDocumentAsync(doc, AvailableProfiles.ToList(), _getActiveProfile());
                DataBankDocuments.Insert(0, doc);
                DataBankGenerationDrafts.Remove(draft);
                savedCount++;
            }

            DataBankGenerationStatus = skippedTitles.Count == 0
                ? $"Сохранено и проиндексировано документов: {savedCount}."
                : $"Сохранено и проиндексировано: {savedCount}. Пропущено (пустое/невалидное содержимое или дубликат названия): {string.Join(", ", skippedTitles)}. Черновики оставлены для исправления.";
            ActivityStatus = DataBankGenerationStatus;
            _setStatus(ActivityStatus);
        }
        catch (Exception ex)
        {
            DataBankGenerationStatus = $"Индексирование остановлено после сохранения {savedCount} документов: {ex.Message}. Несохранённые черновики сохранены для повтора.";
            ActivityStatus = DataBankGenerationStatus;
            _setStatus(ActivityStatus);
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private void ClearWorldKnowledgeDrafts()
    {
        DataBankGenerationDrafts.Clear();
        DataBankGenerationStatus = "Черновики очищены. Документы Data-Bank не затронуты.";
    }

    private static string NormalizeDocumentTitleForComparison(string? title) =>
        new((title ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    [RelayCommand]
    private void BeginNewDataBankDoc()
    {
        _editingDocument = null;
        DataBankEditorHeading = "Новый документ Data-Bank";
        DraftDocTitle = string.Empty;
        DraftDocContent = string.Empty;
        DraftDocKeywords = string.Empty;
        DraftDocScopeIndex = (int)MemoryScope.Chat;
        IsDataBankEditorOpen = true;
    }

    [RelayCommand]
    private void EditDataBankDoc(DataBankDocument? doc)
    {
        if (doc is null) return;
        _editingDocument = doc;
        DataBankEditorHeading = $"Редактирование: {doc.Title}";
        DraftDocTitle = doc.Title;
        DraftDocContent = doc.Content;
        DraftDocKeywords = doc.Keywords;
        DraftDocScopeIndex = (int)doc.Scope;
        IsDataBankEditorOpen = true;
    }

    [RelayCommand]
    private void CancelDraftDataBankDoc()
    {
        _editingDocument = null;
        IsDataBankEditorOpen = false;
    }

    [RelayCommand]
    private async Task SaveDraftDataBankDocAsync()
    {
        var chat = _getCurrentChat();
        if (chat is null || IsProcessing) return;

        var content = DraftDocContent.Trim();
        if (string.IsNullOrWhiteSpace(content))
        {
            ActivityStatus = "Введите текст документа Data-Bank";
            return;
        }

        IsProcessing = true;
        ActivityStatus = "Чанкинг и векторизация документа Data-Bank…";
        try
        {
            var doc = _editingDocument ?? new DataBankDocument();
            doc.Scope = (MemoryScope)Math.Clamp(DraftDocScopeIndex, 0, 2);
            doc.ChatId = doc.Scope == MemoryScope.Chat ? chat.Id : null;
            doc.CharacterName = doc.Scope == MemoryScope.Character ? chat.CharacterName : string.Empty;
            doc.Title = string.IsNullOrWhiteSpace(DraftDocTitle) ? "Заметка Data-Bank" : DraftDocTitle.Trim();
            doc.Content = content;
            doc.Keywords = DraftDocKeywords.Trim();

            await _engine.SaveDataBankDocumentAsync(doc, AvailableProfiles.ToList(), _getActiveProfile());
            if (_editingDocument is null)
                DataBankDocuments.Insert(0, doc);

            _editingDocument = null;
            IsDataBankEditorOpen = false;
            OnPropertyChanged(nameof(DataBankChunksCount));
            ActivityStatus = $"Документ «{doc.Title}» проиндексирован ({doc.ChunkCount} чанков)";
        }
        catch (Exception ex)
        {
            ActivityStatus = $"Ошибка индексации Data-Bank: {ex.Message}";
        }
        finally
        {
            IsProcessing = false;
        }
    }

    public async Task ImportDataBankFileAsync(string filePath)
    {
        var chat = _getCurrentChat();
        if (chat is null || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return;

        IsProcessing = true;
        ActivityStatus = $"Импорт и векторизация {Path.GetFileName(filePath)}…";
        try
        {
            var text = await File.ReadAllTextAsync(filePath);
            if (string.IsNullOrWhiteSpace(text))
            {
                ActivityStatus = "Файл пустой";
                return;
            }

            var doc = new DataBankDocument
            {
                Scope = (MemoryScope)Math.Clamp(DraftDocScopeIndex, 0, 2),
                ChatId = DraftDocScopeIndex == (int)MemoryScope.Chat ? chat.Id : null,
                CharacterName = DraftDocScopeIndex == (int)MemoryScope.Character ? chat.CharacterName : string.Empty,
                Title = Path.GetFileNameWithoutExtension(filePath),
                SourceFileName = Path.GetFileName(filePath),
                Content = text.Trim(),
                Keywords = KeywordRuleEngine.ExtractAutoKeywords(text, 8),
                IsEnabled = true
            };

            await _engine.SaveDataBankDocumentAsync(doc, AvailableProfiles.ToList(), _getActiveProfile());
            DataBankDocuments.Insert(0, doc);
            OnPropertyChanged(nameof(DataBankChunksCount));
            ActivityStatus = $"Импортировано «{doc.Title}» ({doc.ChunkCount} чанков)";
            _setStatus(ActivityStatus);
        }
        catch (Exception ex)
        {
            ActivityStatus = $"Не удалось импортировать файл: {ex.Message}";
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private async Task ToggleDataBankDocEnabledAsync(DataBankDocument? doc)
    {
        if (doc is null) return;
        doc.IsEnabled = !doc.IsEnabled;
        await _db.SetDataBankDocumentEnabledAsync(doc.Id, doc.IsEnabled);
    }

    [RelayCommand]
    private async Task DeleteDataBankDocAsync(DataBankDocument? doc)
    {
        if (doc is null) return;
        await _db.DeleteDataBankDocumentAsync(doc.Id);
        DataBankDocuments.Remove(doc);
        ActivityStatus = $"Документ «{doc.Title}» удалён из Data-Bank";
    }

    // --- Настройки ---

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        _settings = BuildSettingsFromProperties();
        await _db.SaveMemorySettingsAsync(_settings);
        ActivityStatus = "Настройки Блока Памяти сохранены";
        _setStatus("Настройки Блока Памяти сохранены");
    }

    [RelayCommand]
    private async Task ResetDefaultSettingsAsync()
    {
        _settings = MemorySettings.CreateDefault();
        ApplySettingsToProperties(_settings);
        await _db.SaveMemorySettingsAsync(_settings);
        ActivityStatus = "Восстановлены оптимальные настройки памяти из коробки";
        _setStatus(ActivityStatus);
    }

    private async Task PersistSettingsSilentlyAsync()
    {
        try
        {
            _settings = BuildSettingsFromProperties();
            await _db.SaveMemorySettingsAsync(_settings);
        }
        catch
        {
        }
    }

    private async Task RefreshLivePreviewInternalAsync(Chat chat)
    {
        var result = await _engine.PrepareContextAsync(
            chat,
            _getCurrentMessages(),
            AvailableProfiles.ToList(),
            _getActiveProfile(),
            recordUsage: false);
        ApplyLiveContextResult(result);
    }

    private void ApplyMemoryFilter()
    {
        FilteredMemories.Clear();
        var query = MemorySearchQuery.Trim();

        IEnumerable<MemoryEntry> items = _allMemories;
        items = MemoryTierFilter switch
        {
            "Краткосрочная" => items.Where(m => m.Tier == MemoryTier.ShortTerm),
            "Долгосрочная" => items.Where(m => m.Tier == MemoryTier.LongTerm),
            "Эпизод" => items.Where(m => m.Tier == MemoryTier.Episodic),
            "Факт мира" => items.Where(m => m.Tier == MemoryTier.SemanticFact),
            "Отношения" => items.Where(m => m.Tier == MemoryTier.Relationship),
            "Ядро" => items.Where(m => m.Tier == MemoryTier.Core),
            "Закреплённые" => items.Where(m => m.IsPinned),
            _ => items
        };

        if (!string.IsNullOrEmpty(query))
        {
            items = items.Where(m =>
                m.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                m.Content.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                m.Keywords.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                m.Location.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var item in items.OrderByDescending(m => m.IsPinned).ThenByDescending(m => m.Importance).ThenByDescending(m => m.LastAccessedAt))
            FilteredMemories.Add(item);
    }

    private void EvaluateKeywordTest()
    {
        if (string.IsNullOrWhiteSpace(DraftMemoryKeywords))
        {
            KeywordTestResultLabel = "Задайте правило кейвордов выше (поддерживаются , | & ! * \"слово\" /regex/ @% ^вес ~глубина)";
            return;
        }

        if (string.IsNullOrWhiteSpace(KeywordTestInput))
        {
            KeywordTestResultLabel = "Введите пробную фразу, чтобы проверить правило в реальном времени";
            return;
        }

        var match = KeywordRuleEngine.Evaluate(
            DraftMemoryKeywords,
            new[] { KeywordTestInput },
            defaultScanDepth: 4,
            currentTurn: 10);

        KeywordTestResultLabel = match.Matched
            ? $"✓ Сработало! Условие: «{match.MatchedClause}» (вес x{match.Weight:0.##})"
            : "✗ Не сработало на тестовой фразе";
    }

    private void ApplyChatStateToProperties(ChatMemoryState state)
    {
        CurrentLocation = state.CurrentLocation;
        PresentCharacters = state.PresentCharacters;
        ActiveMood = state.ActiveMood;
        OpenThreads = state.OpenThreads;
        ActiveSceneSummary = state.ActiveSceneSummary;
        LastSummarizedSeq = state.LastSummarizedSeq;
        TotalTokensSaved = state.TotalTokensSaved;
    }

    private void ApplySettingsToProperties(MemorySettings s)
    {
        _suppressAutoSave = true;
        try
        {
            IsMemoryEnabled = s.IsEnabled;
            WorkingMemoryMessages = Math.Clamp(s.WorkingMemoryMessages, 4, 120);
            EnableHistoryWindowCompression = s.EnableHistoryWindowCompression;
            CompressionLevelIndex = (int)s.CompressionLevel;
            MemoryTokenBudget = Math.Clamp(s.MemoryTokenBudget, 300, 12000);
            InjectionDepth = Math.Clamp(s.InjectionDepth, 0, 24);
            AutoSummarizeEnabled = s.AutoSummarizeEnabled;
            AutoSummarizeEveryMessages = Math.Clamp(s.AutoSummarizeEveryMessages, 2, 60);
            SummarizerModeIndex = (int)s.SummarizerMode;
            SelectedSummarizerProfile = AvailableProfiles.FirstOrDefault(p => p.Id == s.SummarizerProfileId);
            SummarizerModelOverride = s.SummarizerModelOverride;
            EmbeddingModeIndex = (int)s.EmbeddingMode;
            SelectedEmbeddingProfile = AvailableProfiles.FirstOrDefault(p => p.Id == s.EmbeddingProfileId);
            EmbeddingModelOverride = string.IsNullOrWhiteSpace(s.EmbeddingModelOverride)
                ? "text-embedding-3-small"
                : s.EmbeddingModelOverride;
            TopKMemories = Math.Clamp(s.TopKMemories, 1, 20);
            TopKDataBankChunks = Math.Clamp(s.TopKDataBankChunks, 0, 12);
            MinRelevanceScore = Math.Clamp(s.MinRelevanceScore, 0.05, 0.90);
            KeywordScanDepth = Math.Clamp(s.KeywordScanDepth, 1, 32);
            EnableRecursiveKeywords = s.EnableRecursiveKeywords;
            EnableForgettingCurve = s.EnableForgettingCurve;
            ForgettingHalfLifeDays = Math.Clamp(s.ForgettingHalfLifeDays, 1, 365);
            IncludeRoadmapInContext = s.IncludeRoadmapInContext;
            MaxRoadmapNodesInContext = Math.Clamp(s.MaxRoadmapNodesInContext, 3, 40);
            DataBankChunkSize = Math.Clamp(s.DataBankChunkSize, 200, 2400);
            DataBankChunkOverlap = Math.Clamp(s.DataBankChunkOverlap, 0, 600);

            InjectionRole = s.GetEffectiveInjectionRole();
            InjectionPositionIndex = Math.Clamp(s.InjectionPosition, 0, 3);
            SummarizerTemperature = Math.Clamp(s.SummarizerTemperature, 0.0, 1.5);
            SummarizerMaxTokens = Math.Clamp(s.SummarizerMaxTokens, 200, 8192);
            SummarizerSystemPrompt = s.GetEffectiveSummarizerSystemPrompt();
            SummarizerUserPromptTemplate = s.GetEffectiveSummarizerUserPromptTemplate();
            MemoryInjectionWrapperTemplate = s.GetEffectiveMemoryInjectionWrapperTemplate();
            SceneSectionHeader = s.GetEffectiveSceneSectionHeader();
            RoadmapSectionHeader = s.GetEffectiveRoadmapSectionHeader();
            LongTermSectionHeader = s.GetEffectiveLongTermSectionHeader();
            DataBankSectionHeader = s.GetEffectiveDataBankSectionHeader();

            EnableMultiQueryRag = s.EnableMultiQueryRag;
            MultiQueryCount = Math.Clamp(s.MultiQueryCount, 2, 6);
            UseTurnBasedAging = s.UseTurnBasedAging;
            AgingGraceMessages = Math.Clamp(s.AgingGraceMessages, 5, 1000);
            AgingRatePerInterval = Math.Clamp(s.AgingRatePerInterval, 0.01, 0.40);
            AgingFloor = Math.Clamp(s.AgingFloor, 0.10, 0.95);
            EnableAutoCorePromotion = s.EnableAutoCorePromotion;
            CorePromotionMinMessages = Math.Clamp(s.CorePromotionMinMessages, 5, 500);
            CorePromotionImportanceThreshold = Math.Clamp(s.CorePromotionImportanceThreshold, 0.50, 1.0);
            EnableAutoConsolidation = s.EnableAutoConsolidation;
            ConsolidationMinRecords = Math.Clamp(s.ConsolidationMinRecords, 3, 25);
            SummarizationDelayMessages = Math.Clamp(s.SummarizationDelayMessages, 0, 10);
            RagProtectRecentMessages = Math.Clamp(s.RagProtectRecentMessages, 0, 30);
            RagQueryRecentMessages = Math.Clamp(s.RagQueryRecentMessages, 1, 16);
            SeparateDataBankInjection = s.SeparateDataBankInjection;
            DataBankInjectionRole = s.GetEffectiveDataBankInjectionRole();
            DataBankInjectionPositionIndex = Math.Clamp(s.DataBankInjectionPosition, 0, 3);
            DataBankInjectionDepth = Math.Clamp(s.DataBankInjectionDepth, 0, 24);
            DataBankInjectionWrapperTemplate = s.GetEffectiveDataBankInjectionWrapperTemplate();
            EnablePopupMemories = s.EnablePopupMemories;
            PopupMemoryChancePercent = Math.Clamp(s.PopupMemoryChancePercent, 0, 50);
            PopupMemoryFadePercent = Math.Clamp(s.PopupMemoryFadePercent, 0, 25);
            StripMainNamesFromKeywords = s.StripMainNamesFromKeywords;
            EnableContinuityGuard = s.EnableContinuityGuard;
            RagQueryRewritePrompt = s.GetEffectiveRagQueryRewritePrompt();
            WrecSuggestionsSystemPrompt = s.GetEffectiveWrecSuggestionsSystemPrompt();
            RoadwaySystemPrompt = s.GetEffectiveRoadwaySystemPrompt();
            RoadwayImpersonatePrompt = s.GetEffectiveRoadwayImpersonatePrompt();
        }
        finally
        {
            _suppressAutoSave = false;
        }
    }

    private MemorySettings BuildSettingsFromProperties() => new()
    {
        Id = 1,
        IsEnabled = IsMemoryEnabled,
        WorkingMemoryMessages = Math.Clamp(WorkingMemoryMessages, 4, 120),
        EnableHistoryWindowCompression = EnableHistoryWindowCompression,
        CompressionLevel = (CompressionLevel)Math.Clamp(CompressionLevelIndex, 0, 3),
        MemoryTokenBudget = Math.Clamp(MemoryTokenBudget, 300, 12000),
        InjectionDepth = Math.Clamp(InjectionDepth, 0, 24),
        AutoSummarizeEnabled = AutoSummarizeEnabled,
        AutoSummarizeEveryMessages = Math.Clamp(AutoSummarizeEveryMessages, 2, 60),
        SummarizerMode = (SummarizerProviderMode)Math.Clamp(SummarizerModeIndex, 0, 2),
        SummarizerProfileId = SelectedSummarizerProfile?.Id ?? 0,
        SummarizerModelOverride = SummarizerModelOverride.Trim(),
        EmbeddingMode = (EmbeddingProviderMode)Math.Clamp(EmbeddingModeIndex, 0, 1),
        EmbeddingProfileId = SelectedEmbeddingProfile?.Id ?? 0,
        EmbeddingModelOverride = EmbeddingModelOverride.Trim(),
        TopKMemories = Math.Clamp(TopKMemories, 1, 20),
        TopKDataBankChunks = Math.Clamp(TopKDataBankChunks, 0, 12),
        MinRelevanceScore = Math.Clamp(MinRelevanceScore, 0.05, 0.90),
        KeywordScanDepth = Math.Clamp(KeywordScanDepth, 1, 32),
        EnableRecursiveKeywords = EnableRecursiveKeywords,
        EnableForgettingCurve = EnableForgettingCurve,
        ForgettingHalfLifeDays = Math.Clamp(ForgettingHalfLifeDays, 1, 365),
        IncludeRoadmapInContext = IncludeRoadmapInContext,
        MaxRoadmapNodesInContext = Math.Clamp(MaxRoadmapNodesInContext, 3, 40),
        DataBankChunkSize = Math.Clamp(DataBankChunkSize, 200, 2400),
        DataBankChunkOverlap = Math.Clamp(DataBankChunkOverlap, 0, 600),
        InjectionRole = string.IsNullOrWhiteSpace(InjectionRole) ? "system" : InjectionRole.Trim().ToLowerInvariant(),
        InjectionPosition = Math.Clamp(InjectionPositionIndex, 0, 3),
        SummarizerTemperature = Math.Clamp(SummarizerTemperature, 0.0, 1.5),
        SummarizerMaxTokens = Math.Clamp(SummarizerMaxTokens, 200, 8192),
        SummarizerSystemPrompt = SummarizerSystemPrompt.Trim(),
        SummarizerUserPromptTemplate = SummarizerUserPromptTemplate.Trim(),
        MemoryInjectionWrapperTemplate = MemoryInjectionWrapperTemplate.Trim(),
        SceneSectionHeader = SceneSectionHeader.Trim(),
        RoadmapSectionHeader = RoadmapSectionHeader.Trim(),
        LongTermSectionHeader = LongTermSectionHeader.Trim(),
        DataBankSectionHeader = DataBankSectionHeader.Trim(),
        EnableMultiQueryRag = EnableMultiQueryRag,
        MultiQueryCount = Math.Clamp(MultiQueryCount, 2, 6),
        UseTurnBasedAging = UseTurnBasedAging,
        AgingGraceMessages = Math.Clamp(AgingGraceMessages, 5, 1000),
        AgingRatePerInterval = Math.Clamp(AgingRatePerInterval, 0.01, 0.40),
        AgingFloor = Math.Clamp(AgingFloor, 0.10, 0.95),
        EnableAutoCorePromotion = EnableAutoCorePromotion,
        CorePromotionMinMessages = Math.Clamp(CorePromotionMinMessages, 5, 500),
        CorePromotionImportanceThreshold = Math.Clamp(CorePromotionImportanceThreshold, 0.50, 1.0),
        EnableAutoConsolidation = EnableAutoConsolidation,
        ConsolidationMinRecords = Math.Clamp(ConsolidationMinRecords, 3, 25),
        SummarizationDelayMessages = Math.Clamp(SummarizationDelayMessages, 0, 10),
        RagProtectRecentMessages = Math.Clamp(RagProtectRecentMessages, 0, 30),
        RagQueryRecentMessages = Math.Clamp(RagQueryRecentMessages, 1, 16),
        SeparateDataBankInjection = SeparateDataBankInjection,
        DataBankInjectionRole = string.IsNullOrWhiteSpace(DataBankInjectionRole) ? "system" : DataBankInjectionRole.Trim().ToLowerInvariant(),
        DataBankInjectionPosition = Math.Clamp(DataBankInjectionPositionIndex, 0, 3),
        DataBankInjectionDepth = Math.Clamp(DataBankInjectionDepth, 0, 24),
        DataBankInjectionWrapperTemplate = DataBankInjectionWrapperTemplate.Trim(),
        EnablePopupMemories = EnablePopupMemories,
        PopupMemoryChancePercent = Math.Clamp(PopupMemoryChancePercent, 0, 50),
        PopupMemoryFadePercent = Math.Clamp(PopupMemoryFadePercent, 0, 25),
        StripMainNamesFromKeywords = StripMainNamesFromKeywords,
        EnableContinuityGuard = EnableContinuityGuard,
        RagQueryRewritePrompt = RagQueryRewritePrompt.Trim(),
        WrecSuggestionsSystemPrompt = WrecSuggestionsSystemPrompt.Trim(),
        RoadwaySystemPrompt = RoadwaySystemPrompt.Trim(),
        RoadwayImpersonatePrompt = RoadwayImpersonatePrompt.Trim()
    };

    private void NotifyCountsChanged()
    {
        OnPropertyChanged(nameof(TotalMemoriesCount));
        OnPropertyChanged(nameof(ShortTermCount));
        OnPropertyChanged(nameof(LongTermCount));
        OnPropertyChanged(nameof(RoadmapNodesCount));
        OnPropertyChanged(nameof(DataBankDocsCount));
        OnPropertyChanged(nameof(DataBankChunksCount));
        OnPropertyChanged(nameof(HeaderSummaryLabel));
    }
}
