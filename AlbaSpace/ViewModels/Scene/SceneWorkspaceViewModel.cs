using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using AlbaSpace.Models;
using AlbaSpace.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

/// <summary>
/// ViewModel полнофункциональной панели «Сводка текущей сцены» (модули Horae + RPG-леджер + Continuity Guard).
/// Выключенный модуль не инжектится в промпт и тратит 0 токенов.
/// Все изменения локации, атмосферы и сводки зеркалируются в Блок Памяти.
/// </summary>
public partial class SceneWorkspaceViewModel : ObservableObject
{
    private readonly DatabaseService _db;
    private readonly SceneStateEngine _sceneEngine;
    private readonly Func<IReadOnlyList<Message>> _getMessages;
    private readonly Func<IReadOnlyList<ConnectionProfile>> _getProfiles;
    private readonly Func<ConnectionProfile?> _getActiveProfile;
    private readonly Func<string> _getUserName;
    private readonly Action<string> _notifyStatus;
    private readonly Action _openPromptInspector;
    private readonly Action _openMemoryBlock;
    private readonly Func<Task>? _onSceneMirroredToMemory;

    private Chat? _currentChat;
    private ChatSceneState _state = new();
    private bool _suppressAutoRebuild;

    public SceneWorkspaceViewModel(
        DatabaseService db,
        SceneStateEngine sceneEngine,
        Func<IReadOnlyList<Message>> getMessages,
        Func<IReadOnlyList<ConnectionProfile>> getProfiles,
        Func<ConnectionProfile?> getActiveProfile,
        Func<string> getUserName,
        Action<string> notifyStatus,
        Action openPromptInspector,
        Action openMemoryBlock,
        Func<Task>? onSceneMirroredToMemory = null)
    {
        _db = db;
        _sceneEngine = sceneEngine;
        _getMessages = getMessages;
        _getProfiles = getProfiles;
        _getActiveProfile = getActiveProfile;
        _getUserName = getUserName;
        _notifyStatus = notifyStatus;
        _openPromptInspector = openPromptInspector;
        _openMemoryBlock = openMemoryBlock;
        _onSceneMirroredToMemory = onSceneMirroredToMemory;
    }

    // --- Вкладки ---
    [ObservableProperty] private int _selectedTab;
    public bool IsTabSummary => SelectedTab == 0;
    public bool IsTabCharacters => SelectedTab == 1;
    public bool IsTabInventory => SelectedTab == 2;
    public bool IsTabRpg => SelectedTab == 3;
    public bool IsTabAgenda => SelectedTab == 4;
    public bool IsTabPrompts => SelectedTab == 5;

    partial void OnSelectedTabChanged(int value)
    {
        OnPropertyChanged(nameof(IsTabSummary));
        OnPropertyChanged(nameof(IsTabCharacters));
        OnPropertyChanged(nameof(IsTabInventory));
        OnPropertyChanged(nameof(IsTabRpg));
        OnPropertyChanged(nameof(IsTabAgenda));
        OnPropertyChanged(nameof(IsTabPrompts));
    }

    // --- Состояние загрузки и сводка шапки ---
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusBanner = "Выключенные модули тратят 0 токенов в контексте модели.";
    [ObservableProperty] private string _headerSummaryLabel = "Сцена не загружена";
    [ObservableProperty] private string _compiledPreviewText = "(Включите хотя бы один модуль и заполните данные, чтобы увидеть точный блок инъекции)";
    [ObservableProperty] private int _estimatedSceneTokens;

    // --- Модульные переключатели (0 токенов при OFF) ---
    [ObservableProperty] private bool _isSceneInjectionEnabled = true;
    [ObservableProperty] private bool _enableTimelineTracking = true;
    [ObservableProperty] private bool _enableCostumeAndStateLock = true;
    [ObservableProperty] private bool _enableNpcAndReputation = true;
    [ObservableProperty] private bool _enableInventoryTracking = true;
    [ObservableProperty] private bool _enableCurrencyTracking;
    [ObservableProperty] private bool _enableRpgMechanics;
    [ObservableProperty] private bool _enableSkillsTracking;
    [ObservableProperty] private bool _enableAgendaAndQuests = true;
    [ObservableProperty] private bool _autoSyncSceneWithChat = true;

