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
    public ObservableCollection<Message> Messages { get; } = new();
    public ObservableCollection<ConnectionProfile> Profiles { get; } = new();
    public ObservableCollection<string> AvailableModels { get; } = new();
    public ObservableCollection<Chat> Chats { get; } = new();
    public ObservableCollection<CharacterGalleryItem> CharacterGalleryItems { get; } = new();
    public ObservableCollection<PersonaGalleryItem> PersonaGalleryItems { get; } = new();
    public ObservableCollection<CharacterGalleryItem> CharacterMarqueeItems { get; } = new();
    public ObservableCollection<CharacterTopItem> CharacterTopItems { get; } = new();
    public ObservableCollection<Chat> CurrentCharacterChats { get; } = new();
    public ObservableCollection<Chat> RecentCharacterChats { get; } = new();
    public ObservableCollection<GenerationPreset> GenerationPresets { get; } = new();
    public ObservableCollection<PromptModule> PromptModules { get; } = new();
    public PromptWorkspaceViewModel PromptWorkspace { get; }
    public CharacterConstructorViewModel CharacterConstructor { get; }
    public PersonaEditorViewModel PersonaEditor { get; }
    public LorebookWorkspaceViewModel LorebookWorkspace { get; }
    public MemoryWorkspaceViewModel MemoryWorkspace { get; }
    public SceneWorkspaceViewModel SceneWorkspace { get; }
    public PromptInspectorViewModel PromptInspector { get; }
    public ObservableCollection<RoadwayOptionItem> RoadwayOptions { get; } = new();
    [ObservableProperty] private bool _isRoadwayPanelOpen;
    [ObservableProperty] private bool _isRoadwayBusy;
    [ObservableProperty] private string _roadwayStatusLabel = "Режиссёр развилок (Roadway) — 6 идей для следующего хода";
    public bool HasPromptModules => PromptModules.Count > 0;
    public bool HasCharacterTopItems => CharacterTopItems.Count > 0;
    public double CharacterMarqueeTrackWidth => CharacterMarqueeItems.Count * CharacterMarqueeCardStride;
    public double CharacterMarqueeLoopWidth => Math.Min(CharacterGalleryItems.Count(item => !item.IsAddCard), 10) * CharacterMarqueeCardStride;
    public ObservableCollection<ChatGroup> ChatGroups { get; } = new();
    public ObservableCollection<WorkspaceTab> OpenChatTabs { get; } = new();
    public ObservableCollection<StarterCharacterCard> StarterCharacters { get; } = new();
    public ObservableCollection<Lorebook> PreviewLorebooks => LorebookWorkspace.Books;
    public ObservableCollection<ExtensionPreviewItem> PreviewExtensions { get; } = new();
    public ObservableCollection<CommandPaletteItem> FilteredPaletteItems { get; } = new();
    public ObservableCollection<HomeRecentCharacterItem> HomeRecentCharacters { get; } = new();
    [ObservableProperty] private bool _isCurrentCharacterChatListOpen;

    // Стартовый экран (полноэкранная PlayStation-панель при запуске, сползающая вверх при скролле)
    [ObservableProperty] private bool _isStartPageActive = true;
    [ObservableProperty] private bool _isCharacterTopOpen;
    [ObservableProperty] private bool _isCharacterTopByMessages;
    public bool IsChatFeedVisible => true;
    public bool HasActiveCharacterChat => SelectedChat is not null;
    public bool IsEmptyChatState => Messages.Count == 0;
    public bool HasHomeRecentCharacters => HomeRecentCharacters.Count > 0;
    public string HomeLastChatSubtitle
    {
        get
        {
            var latest = HomeRecentCharacters.FirstOrDefault()?.TargetChat ?? Chats.FirstOrDefault() ?? SelectedChat;
            if (latest is null) return "Начать новый диалог";
            var name = string.IsNullOrWhiteSpace(latest.CharacterName) ? "Ассистент" : latest.CharacterName.Trim();
            return $"Продолжить разговор с {name}";
        }
    }
    public string HomeApiShortcutTitle => string.IsNullOrWhiteSpace(SelectedProfile?.Name)
        ? "Настройки API"
        : SelectedProfile.Name.Trim();
    public string HomeApiShortcutSubtitle => !string.IsNullOrWhiteSpace(ModelName)
        ? ModelName.Trim()
        : string.IsNullOrWhiteSpace(BaseUrl)
            ? "Не подключено"
            : "Модель не выбрана";
    public string StageTitle => SelectedChat?.Title ?? "Чат";
    public string SubHeaderTitle => $"Chatting with - {SelectedChat?.CharacterName ?? "Ассистент"}";

    private bool _hadActiveCharacterChat;
    private bool _wasCharacterInspectorCollapsedBeforeEmpty;

    partial void OnIsStartPageActiveChanged(bool value)
    {
        if (value)
        {
            RefreshHomeRecentCharacters();
            OnPropertyChanged(nameof(HomeLastChatSubtitle));
            OnPropertyChanged(nameof(HomeApiShortcutTitle));
            OnPropertyChanged(nameof(HomeApiShortcutSubtitle));
        }
        OnPropertyChanged(nameof(StageTitle));
        OnPropertyChanged(nameof(SubHeaderTitle));
        SyncOpenTabsActiveState();
    }

    partial void OnIsCharacterTopByMessagesChanged(bool value) => RefreshCharacterTopChart();

    partial void OnActivePersonaNameChanged(string value) => SyncActivePersonaState();

    partial void OnUserInterfaceFontFamilyChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || Avalonia.Application.Current is not { } app)
            return;
        app.Resources["Theme.FontFamily"] = new Avalonia.Media.FontFamily(value);
    }

    partial void OnSelectedChatChanged(Chat? value)
    {
        ChatMacroProcessor.UserName = ActivePersonaName;
        ChatMacroProcessor.CharName = value?.CharacterName ?? "";
        ChatAvatarPreviewBitmap = null;
        OnPropertyChanged(nameof(StageTitle));
        OnPropertyChanged(nameof(SubHeaderTitle));
        OnPropertyChanged(nameof(HomeLastChatSubtitle));
        OnPropertyChanged(nameof(DeleteConfirmationMessage));
        SyncCharacterInspectorAvailability();
        RefreshCurrentCharacterChats();
        SyncOpenTabsActiveState();
    }

    // Activity Rail & Панели (сворачивание / Zen)
    [ObservableProperty] private string _activeRailSection = "characters";
    [ObservableProperty] private bool _isLeftPanelCollapsed = true;
    [ObservableProperty] private bool _isRightPanelCollapsed = true;
    [ObservableProperty] private bool _isSectionPanelOpen;
    private bool _isPersonaInspector;

    public bool IsPersonaInspector
    {
        get => _isPersonaInspector;
        set
        {
            if (SetProperty(ref _isPersonaInspector, value))
                NotifyCharacterInspectorStateChanged();
        }
    }

    public double LeftPanelWidth => IsLeftPanelCollapsed ? 0 : 272;
    public double RightPanelWidth => !IsRightPanelVisible ? 0 : 308;
    public bool IsLeftPanelExpanded => !IsLeftPanelCollapsed;
    public bool IsRightPanelExpanded => !IsRightPanelCollapsed;
    public bool IsPersonaInspectorExpanded => IsRightPanelExpanded && IsPersonaInspector;
    public bool IsCharacterInspectorExpanded => IsRightPanelExpanded && !IsPersonaInspector && HasActiveCharacterChat;
    public bool IsRightPanelVisible => IsPersonaInspectorExpanded || IsCharacterInspectorExpanded;
    public bool CanExpandCharacterInspector => !IsRightPanelVisible && HasActiveCharacterChat;
    public bool IsZenMode => IsLeftPanelCollapsed && !IsRightPanelVisible;

    public GridLength LeftColumnWidth => IsLeftPanelExpanded ? new GridLength(320, GridUnitType.Pixel) : new GridLength(0, GridUnitType.Pixel);

    public GridLength CenterColumnWidth => new GridLength(1, GridUnitType.Star);

    public GridLength GutterColumnWidth => GridLength.Auto;

    public GridLength RightColumnWidth => !IsRightPanelVisible
        ? new GridLength(0, GridUnitType.Pixel)
        : new GridLength(20, GridUnitType.Star);

    public bool IsRailCharacters => IsSectionPanelOpen && ActiveRailSection == "characters";
    public bool IsRailCharacterConstructor => IsSectionPanelOpen && ActiveRailSection == "character-constructor";
    public bool IsRailHistory => IsSectionPanelOpen && ActiveRailSection == "scene";
    public bool IsRailLorebooks => IsSectionPanelOpen && ActiveRailSection == "lorebooks";
    public bool IsRailExtensions => IsSectionPanelOpen && ActiveRailSection == "extensions";
    public bool IsRailPersonas => IsSectionPanelOpen && ActiveRailSection == "personas";
    public bool IsRailMemory => IsSectionPanelOpen && ActiveRailSection == "memory";
    public bool IsRailGeneration => IsSectionPanelOpen && ActiveRailSection == "generation";
    public bool IsSectionCharacters => ActiveRailSection == "characters";
    public bool IsSectionCharacterConstructor => ActiveRailSection == "character-constructor";
    public bool IsSectionPersonas => ActiveRailSection == "personas";
    public bool IsSectionLorebooks => ActiveRailSection == "lorebooks";
    public bool IsSectionMemory => ActiveRailSection == "memory";
    public bool IsSectionExtensions => ActiveRailSection == "extensions";
    public bool IsSectionScene => ActiveRailSection == "scene";
    public bool IsSectionGeneration => ActiveRailSection == "generation";
    public bool IsSectionFullBleed => IsSectionCharacterConstructor || IsSectionMemory || IsSectionScene || IsSectionLorebooks;

    public string SectionPanelTitle => ActiveRailSection switch
    {
        "characters" => "Персонажи и чаты",
        "character-constructor" => CharacterConstructor.IsEditMode ? "Редактирование персонажа" : "Конструктор персонажа",
        "personas" => "Персоны пользователя",
        "lorebooks" => "Лорбуки",
        "memory" => "Блок памяти",
        "extensions" => "Расширения",
        "scene" => "Содержание сцены",
        "generation" => "Настройки генерации",
        _ => "Панель"
    };

    public string LeftSidebarTitle => ActiveRailSection switch
    {
        "history" => "НЕДАВНИЕ ЧАТЫ И ИСТОРИЯ",
        "character-constructor" => "КОНСТРУКТОР ПЕРСОНАЖА",
        "lorebooks" => "ЛОРБУКИ (WORLD INFO)",
        "extensions" => "РАСШИРЕНИЯ",
        _ => "ПЕРСОНАЖИ И ЧАТЫ"
    };

    partial void OnActiveRailSectionChanged(string value)
    {
        OnPropertyChanged(nameof(IsRailCharacters));
        OnPropertyChanged(nameof(IsRailCharacterConstructor));
        OnPropertyChanged(nameof(IsRailHistory));
        OnPropertyChanged(nameof(IsRailLorebooks));
        OnPropertyChanged(nameof(IsRailExtensions));
        OnPropertyChanged(nameof(IsRailPersonas));
        OnPropertyChanged(nameof(IsRailMemory));
        OnPropertyChanged(nameof(IsRailGeneration));
        OnPropertyChanged(nameof(IsSectionCharacters));
        OnPropertyChanged(nameof(IsSectionCharacterConstructor));
        OnPropertyChanged(nameof(IsSectionPersonas));
        OnPropertyChanged(nameof(IsSectionLorebooks));
        OnPropertyChanged(nameof(IsSectionMemory));
        OnPropertyChanged(nameof(IsSectionExtensions));
        OnPropertyChanged(nameof(IsSectionScene));
        OnPropertyChanged(nameof(IsSectionGeneration));
        OnPropertyChanged(nameof(IsSectionFullBleed));
        OnPropertyChanged(nameof(SectionPanelTitle));
        OnPropertyChanged(nameof(LeftSidebarTitle));
    }

    partial void OnIsSectionPanelOpenChanged(bool value)
    {
        NotifyRailActiveStatesChanged();
    }

    private void NotifyRailActiveStatesChanged()
    {
        OnPropertyChanged(nameof(IsRailCharacters));
        OnPropertyChanged(nameof(IsRailCharacterConstructor));
        OnPropertyChanged(nameof(IsRailHistory));
        OnPropertyChanged(nameof(IsRailLorebooks));
        OnPropertyChanged(nameof(IsRailExtensions));
        OnPropertyChanged(nameof(IsRailPersonas));
        OnPropertyChanged(nameof(IsRailMemory));
        OnPropertyChanged(nameof(IsRailGeneration));
    }

    private void NotifyCharacterInspectorStateChanged()
    {
        OnPropertyChanged(nameof(HasActiveCharacterChat));
        OnPropertyChanged(nameof(RightPanelWidth));
        OnPropertyChanged(nameof(IsRightPanelExpanded));
        OnPropertyChanged(nameof(IsPersonaInspectorExpanded));
        OnPropertyChanged(nameof(IsCharacterInspectorExpanded));
        OnPropertyChanged(nameof(IsRightPanelVisible));
        OnPropertyChanged(nameof(CanExpandCharacterInspector));
        OnPropertyChanged(nameof(IsZenMode));
        OnPropertyChanged(nameof(RightColumnWidth));
    }

    private void SyncCharacterInspectorAvailability()
    {
        if (!HasActiveCharacterChat)
        {
            if (_hadActiveCharacterChat && !IsPersonaInspector)
                _wasCharacterInspectorCollapsedBeforeEmpty = IsRightPanelCollapsed;

            _hadActiveCharacterChat = false;
            ClearCharacterInspectorFields();

            if (!IsPersonaInspector)
                IsRightPanelCollapsed = true;
        }
        else
        {
            if (SelectedChat is not null)
                PopulateCharacterInspectorFields(SelectedChat);

            if (!_hadActiveCharacterChat && !IsPersonaInspector)
                IsRightPanelCollapsed = _wasCharacterInspectorCollapsedBeforeEmpty;

            _hadActiveCharacterChat = true;
        }

        RefreshCurrentCharacterChats();
        NotifyCharacterInspectorStateChanged();
    }

    private void PopulateCharacterInspectorFields(Chat chat)
    {
        _isLoadingChatFields = true;
        try
        {
            CharacterBio = chat.Bio;
            CharacterDescription = chat.CharacterDescription;
            CharacterAge = chat.Age;
            CharacterSex = chat.Sex;
            CharacterGender = chat.Gender;
            CharacterGenre = chat.MainGenre;
            CharacterTags = chat.Tags;
            FirstChatMessage = chat.FirstMessage;
            chat.AvatarBitmap ??= LocalMediaStorageService.TryLoadBitmap(chat.AvatarPath);
            CharacterAvatarBitmap = chat.AvatarBitmap;
        }
        finally
        {
            _isLoadingChatFields = false;
        }

        RebuildAlternateGreetingTiles(chat);
    }

    private void ClearCharacterInspectorFields()
    {
        _isLoadingChatFields = true;
        try
        {
            CharacterBio = string.Empty;
            CharacterDescription = string.Empty;
            CharacterAge = string.Empty;
            CharacterSex = string.Empty;
            CharacterGender = string.Empty;
            CharacterGenre = string.Empty;
            CharacterTags = string.Empty;
            FirstChatMessage = string.Empty;
            CharacterAvatarBitmap = null;
            ChatAvatarPreviewBitmap = null;
        }
        finally
        {
            _isLoadingChatFields = false;
        }

        AlternateGreetingTiles.Clear();
        OnPropertyChanged(nameof(HasAlternateGreetings));
        IsCurrentCharacterChatListOpen = false;
    }

    partial void OnIsLeftPanelCollapsedChanged(bool value)
    {
        OnPropertyChanged(nameof(LeftPanelWidth));
        OnPropertyChanged(nameof(IsLeftPanelExpanded));
        OnPropertyChanged(nameof(IsZenMode));
        OnPropertyChanged(nameof(LeftColumnWidth));
        OnPropertyChanged(nameof(CenterColumnWidth));
        OnPropertyChanged(nameof(GutterColumnWidth));
        OnPropertyChanged(nameof(RightColumnWidth));
    }

    partial void OnIsRightPanelCollapsedChanged(bool value)
    {
        NotifyCharacterInspectorStateChanged();
        OnPropertyChanged(nameof(LeftColumnWidth));
        OnPropertyChanged(nameof(CenterColumnWidth));
        OnPropertyChanged(nameof(GutterColumnWidth));
    }

    // Поиск и фильтры
    [ObservableProperty] private Chat? _selectedChat;
    [ObservableProperty] private string _globalSearchQuery = string.Empty;
    [ObservableProperty] private bool _showFavoritesOnly;
    public int ChatsCount => Chats.Count;

    private bool _isDeleteConfirmationOpen;
    private string? _pendingGalleryCharacterDelete;
    public bool IsDeleteConfirmationOpen
    {
        get => _isDeleteConfirmationOpen;
        set => SetProperty(ref _isDeleteConfirmationOpen, value);
    }
    public string DeleteConfirmationMessage => _pendingGalleryCharacterDelete is { } characterName
        ? $"Персонаж «{characterName}» и все связанные с ним чаты ({Chats.Count(chat => string.Equals(chat.CharacterName.Trim(), characterName, StringComparison.OrdinalIgnoreCase))}) будут удалены без возможности восстановления."
        : SelectedChat is null
            ? string.Empty
            : $"Карточка «{SelectedChat.CharacterName}» и связанный чат будут удалены без возможности восстановления.";

    // Поля карточки персонажа в правом инспекторе
    [ObservableProperty] private string _characterBio = string.Empty;
    [ObservableProperty] private string _characterDescription = string.Empty;
    [ObservableProperty] private string _characterAge = string.Empty;
    [ObservableProperty] private string _characterSex = string.Empty;
    [ObservableProperty] private string _characterGender = string.Empty;
    [ObservableProperty] private string _characterGenre = string.Empty;
    [ObservableProperty] private string _characterTags = "roleplay, assistant";
    [ObservableProperty] private string _firstChatMessage = string.Empty;
    [ObservableProperty] private string _userAvatarPath = string.Empty;
    [ObservableProperty] private string _backgroundImagePath = string.Empty;
    [ObservableProperty] private string _userInterfaceFontFamily = "Inter";

    [ObservableProperty] private Bitmap? _characterAvatarBitmap;
    [ObservableProperty] private Bitmap? _userAvatarBitmap;
    [ObservableProperty] private Bitmap? _chatAvatarPreviewBitmap;
    [ObservableProperty] private Bitmap? _backgroundBitmap;

    public bool HasCharacterAvatar => CharacterAvatarBitmap is not null;
    public bool HasUserAvatar => UserAvatarBitmap is not null;
    public bool HasChatAvatarPreview => ChatAvatarPreviewBitmap is not null;
    public bool HasBackgroundImage => BackgroundBitmap is not null;
    public int FirstMessageTokens => string.IsNullOrEmpty(FirstChatMessage)
        ? 0
        : (int)Math.Ceiling(FirstChatMessage.Length / 3.5);
    public int CharacterDescriptionTokens => string.IsNullOrEmpty(CharacterDescription)
        ? 0
        : (int)Math.Ceiling(CharacterDescription.Length / 3.5);

    partial void OnCharacterAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCharacterAvatar));
    partial void OnUserAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasUserAvatar));
    partial void OnChatAvatarPreviewBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasChatAvatarPreview));
    partial void OnBackgroundBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasBackgroundImage));
        if (Avalonia.Application.Current is { } app)
            AlbaSpace.Themes.ThemeManager.SetSurfaceTransparency(app, value is not null);
    }

    public void ToggleChatAvatarPreview(Bitmap? bitmap)
    {
        if (bitmap is null) return;
        ChatAvatarPreviewBitmap = ReferenceEquals(ChatAvatarPreviewBitmap, bitmap) ? null : bitmap;
    }

    [RelayCommand]
    private void CloseChatAvatarPreview() => ChatAvatarPreviewBitmap = null;

    partial void OnCharacterBioChanged(string value)
    {
        SyncChatField(c => c.Bio = value);
        UpdateChatPromptStats();
    }
    partial void OnCharacterDescriptionChanged(string value)
    {
        OnPropertyChanged(nameof(CharacterDescriptionTokens));
        SyncChatField(c => c.CharacterDescription = value);
        UpdateChatPromptStats();
    }
    partial void OnCharacterAgeChanged(string value) => SyncChatField(c => c.Age = value);
    partial void OnCharacterSexChanged(string value) => SyncChatField(c => c.Sex = value);
    partial void OnCharacterGenderChanged(string value) => SyncChatField(c => c.Gender = value);
    partial void OnCharacterGenreChanged(string value) => SyncChatField(c => c.MainGenre = value);
    partial void OnCharacterTagsChanged(string value)
    {
        SyncChatField(c => c.Tags = value);
        UpdateChatPromptStats();
    }
    partial void OnFirstChatMessageChanged(string value)
    {
        OnPropertyChanged(nameof(FirstMessageTokens));
        SyncChatField(c => c.FirstMessage = value);
        UpdateChatPromptStats();
    }

    private void SyncChatField(Action<Chat> apply)
    {
        if (_isLoadingChatFields || _currentChat is null) return;
        apply(_currentChat);
    }

}
