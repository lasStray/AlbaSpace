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

public sealed class PromptNodeViewModel : ObservableObject
{
    private readonly PromptWorkspaceViewModel _workspace;
    private readonly IPromptMetadataProvider _metadataProvider;
    private bool _isExpanded;
    private bool _isSearchMatch;
    private bool _hasRecentChange;
    private bool _isEnabled;
    private CancellationTokenSource? _accentCancellation;
    private ObservableCollection<PromptNodeViewModel>? _children;

    internal PromptNodeViewModel(PromptTreeNode treeNode, PromptWorkspaceViewModel workspace, IPromptMetadataProvider metadataProvider)
    {
        TreeNode = treeNode;
        _workspace = workspace;
        _metadataProvider = metadataProvider;
        _isEnabled = treeNode.Item.IsEnabled;
        ToggleExpandedCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        ToggleEnabledCommand = new AsyncRelayCommand<bool?>(async enabled => await _workspace.ToggleNodeAsync(this, enabled ?? !IsEnabled));
        ToggleBranchCommand = new AsyncRelayCommand<bool?>(async enabled => await _workspace.SetBranchEnabledAsync(this, enabled ?? !IsEnabled));
        JumpCommand = new RelayCommand(() => _workspace.JumpTo(this));
        EditCommand = new RelayCommand(() => _workspace.OpenPromptEditor(this));
    }

    public PromptTreeNode TreeNode { get; private set; }
    public string LogicalKey => TreeNode.LogicalKey;
    public string Name => StripHeading(TreeNode.Item.Name);