    // --- Таймлайн, локация, атмосфера, сводка ---
    [ObservableProperty] private int _currentDayNumber = 1;
    [ObservableProperty] private string _currentInWorldDate = string.Empty;
    [ObservableProperty] private string _currentInWorldTime = string.Empty;
    [ObservableProperty] private string _currentLocation = string.Empty;
    [ObservableProperty] private string _currentAtmosphere = string.Empty;
    [ObservableProperty] private string _sceneSummary = string.Empty;

    // --- RPG-характеристики ---
    [ObservableProperty] private int _rpgLevel = 1;
    [ObservableProperty] private int _rpgExperience;
    [ObservableProperty] private int _rpgExperienceToNext = 100;
    [ObservableProperty] private int _rpgHp = 100;
    [ObservableProperty] private int _rpgMaxHp = 100;
    [ObservableProperty] private int _rpgMp = 50;
    [ObservableProperty] private int _rpgMaxMp = 50;
    [ObservableProperty] private int _rpgStamina = 100;
    [ObservableProperty] private int _rpgMaxStamina = 100;
    [ObservableProperty] private int _rpgStrength = 10;
    [ObservableProperty] private int _rpgAgility = 10;
    [ObservableProperty] private int _rpgIntelligence = 10;
    [ObservableProperty] private int _rpgCharisma = 10;
    [ObservableProperty] private int _rpgLuck = 10;
    [ObservableProperty] private string _rpgStatusEffects = string.Empty;
    [ObservableProperty] private string _rpgCustomAttributes = string.Empty;

    // --- Инъекция и редактируемые промпты сцены ---
    [ObservableProperty] private int _sceneInjectionRoleIndex;
    [ObservableProperty] private int _sceneInjectionPositionIndex = 1;
    [ObservableProperty] private int _sceneInjectionDepth = 2;
    [ObservableProperty] private string _sceneInjectionWrapperTemplate = SceneModuleSettings.DefaultSceneInjectionWrapperTemplate;
    [ObservableProperty] private string _sceneSyncSystemPrompt = SceneModuleSettings.DefaultSceneSyncSystemPrompt;

    public IReadOnlyList<string> InjectionRoleOptions { get; } = new[] { "system", "user", "assistant" };
    public IReadOnlyList<string> InjectionPositionOptions { get; } = new[]
    {
        "В системный промпт (в конец)",
        "На глубину в истории (рекомендуется)",
        "Перед историей диалога",
        "В самый конец истории"
    };
    public IReadOnlyList<string> ItemImportanceOptions { get; } = new[]
    {
        "Обычный (item)",
        "Важный (item!)",
        "Ключевой (item!!)"
    };

    // --- Коллекции ---
    public ObservableCollection<SceneCharacterState> Characters { get; } = new();
    public ObservableCollection<SceneNpcRecord> Npcs { get; } = new();
    public ObservableCollection<SceneFactionReputation> Reputations { get; } = new();
    public ObservableCollection<SceneInventoryItem> Inventory { get; } = new();
    public ObservableCollection<SceneCurrencyWallet> Currencies { get; } = new();
    public ObservableCollection<SceneSkillEntry> Skills { get; } = new();
    public ObservableCollection<SceneAgendaItem> Agenda { get; } = new();
    public ObservableCollection<string> ContinuityWarnings { get; } = new();
    public bool HasContinuityWarnings => ContinuityWarnings.Count > 0;

    // --- Поля быстрого добавления ---
    [ObservableProperty] private string _newCharName = string.Empty;
    [ObservableProperty] private string _newCharCostume = string.Empty;

    [ObservableProperty] private string _newNpcName = string.Empty;
    [ObservableProperty] private string _newNpcFaction = string.Empty;
    [ObservableProperty] private string _newNpcAppearance = string.Empty;

