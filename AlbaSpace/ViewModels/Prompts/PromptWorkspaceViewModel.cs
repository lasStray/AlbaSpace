using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using AlbaSpace.Models;
using AlbaSpace.Services;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

public sealed partial class PromptWorkspaceViewModel : ObservableObject, IDisposable
{
    private readonly IPromptWorkspaceDataSource _source;
    private readonly IPromptMetadataProvider _metadataProvider;
    private readonly PromptStateManager _stateManager;
    private readonly SemaphoreSlim _stateChangeGate = new(1, 1);
    private readonly Dictionary<string, PromptNodeViewModel> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _expansionBeforeSearch = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _searchCancellation;
    private HashSet<string> _searchMatches = new(StringComparer.OrdinalIgnoreCase);
    private bool _searchWasActive;
    private string _searchText = string.Empty;
    private string _errorMessage = string.Empty;
    private PromptWorkspaceViewMode _viewMode = PromptWorkspaceViewMode.CategoryTray;
    private PromptSearchScope _searchScope;
    private PromptNodeViewModel? _selectedCategory;
    private PromptNodeViewModel? _selectedMoveTarget;
    private PromptNodeViewModel? _selectedNode;
    private bool _isSearching;
    private IPromptItem? _editingItem;
    private string _editorName = string.Empty;
    private string _editorDescription = string.Empty;
    private string _editorTags = string.Empty;
    private string _editorRequires = string.Empty;
    private string _editorConflicts = string.Empty;
    private string _editorGroup = string.Empty;
    private string _editorPromptContent = string.Empty;
    private string _editorSectionPath = string.Empty;
    private string _editorError = string.Empty;
    private bool _isEditorOpen;
    private bool _isSavingEditor;
    private PromptRoleOption? _selectedEditorRole;
    private PromptGroupModeOption? _selectedEditorGroupMode;

    public PromptWorkspaceViewModel(
        IPromptWorkspaceDataSource source,
        IPromptMetadataProvider metadataProvider,
        PromptStateManager stateManager)
    {
        _source = source;
        _metadataProvider = metadataProvider;
        _stateManager = stateManager;
        RootSections = new ObservableCollection<PromptNodeViewModel>();
        VisibleNodes = new ObservableCollection<PromptNodeViewModel>();
        ViewModes = Enum.GetValues<PromptWorkspaceViewMode>();
        SearchScopes = Enum.GetValues<PromptSearchScope>();
        MoveTargets = new ObservableCollection<PromptNodeViewModel>();
        EditorRoleOptions =
        [
            new(PromptItemRole.Text, "Текстовый блок"),
            new(PromptItemRole.Container, "Секция"),
            new(PromptItemRole.Switch, "Переключатель"),
            new(PromptItemRole.Resolver, "Резолвер")
        ];
        EditorGroupModeOptions =
        [
            new(PromptGroupMode.None, "Обычное включение"),
            new(PromptGroupMode.PickOne, "Выбрать один вариант")
        ];
        SavePromptEditorCommand = new AsyncRelayCommand(SavePromptEditorAsync, () => !IsSavingEditor);
        ClosePromptEditorCommand = new RelayCommand(ClosePromptEditor, () => !IsSavingEditor);
        MoveSelectedCommand = new AsyncRelayCommand(async () =>
        {
            if (SelectedNode is not null)
                await MoveSelectedAsync(SelectedNode, SelectedMoveTarget);
        });
        JumpSelectedCategoryCommand = new RelayCommand(() =>
        {
            if (SelectedCategory is not null)
                JumpTo(SelectedCategory);
        });
        RefreshItems();
    }

    internal PromptNodeViewModel GetNode(PromptTreeNode node) => GetOrCreate(node);