    public override string ToString() => Name;
    public string Icon => string.IsNullOrWhiteSpace(Metadata.Icon) ? "◇" : Metadata.Icon;
    public string AccentColor => string.IsNullOrWhiteSpace(Metadata.AccentColor) ? "#7651C8" : Metadata.AccentColor;
    public IBrush AccentBrush
    {
        get
        {
            try
            {
                return new SolidColorBrush(Color.Parse(AccentColor));
            }
            catch (FormatException)
            {
                return new SolidColorBrush(Color.Parse("#7651C8"));
            }
        }
    }
    public string Category => Metadata.Category ?? (TreeNode.Parent is null ? Name : StripHeading(TreeNode.Parent.Item.Name));
    public string Description => Metadata.Description ?? "Нет описания";
    public string RoleBadge => Metadata.Role switch
    {
        PromptItemRole.Container => "Секция",
        PromptItemRole.Switch => "Переключатель",
        PromptItemRole.Resolver => "Резолвер",
        _ => "Промпт"
    };
    public int EstimatedTokens
    {
        get
        {
            if (Metadata.Role is PromptItemRole.Container or PromptItemRole.Switch)
                return 0;
            var clean = _metadataProvider.RemoveMetadata(TreeNode.Item.Content).Trim();
            return string.IsNullOrEmpty(clean) ? 0 : (int)Math.Ceiling(clean.Length / 3.5);
        }
    }
    public bool HasEstimatedTokens => EstimatedTokens > 0;
    public string TokensLabel => $"{EstimatedTokens} ток.";
    public string GroupBadge => Metadata.GroupMode == PromptGroupMode.PickOne ? $"Один из: {Metadata.ExclusiveGroup}" : string.Empty;
    public string RuleWarning
    {
        get
        {
            var rules = new List<string>();
            if (Metadata.Requires.Count > 0)
                rules.Add($"Требует: {string.Join(", ", Metadata.Requires)}");
            if (Metadata.ConflictsWith.Count > 0)
                rules.Add($"Не сочетается с: {string.Join(", ", Metadata.ConflictsWith)}");
            return string.Join(" · ", rules);
        }
    }
    public bool HasRuleWarning => !string.IsNullOrWhiteSpace(RuleWarning);
    public bool HasGroupBadge => Metadata.GroupMode == PromptGroupMode.PickOne && !string.IsNullOrWhiteSpace(Metadata.ExclusiveGroup);
    public bool IsPickOne => HasGroupBadge;
    public bool IsNotPickOne => !IsPickOne;
    public string GroupName => Metadata.ExclusiveGroup ?? LogicalKey;
    public bool HasChildren => TreeNode.Children.Count > 0;
    public bool ContainsSearchMatch => TreeNode.DescendantsAndSelf().Any(node => _workspace.IsSearchMatch(node.LogicalKey));
    public bool HasLoadedChildren => _children is not null;
    public ObservableCollection<PromptNodeViewModel> LoadedChildren => _children ??= new ObservableCollection<PromptNodeViewModel>();
    public int Depth => TreeNode.Level - 1;
    public int ActiveCount => TreeNode.DescendantsAndSelf().Count(node => node.Item.IsEnabled);
    public int TotalCount => TreeNode.DescendantsAndSelf().Count();
    public bool IsBranchEnabled
    {
        get => ActiveCount == TotalCount;
        set => _ = _workspace.SetBranchEnabledAsync(this, value);
    }
    public string CountLabel => $"{ActiveCount} / {TotalCount}";
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value))
                _ = _workspace.ToggleNodeAsync(this, value);
        }
    }
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                OnPropertyChanged(nameof(ExpandGlyph));
                _workspace.OnExpansionChanged(this);
            }
        }
    }
    public string ExpandGlyph => IsExpanded ? "⌄" : "›";
    public bool IsSearchMatch
    {
        get => _isSearchMatch;
        set
        {
            if (SetProperty(ref _isSearchMatch, value))
            {
                OnPropertyChanged(nameof(RowBackground));
                OnPropertyChanged(nameof(ContainsSearchMatch));
            }
        }
    }
    public bool HasRecentChange
    {
        get => _hasRecentChange;
        private set
        {
            if (SetProperty(ref _hasRecentChange, value))
                OnPropertyChanged(nameof(RowBackground));
        }
    }
    public IBrush RowBackground => HasRecentChange
        ? new SolidColorBrush(Color.Parse("#294653"))
        : IsSearchMatch ? new SolidColorBrush(Color.Parse("#233944")) : new SolidColorBrush(Color.Parse("#13212B"));
    public IBrush CategoryTileBackground => ContainsSearchMatch
        ? new SolidColorBrush(Color.Parse("#233944"))
        : new SolidColorBrush(Color.Parse("#13212B"));
    public Avalonia.Thickness IndentMargin => new(Math.Clamp(Depth, 0, 6) * 18, 2, 2, 2);
    public ICommand ToggleExpandedCommand { get; }
    public ICommand ToggleEnabledCommand { get; }
    public ICommand ToggleBranchCommand { get; }
    public ICommand JumpCommand { get; }
    public ICommand EditCommand { get; }
    public bool IsContainer => Metadata.Role == PromptItemRole.Container || HasChildren;
    public PromptMetadata Metadata => _metadataProvider.GetMetadata(TreeNode.Item);
    public IReadOnlyList<string> Tags => Metadata.Tags;
    public void LoadChildren()
    {
        var desired = TreeNode.Children.Select(_workspace.GetNode).ToArray();
        ReconcileChildren(desired);
    }

    internal void UpdateTreeNode(PromptTreeNode treeNode)
    {
        TreeNode = treeNode;
        RefreshState();
    }

    internal void RefreshSearchHighlight()
    {
        OnPropertyChanged(nameof(ContainsSearchMatch));
        OnPropertyChanged(nameof(CategoryTileBackground));
    }

    internal void RefreshState()
    {
        _isEnabled = TreeNode.Item.IsEnabled;
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Icon));
        OnPropertyChanged(nameof(AccentColor));
        OnPropertyChanged(nameof(AccentBrush));
        OnPropertyChanged(nameof(CategoryTileBackground));
        OnPropertyChanged(nameof(Category));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(RoleBadge));
        OnPropertyChanged(nameof(EstimatedTokens));
        OnPropertyChanged(nameof(HasEstimatedTokens));
        OnPropertyChanged(nameof(TokensLabel));
        OnPropertyChanged(nameof(GroupBadge));
        OnPropertyChanged(nameof(RuleWarning));
        OnPropertyChanged(nameof(HasRuleWarning));
        OnPropertyChanged(nameof(HasGroupBadge));
        OnPropertyChanged(nameof(IsPickOne));
        OnPropertyChanged(nameof(IsNotPickOne));
        OnPropertyChanged(nameof(GroupName));
        OnPropertyChanged(nameof(HasChildren));
        OnPropertyChanged(nameof(ContainsSearchMatch));
        OnPropertyChanged(nameof(IndentMargin));
        OnPropertyChanged(nameof(Depth));
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(CountLabel));
        OnPropertyChanged(nameof(IsContainer));
        OnPropertyChanged(nameof(IsBranchEnabled));
        OnPropertyChanged(nameof(ExpandGlyph));
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(Tags));
        if (_children is not null)
            LoadChildren();
    }

    internal async Task ShowChangeAccentAsync()
    {
        _accentCancellation?.Cancel();
        _accentCancellation?.Dispose();
        _accentCancellation = new CancellationTokenSource();
        var cancellationToken = _accentCancellation.Token;
        HasRecentChange = true;
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1400), cancellationToken);
            HasRecentChange = false;
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal static string StripHeading(string value)
    {
        var title = value.TrimStart();
        var index = 0;
        while (index < title.Length && title[index] == '#')
            index++;
        return index > 0 ? title[index..].Trim() : value.Trim();
    }

    private void ReconcileChildren(IReadOnlyList<PromptNodeViewModel> desired)
    {
        var collection = LoadedChildren;
        for (var index = collection.Count - 1; index >= 0; index--)
        {
            if (!desired.Contains(collection[index]))
                collection.RemoveAt(index);
        }
        for (var index = 0; index < desired.Count; index++)
        {
            if (index < collection.Count && ReferenceEquals(collection[index], desired[index]))
                continue;
            var existing = collection.IndexOf(desired[index]);
            if (existing >= 0)
                collection.Move(existing, index);
            else
                collection.Insert(index, desired[index]);
        }
    }
}