    [ObservableProperty] private string _newRepFaction = string.Empty;
    [ObservableProperty] private int _newRepValue;
    [ObservableProperty] private string _newRepRank = "Нейтрально";

    [ObservableProperty] private string _newItemName = string.Empty;
    [ObservableProperty] private int _newItemQuantity = 1;
    [ObservableProperty] private int _newItemImportance;
    [ObservableProperty] private string _newItemOwner = string.Empty;
    [ObservableProperty] private string _newItemDescription = string.Empty;

    [ObservableProperty] private string _newCurrencyName = "Золото";
    [ObservableProperty] private decimal _newCurrencyAmount = 100;
    [ObservableProperty] private string _newCurrencySymbol = "зол.";

    [ObservableProperty] private string _newSkillName = string.Empty;
    [ObservableProperty] private string _newSkillLevel = "Ур. 1";
    [ObservableProperty] private string _newSkillCategory = "Общее";
    [ObservableProperty] private string _newSkillDescription = string.Empty;

    [ObservableProperty] private string _newAgendaTitle = string.Empty;
    [ObservableProperty] private string _newAgendaCategory = "Квест";
    [ObservableProperty] private string _newAgendaDueHint = string.Empty;

    // Автообновление живого предпросмотра при переключении любого модуля
    partial void OnIsSceneInjectionEnabledChanged(bool value) => OnModuleChanged();
    partial void OnEnableTimelineTrackingChanged(bool value) => OnModuleChanged();
    partial void OnEnableCostumeAndStateLockChanged(bool value) => OnModuleChanged();
    partial void OnEnableNpcAndReputationChanged(bool value) => OnModuleChanged();
    partial void OnEnableInventoryTrackingChanged(bool value) => OnModuleChanged();
    partial void OnEnableCurrencyTrackingChanged(bool value) => OnModuleChanged();
    partial void OnEnableRpgMechanicsChanged(bool value) => OnModuleChanged();
    partial void OnEnableSkillsTrackingChanged(bool value) => OnModuleChanged();
    partial void OnEnableAgendaAndQuestsChanged(bool value) => OnModuleChanged();
    partial void OnAutoSyncSceneWithChatChanged(bool value) => OnModuleChanged();