    public ObservableCollection<PromptNodeViewModel> RootSections { get; }
    public ObservableCollection<PromptNodeViewModel> VisibleNodes { get; }
    public ObservableCollection<PromptNodeViewModel> MoveTargets { get; }
    public IReadOnlyList<PromptRoleOption> EditorRoleOptions { get; }
    public IReadOnlyList<PromptGroupModeOption> EditorGroupModeOptions { get; }
    public ICommand MoveSelectedCommand { get; }
    public ICommand JumpSelectedCategoryCommand { get; }
    public ICommand SavePromptEditorCommand { get; }
    public ICommand ClosePromptEditorCommand { get; }
    public bool IsEditorOpen { get => _isEditorOpen; private set => SetProperty(ref _isEditorOpen, value); }
    public bool IsSavingEditor
    {
        get => _isSavingEditor;
        private set
        {
            if (SetProperty(ref _isSavingEditor, value))
            {
                (SavePromptEditorCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
                (ClosePromptEditorCommand as RelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }
    public string EditorName { get => _editorName; set => SetProperty(ref _editorName, value); }
    public string EditorDescription { get => _editorDescription; set => SetProperty(ref _editorDescription, value); }
    public string EditorTags { get => _editorTags; set => SetProperty(ref _editorTags, value); }
    public string EditorRequires { get => _editorRequires; set => SetProperty(ref _editorRequires, value); }
    public string EditorConflicts { get => _editorConflicts; set => SetProperty(ref _editorConflicts, value); }
    public string EditorGroup { get => _editorGroup; set => SetProperty(ref _editorGroup, value); }
    public string EditorPromptContent { get => _editorPromptContent; set => SetProperty(ref _editorPromptContent, value); }
    public string EditorSectionPath { get => _editorSectionPath; private set => SetProperty(ref _editorSectionPath, value); }
    public string EditorError { get => _editorError; private set => SetProperty(ref _editorError, value); }
    public bool HasEditorError => !string.IsNullOrWhiteSpace(EditorError);
    public bool IsEditorPickOne => SelectedEditorGroupMode?.Mode == PromptGroupMode.PickOne;
    public PromptRoleOption? SelectedEditorRole
    {
        get => _selectedEditorRole;
        set => SetProperty(ref _selectedEditorRole, value);
    }

    private string _editorInjectionRole = "system";
    private int _editorInjectionPosition = 0;
    private int _editorInjectionDepth = 0;
    private PromptInjectionPositionOption? _selectedEditorInjectionPosition;

    public IReadOnlyList<string> EditorInjectionRoleOptions { get; } = ["system", "user", "assistant"];
    public IReadOnlyList<PromptInjectionPositionOption> EditorInjectionPositionOptions { get; } =
    [
        new(0, "0 · В общем system-промпте"),
        new(1, "1 · На глубине истории диалога"),
        new(2, "2 · Перед историей отдельным сообщением"),
        new(3, "3 · В конце истории отдельным сообщением")
    ];

    public string EditorInjectionRole
    {
        get => _editorInjectionRole;
        set => SetProperty(ref _editorInjectionRole, value);
    }

    public int EditorInjectionPosition
    {
        get => _editorInjectionPosition;
        set
        {
            if (SetProperty(ref _editorInjectionPosition, value))
            {
                _selectedEditorInjectionPosition = EditorInjectionPositionOptions.FirstOrDefault(o => o.Position == value)
                    ?? EditorInjectionPositionOptions[0];
                OnPropertyChanged(nameof(SelectedEditorInjectionPosition));
            }
        }
    }

    public int EditorInjectionDepth
    {
        get => _editorInjectionDepth;
        set
        {
            if (SetProperty(ref _editorInjectionDepth, Math.Clamp(value, 0, 50)))
                OnPropertyChanged(nameof(EditorInjectionDepthDecimal));
        }
    }

    public decimal? EditorInjectionDepthDecimal
    {
        get => _editorInjectionDepth;
        set => EditorInjectionDepth = Math.Clamp((int)(value ?? 0m), 0, 50);
    }

    public PromptInjectionPositionOption? SelectedEditorInjectionPosition
    {
        get => _selectedEditorInjectionPosition;
        set
        {
            if (SetProperty(ref _selectedEditorInjectionPosition, value) && value is not null)
            {
                _editorInjectionPosition = value.Position;
                OnPropertyChanged(nameof(EditorInjectionPosition));
            }
        }
    }
    public PromptGroupModeOption? SelectedEditorGroupMode
    {
        get => _selectedEditorGroupMode;
        set
        {
            if (SetProperty(ref _selectedEditorGroupMode, value))
                OnPropertyChanged(nameof(IsEditorPickOne));
        }
    }
    public IReadOnlyList<PromptWorkspaceViewMode> ViewModes { get; }
    public IReadOnlyList<PromptSearchScope> SearchScopes { get; }
    public PromptWorkspaceViewMode ViewMode
    {
        get => _viewMode;
        set
        {
            if (SetProperty(ref _viewMode, value))
            {
                if (value == PromptWorkspaceViewMode.CategoryTray && SelectedNode is not null)
                {
                    var root = SelectedNode.TreeNode;
                    while (root.Parent is not null)
                        root = root.Parent;
                    SelectedCategory = GetOrCreate(root);
                }
                if (value == PromptWorkspaceViewMode.CategoryTray && SelectedCategory is not null)
                    SelectedCategory.IsExpanded = true;
                RefreshVisibleNodes();
                OnPropertyChanged(nameof(IsAccordion));
                OnPropertyChanged(nameof(IsCategoryTray));
                OnPropertyChanged(nameof(IsAccordionMode));
                OnPropertyChanged(nameof(IsCategoryTrayMode));
            }
        }
    }
    public bool IsTextSearch
    {
        get => SearchScope == PromptSearchScope.PromptText;
        set
        {
            if (value != IsTextSearch)
                SearchScope = value ? PromptSearchScope.PromptText : PromptSearchScope.Metadata;
        }
    }
    public bool IsAccordionMode
    {
        get => IsAccordion;
        set
        {
            if (value)
                ViewMode = PromptWorkspaceViewMode.Accordion;
            else
                OnPropertyChanged(nameof(IsAccordionMode));
        }
    }
    public bool IsCategoryTrayMode
    {
        get => IsCategoryTray;
        set
        {
            if (value)
                ViewMode = PromptWorkspaceViewMode.CategoryTray;
            else
                OnPropertyChanged(nameof(IsCategoryTrayMode));
        }
    }
    public PromptSearchScope SearchScope
    {
        get => _searchScope;
        set
        {
            if (SetProperty(ref _searchScope, value))
            {
                OnPropertyChanged(nameof(IsTextSearch));
                _ = SearchAsync();
            }
        }
    }
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                OnPropertyChanged(nameof(HasSearch));
                _ = SearchAsync();
            }
        }
    }
    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }
    public bool IsSearching
    {
        get => _isSearching;
        private set
        {
            if (SetProperty(ref _isSearching, value))
                OnPropertyChanged(nameof(SearchStatus));
        }
    }
    public bool IsAccordion => ViewMode == PromptWorkspaceViewMode.Accordion;
    public bool IsCategoryTray => ViewMode == PromptWorkspaceViewMode.CategoryTray;
    public bool HasSearch => !string.IsNullOrWhiteSpace(SearchText);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public string SearchStatus => IsSearching ? "Поиск по тексту промпта…" : string.Empty;
    public string ResultSummary => HasSearch
        ? $"Найдено: {_searchMatches.Count}"
        : $"Разделов: {RootSections.Count}";
    public bool HasVisibleNodes => VisibleNodes.Count > 0;
    public bool IsEmpty => !HasVisibleNodes;
    public string EmptyMessage => HasSearch
        ? "По этому запросу ничего не найдено. Измените фильтр или выберите другую секцию."
        : RootSections.Count == 0
            ? "Создайте первую секцию — в ней будут храниться связанные промпты."
            : "В этой секции пока нет промптов. Добавьте первый блок, чтобы начать собирать её содержимое.";
    public PromptNodeViewModel? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value))
            {
                if (IsCategoryTray && value is not null)
                    value.IsExpanded = true;
                RefreshVisibleNodes();
            }
        }
    }

    public void Dispose()
    {
        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
    }
}