    private void OnModuleChanged()
    {
        if (_suppressAutoRebuild) return;
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    public async Task LoadForChatAsync(Chat? chat)
    {
        _currentChat = chat;
        if (chat is null)
        {
            _state = new ChatSceneState();
            ApplyStateToUi(_state);
            return;
        }

        _state = await _db.GetChatSceneStateAsync(chat.Id);

        // Если в Сводке сцены ещё пусто, подтягиваем актуальную сцену из ChatMemoryState
        var memState = await _db.GetChatMemoryStateAsync(chat.Id);
        if (string.IsNullOrWhiteSpace(_state.CurrentLocation) && !string.IsNullOrWhiteSpace(memState.CurrentLocation))
            _state.CurrentLocation = memState.CurrentLocation;
        if (string.IsNullOrWhiteSpace(_state.CurrentAtmosphere) && !string.IsNullOrWhiteSpace(memState.ActiveMood))
            _state.CurrentAtmosphere = memState.ActiveMood;
        if (string.IsNullOrWhiteSpace(_state.SceneSummary) && !string.IsNullOrWhiteSpace(memState.ActiveSceneSummary))
            _state.SceneSummary = memState.ActiveSceneSummary;

        // Если список персонажей ещё пуст — сразу подставляем главных героев для Costume Lock
        if (_state.Characters.Count == 0)
        {
            var charName = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();
            var userName = string.IsNullOrWhiteSpace(_getUserName()) ? "Игрок" : _getUserName().Trim();
            _state.Characters.Add(new SceneCharacterState { Name = charName, IsPresent = true });
            _state.Characters.Add(new SceneCharacterState { Name = userName, IsPresent = true });
        }

        ApplyStateToUi(_state);
        RefreshLivePreview(memState);
    }

    private void ApplyStateToUi(ChatSceneState s)
    {
        _suppressAutoRebuild = true;
        try
        {
            IsSceneInjectionEnabled = s.Modules.IsSceneInjectionEnabled;
            EnableTimelineTracking = s.Modules.EnableTimelineTracking;
            EnableCostumeAndStateLock = s.Modules.EnableCostumeAndStateLock;
            EnableNpcAndReputation = s.Modules.EnableNpcAndReputation;
            EnableInventoryTracking = s.Modules.EnableInventoryTracking;
            EnableCurrencyTracking = s.Modules.EnableCurrencyTracking;
            EnableRpgMechanics = s.Modules.EnableRpgMechanics;
            EnableSkillsTracking = s.Modules.EnableSkillsTracking;
            EnableAgendaAndQuests = s.Modules.EnableAgendaAndQuests;
            AutoSyncSceneWithChat = s.Modules.AutoSyncSceneWithChat;

            SceneInjectionRoleIndex = s.Modules.GetEffectiveRole() switch
            {
                "user" => 1,
                "assistant" => 2,
                _ => 0
            };
            SceneInjectionPositionIndex = Math.Clamp(s.Modules.InjectionPosition, 0, 3);
            SceneInjectionDepth = Math.Clamp(s.Modules.InjectionDepth, 0, 24);
            SceneInjectionWrapperTemplate = s.Modules.GetEffectiveWrapperTemplate();
            SceneSyncSystemPrompt = s.Modules.GetEffectiveSyncSystemPrompt();

            CurrentDayNumber = Math.Max(1, s.CurrentDayNumber);
            CurrentInWorldDate = s.CurrentInWorldDate;
            CurrentInWorldTime = s.CurrentInWorldTime;
            CurrentLocation = s.CurrentLocation;
            CurrentAtmosphere = s.CurrentAtmosphere;
            SceneSummary = s.SceneSummary;

            RpgLevel = s.RpgStats.Level;
            RpgExperience = s.RpgStats.Experience;
            RpgExperienceToNext = s.RpgStats.ExperienceToNext;
            RpgHp = s.RpgStats.Hp;
            RpgMaxHp = s.RpgStats.MaxHp;
            RpgMp = s.RpgStats.Mp;
            RpgMaxMp = s.RpgStats.MaxMp;
            RpgStamina = s.RpgStats.Stamina;
            RpgMaxStamina = s.RpgStats.MaxStamina;
            RpgStrength = s.RpgStats.Strength;
            RpgAgility = s.RpgStats.Agility;
            RpgIntelligence = s.RpgStats.Intelligence;
            RpgCharisma = s.RpgStats.Charisma;
            RpgLuck = s.RpgStats.Luck;
            RpgStatusEffects = s.RpgStats.StatusEffects;
            RpgCustomAttributes = s.RpgStats.CustomAttributes;

            Characters.Clear();
            foreach (var c in s.Characters) Characters.Add(c);
            Npcs.Clear();
            foreach (var n in s.Npcs) Npcs.Add(n);
            Reputations.Clear();
            foreach (var r in s.Reputations) Reputations.Add(r);
            Inventory.Clear();
            foreach (var i in s.Inventory) Inventory.Add(i);
            Currencies.Clear();
            foreach (var c in s.Currencies) Currencies.Add(c);
            Skills.Clear();
            foreach (var sk in s.Skills) Skills.Add(sk);
            Agenda.Clear();
            foreach (var ag in s.Agenda) Agenda.Add(ag);
        }
        finally
        {
            _suppressAutoRebuild = false;
        }
    }

    public ChatSceneState BuildStateFromUi()
    {
        _state.ChatId = _currentChat?.Id ?? 0;
        _state.Modules.IsSceneInjectionEnabled = IsSceneInjectionEnabled;
        _state.Modules.EnableTimelineTracking = EnableTimelineTracking;
        _state.Modules.EnableCostumeAndStateLock = EnableCostumeAndStateLock;
        _state.Modules.EnableNpcAndReputation = EnableNpcAndReputation;
        _state.Modules.EnableInventoryTracking = EnableInventoryTracking;
        _state.Modules.EnableCurrencyTracking = EnableCurrencyTracking;
        _state.Modules.EnableRpgMechanics = EnableRpgMechanics;
        _state.Modules.EnableSkillsTracking = EnableSkillsTracking;
        _state.Modules.EnableAgendaAndQuests = EnableAgendaAndQuests;
        _state.Modules.AutoSyncSceneWithChat = AutoSyncSceneWithChat;

        _state.Modules.InjectionRole = SceneInjectionRoleIndex switch
        {
            1 => "user",
            2 => "assistant",
            _ => "system"
        };
        _state.Modules.InjectionPosition = Math.Clamp(SceneInjectionPositionIndex, 0, 3);
        _state.Modules.InjectionDepth = Math.Clamp(SceneInjectionDepth, 0, 24);
        _state.Modules.SceneInjectionWrapperTemplate = SceneInjectionWrapperTemplate;
        _state.Modules.SceneSyncSystemPrompt = SceneSyncSystemPrompt;

        _state.CurrentDayNumber = Math.Max(1, CurrentDayNumber);
        _state.CurrentInWorldDate = CurrentInWorldDate ?? string.Empty;
        _state.CurrentInWorldTime = CurrentInWorldTime ?? string.Empty;
        _state.CurrentLocation = CurrentLocation ?? string.Empty;
        _state.CurrentAtmosphere = CurrentAtmosphere ?? string.Empty;
        _state.SceneSummary = SceneSummary ?? string.Empty;

        _state.RpgStats.Level = Math.Max(1, RpgLevel);
        _state.RpgStats.Experience = Math.Max(0, RpgExperience);
        _state.RpgStats.ExperienceToNext = Math.Max(10, RpgExperienceToNext);
        _state.RpgStats.Hp = Math.Max(0, RpgHp);
        _state.RpgStats.MaxHp = Math.Max(1, RpgMaxHp);
        _state.RpgStats.Mp = Math.Max(0, RpgMp);
        _state.RpgStats.MaxMp = Math.Max(0, RpgMaxMp);
        _state.RpgStats.Stamina = Math.Max(0, RpgStamina);
        _state.RpgStats.MaxStamina = Math.Max(0, RpgMaxStamina);
        _state.RpgStats.Strength = RpgStrength;
        _state.RpgStats.Agility = RpgAgility;
        _state.RpgStats.Intelligence = RpgIntelligence;
        _state.RpgStats.Charisma = RpgCharisma;
        _state.RpgStats.Luck = RpgLuck;
        _state.RpgStats.StatusEffects = RpgStatusEffects ?? string.Empty;
        _state.RpgStats.CustomAttributes = RpgCustomAttributes ?? string.Empty;

        _state.Characters = Characters.ToList();
        _state.Npcs = Npcs.ToList();
        _state.Reputations = Reputations.ToList();
        _state.Inventory = Inventory.ToList();
        _state.Currencies = Currencies.ToList();
        _state.Skills = Skills.ToList();
        _state.Agenda = Agenda.ToList();
        return _state;
    }

    public void RefreshLivePreview(ChatMemoryState? memState = null)
    {
        var state = BuildStateFromUi();
        var dummyChat = _currentChat ?? new Chat { CharacterName = "Персонаж" };
        var result = _sceneEngine.BuildSceneContext(dummyChat, state, memState, enableContinuityGuard: true, userName: _getUserName());

        EstimatedSceneTokens = result.EstimatedTokens;
        CompiledPreviewText = result.HasContent
            ? result.CompiledSceneBlock
            : "(Инъекция сцены выключена или все активные модули пусты — в промпт добавится 0 токенов)";

        ContinuityWarnings.Clear();
        foreach (var w in result.ContinuityWarnings)
            ContinuityWarnings.Add(w);
        OnPropertyChanged(nameof(HasContinuityWarnings));

        var modulesText = result.ActiveModuleNames.Count > 0
            ? string.Join(" · ", result.ActiveModuleNames)
            : "нет активных данных";
        var locPart = string.IsNullOrWhiteSpace(state.CurrentLocation) ? "локация не задана" : state.CurrentLocation;
        HeaderSummaryLabel = $"День {state.CurrentDayNumber} · {locPart} · ~{EstimatedSceneTokens} ток. · Модули: {modulesText}";
    }

    // --- Основные команды ---

    [RelayCommand]
    private void SelectTab(string? tabIndex)
    {
        if (int.TryParse(tabIndex, out var idx))
        {
            SelectedTab = Math.Clamp(idx, 0, 5);
            if (idx == 0) RefreshLivePreview();
        }
    }

    [RelayCommand]
    private async Task SaveSceneAsync() => await SaveSceneInternalAsync(silent: false);

    private async Task SaveSceneInternalAsync(bool silent)
    {
        if (_currentChat is null) return;
        var state = BuildStateFromUi();
        await _db.SaveChatSceneStateAsync(state);
        await _sceneEngine.MirrorSceneToMemoryStateAsync(_currentChat.Id, state);
        if (_onSceneMirroredToMemory is not null)
            await _onSceneMirroredToMemory();

        RefreshLivePreview(await _db.GetChatMemoryStateAsync(_currentChat.Id));
        if (!silent)
        {
            StatusBanner = "Сводка сцены сохранена и синхронизирована с Блоком Памяти.";
            _notifyStatus(StatusBanner);
        }
    }

    [RelayCommand]
    private async Task SyncFromChatAsync()
    {
        if (_currentChat is null || IsBusy) return;
        IsBusy = true;
        try
        {
            var state = BuildStateFromUi();
            var (_, msg) = await _sceneEngine.SyncSceneFromChatAsync(
                _currentChat,
                state,
                _getMessages(),
                _getProfiles(),
                _getActiveProfile(),
                _getUserName(),
                force: true);

            ApplyStateToUi(state);
            if (_onSceneMirroredToMemory is not null)
                await _onSceneMirroredToMemory();
            RefreshLivePreview(await _db.GetChatMemoryStateAsync(_currentChat.Id));

            StatusBanner = msg;
            _notifyStatus(msg);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void RefreshPreview() => RefreshLivePreview();

    [RelayCommand]
    private void OpenPromptInspector() => _openPromptInspector();

    [RelayCommand]
    private void OpenMemoryBlock() => _openMemoryBlock();

    [RelayCommand]
    private void ResetScenePromptsToDefault()
    {
        SceneInjectionWrapperTemplate = SceneModuleSettings.DefaultSceneInjectionWrapperTemplate;
        SceneSyncSystemPrompt = SceneModuleSettings.DefaultSceneSyncSystemPrompt;
        SceneInjectionRoleIndex = 0;
        SceneInjectionPositionIndex = 1;
        SceneInjectionDepth = 2;
        RefreshLivePreview();
        StatusBanner = "Промпты и настройки инъекции сцены сброшены к значениям по умолчанию.";
    }

    // --- CRUD: Персонажи (Costume Lock) ---

    [RelayCommand]
    private void AddCharacter()
    {
        var name = (NewCharName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        Characters.Add(new SceneCharacterState
        {
            Name = name,
            Costume = (NewCharCostume ?? string.Empty).Trim(),
            IsPresent = true,
            PhysicalState = "В норме"
        });
        NewCharName = string.Empty;
        NewCharCostume = string.Empty;
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    [RelayCommand]
    private void RemoveCharacter(SceneCharacterState? item)
    {
        if (item is null) return;
        Characters.Remove(item);
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    // --- CRUD: NPC ---

    [RelayCommand]
    private void AddNpc()
    {
        var name = (NewNpcName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        Npcs.Add(new SceneNpcRecord
        {
            Name = name,
            Faction = (NewNpcFaction ?? string.Empty).Trim(),
            Appearance = (NewNpcAppearance ?? string.Empty).Trim(),
            Status = "Жив",
            IsPresent = true
        });
        NewNpcName = string.Empty;
        NewNpcFaction = string.Empty;
        NewNpcAppearance = string.Empty;
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    [RelayCommand]
    private void RemoveNpc(SceneNpcRecord? item)
    {
        if (item is null) return;
        Npcs.Remove(item);
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    // --- CRUD: Репутация ---

    [RelayCommand]
    private void AddReputation()
    {
        var faction = (NewRepFaction ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(faction)) return;
        Reputations.Add(new SceneFactionReputation
        {
            Faction = faction,
            Value = NewRepValue,
            Rank = string.IsNullOrWhiteSpace(NewRepRank) ? "Нейтрально" : NewRepRank.Trim()
        });
        NewRepFaction = string.Empty;
        NewRepValue = 0;
        NewRepRank = "Нейтрально";
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    [RelayCommand]
    private void RemoveReputation(SceneFactionReputation? item)
    {
        if (item is null) return;
        Reputations.Remove(item);
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    // --- CRUD: Инвентарь ---

    [RelayCommand]
    private void AddInventoryItem()
    {
        var name = (NewItemName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        Inventory.Add(new SceneInventoryItem
        {
            Name = name,
            Quantity = Math.Max(1, NewItemQuantity),
            Importance = Math.Clamp(NewItemImportance, 0, 2),
            Owner = (NewItemOwner ?? string.Empty).Trim(),
            Description = (NewItemDescription ?? string.Empty).Trim()
        });
        NewItemName = string.Empty;
        NewItemQuantity = 1;
        NewItemImportance = 0;
        NewItemDescription = string.Empty;
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    [RelayCommand]
    private void RemoveInventoryItem(SceneInventoryItem? item)
    {
        if (item is null) return;
        Inventory.Remove(item);
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    // --- CRUD: Деньги ---

    [RelayCommand]
    private void AddCurrency()
    {
        var name = (NewCurrencyName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        Currencies.Add(new SceneCurrencyWallet
        {
            Name = name,
            Amount = Math.Max(0, NewCurrencyAmount),
            Symbol = (NewCurrencySymbol ?? string.Empty).Trim()
        });
        NewCurrencyName = string.Empty;
        NewCurrencyAmount = 0;
        NewCurrencySymbol = string.Empty;
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    [RelayCommand]
    private void RemoveCurrency(SceneCurrencyWallet? item)
    {
        if (item is null) return;
        Currencies.Remove(item);
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    // --- CRUD: Навыки ---

    [RelayCommand]
    private void AddSkill()
    {
        var name = (NewSkillName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        Skills.Add(new SceneSkillEntry
        {
            Name = name,
            Level = string.IsNullOrWhiteSpace(NewSkillLevel) ? "Ур. 1" : NewSkillLevel.Trim(),
            Category = string.IsNullOrWhiteSpace(NewSkillCategory) ? "Общее" : NewSkillCategory.Trim(),
            Description = (NewSkillDescription ?? string.Empty).Trim()
        });
        NewSkillName = string.Empty;
        NewSkillDescription = string.Empty;
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    [RelayCommand]
    private void RemoveSkill(SceneSkillEntry? item)
    {
        if (item is null) return;
        Skills.Remove(item);
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    // --- CRUD: Квесты и сюжетные крючки ---

    [RelayCommand]
    private void AddAgendaItem()
    {
        var title = (NewAgendaTitle ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(title)) return;
        Agenda.Add(new SceneAgendaItem
        {
            Title = title,
            Category = string.IsNullOrWhiteSpace(NewAgendaCategory) ? "Квест" : NewAgendaCategory.Trim(),
            DueHint = (NewAgendaDueHint ?? string.Empty).Trim()
        });
        NewAgendaTitle = string.Empty;
        NewAgendaDueHint = string.Empty;
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }

    [RelayCommand]
    private void RemoveAgendaItem(SceneAgendaItem? item)
    {
        if (item is null) return;
        Agenda.Remove(item);
        RefreshLivePreview();
        _ = SaveSceneInternalAsync(silent: true);
    }
}
