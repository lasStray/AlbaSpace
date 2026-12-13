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
    public void RefreshItems()
    {
        var hierarchy = PromptHierarchy.Build(_source.Items, _metadataProvider);
        var currentKeys = hierarchy.OrderedNodes.Select(node => node.LogicalKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var removedKey in _nodes.Keys.Where(key => !currentKeys.Contains(key)).ToArray())
            _nodes.Remove(removedKey);

        Reconcile(RootSections, hierarchy.Roots.Select(GetOrCreate).ToArray());
        Reconcile(MoveTargets, hierarchy.Roots.Select(GetOrCreate).ToArray());
        if (SelectedCategory is null || !currentKeys.Contains(SelectedCategory.LogicalKey))
            SelectedCategory = RootSections.FirstOrDefault();
        RefreshVisibleNodes();
    }

    public async Task SetBranchEnabledAsync(PromptNodeViewModel node, bool enabled)
    {
        await ApplyStatesAsync(node.TreeNode.DescendantsAndSelf().ToDictionary(item => item.LogicalKey, _ => enabled, StringComparer.OrdinalIgnoreCase));
    }

    public async Task MoveSelectedAsync(PromptNodeViewModel node, PromptNodeViewModel? target)
    {
        if (target is null)
        {
            ErrorMessage = "Выберите целевую секцию.";
            return;
        }

        try
        {
            await _source.MoveToSectionAsync(node.LogicalKey, target.LogicalKey, CancellationToken.None);
            ErrorMessage = string.Empty;
            RefreshItems();
            var movedNode = PromptHierarchy.Build(_source.Items, _metadataProvider).OrderedNodes
                .FirstOrDefault(candidate => string.Equals(candidate.LogicalKey, node.LogicalKey, StringComparison.OrdinalIgnoreCase));
            if (movedNode is not null)
                JumpTo(GetOrCreate(movedNode));
        }
        catch (Exception exception)
        {
            ErrorMessage = $"Не удалось переместить блок: {exception.Message}";
        }
    }

    public void JumpTo(PromptNodeViewModel node)
    {
        if (ViewMode == PromptWorkspaceViewMode.CategoryTray)
        {
            var root = node.TreeNode;
            while (root.Parent is not null)
                root = root.Parent;
            SelectedCategory = GetOrCreate(root);
        }

        for (var parent = node.TreeNode.Parent; parent is not null; parent = parent.Parent)
            GetOrCreate(parent).IsExpanded = true;
        RefreshVisibleNodes();
        SelectedNode = GetOrCreate(node.TreeNode);
    }

    public void SelectNode(PromptNodeViewModel node)
    {
        SelectedNode = node;
    }

    public async Task SearchAsync()
    {
        var query = SearchText.Trim();
        if (string.IsNullOrEmpty(query))
        {
            _searchCancellation?.Cancel();
            _searchCancellation?.Dispose();
            _searchCancellation = null;
            IsSearching = false;
            _searchWasActive = false;
            _searchMatches.Clear();
            RestoreExpansionAfterSearch();
            foreach (var node in _nodes.Values)
                node.IsSearchMatch = false;
            foreach (var node in _nodes.Values)
                node.RefreshSearchHighlight();
            RefreshVisibleNodes();
            OnPropertyChanged(nameof(HasSearch));
            OnPropertyChanged(nameof(ResultSummary));
            return;
        }

        if (!_searchWasActive)
        {
            _searchWasActive = true;
            _expansionBeforeSearch.Clear();
            foreach (var node in _nodes.Values)
                _expansionBeforeSearch[node.LogicalKey] = node.IsExpanded;
        }

        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        _searchCancellation = new CancellationTokenSource();
        var cancellationToken = _searchCancellation.Token;
        IsSearching = false;

        try
        {
            var hierarchy = PromptHierarchy.Build(_source.Items, _metadataProvider);
            var metadataMatches = hierarchy.OrderedNodes
                .Where(node => MatchesMetadata(node, query))
                .Select(node => node.LogicalKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            IsSearching = SearchScope == PromptSearchScope.PromptText;
            OnPropertyChanged(nameof(SearchStatus));
            var textMatches = SearchScope == PromptSearchScope.PromptText
                ? await _source.SearchTextAsync(query, cancellationToken)
                : Array.Empty<string>();
            cancellationToken.ThrowIfCancellationRequested();
            var allMatches = metadataMatches;
            foreach (var key in textMatches)
                allMatches.Add(key);
            allMatches.IntersectWith(hierarchy.OrderedNodes.Select(node => node.LogicalKey));
            _searchMatches = allMatches;

            foreach (var node in _nodes.Values)
                node.IsSearchMatch = allMatches.Contains(node.LogicalKey);
            foreach (var node in _nodes.Values)
                node.RefreshSearchHighlight();

            foreach (var key in allMatches)
            {
                var match = hierarchy.OrderedNodes.FirstOrDefault(node =>
                    string.Equals(node.LogicalKey, key, StringComparison.OrdinalIgnoreCase));
                for (var parent = match?.Parent; parent is not null; parent = parent.Parent)
                {
                    var parentViewModel = GetOrCreate(parent);
                    if (!_expansionBeforeSearch.ContainsKey(parentViewModel.LogicalKey))
                        _expansionBeforeSearch[parentViewModel.LogicalKey] = parentViewModel.IsExpanded;
                    parentViewModel.IsExpanded = true;
                }
            }

            RefreshVisibleNodes();
            OnPropertyChanged(nameof(HasSearch));
            OnPropertyChanged(nameof(ResultSummary));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            ErrorMessage = $"Не удалось выполнить поиск: {exception.Message}";
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                IsSearching = false;
                OnPropertyChanged(nameof(SearchStatus));
            }
        }
    }

    internal void OnExpansionChanged(PromptNodeViewModel node)
    {
        if (node.IsExpanded)
            node.LoadChildren();
        RefreshVisibleNodes();
    }

    internal async Task ToggleNodeAsync(PromptNodeViewModel node, bool enabled)
    {
        await ApplyStatesAsync(new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            [node.LogicalKey] = enabled
        });
    }

    private async Task ApplyStatesAsync(IReadOnlyDictionary<string, bool> requested)
    {
        await _stateChangeGate.WaitAsync();
        PromptStateChangeReport? changeReport = null;
        try
        {
            ErrorMessage = string.Empty;
            changeReport = _stateManager.ApplyDesiredStates(_source.Items, requested);
            foreach (var node in _nodes.Values)
                node.RefreshState();
            foreach (var change in changeReport.Changes)
            {
                var node = _nodes.GetValueOrDefault(change.LogicalKey);
                node?.RefreshState();
                if (node is not null)
                    _ = node.ShowChangeAccentAsync();
            }

            if (changeReport.Changes.Count > 0)
            {
                var changedItems = _source.Items.Where(item => changeReport.Changes.Any(change =>
                    string.Equals(change.LogicalKey, GetLogicalKey(item), StringComparison.OrdinalIgnoreCase))).ToArray();
                await _source.SaveAsync(changedItems, CancellationToken.None);
            }
        }
        catch (Exception exception)
        {
            if (changeReport is not null)
                _stateManager.Rollback(changeReport, _source.Items);
            else
                _stateManager.RestoreCommittedStates();
            foreach (var node in _nodes.Values)
                node.RefreshState();
            ErrorMessage = $"Изменения не сохранены; состояние восстановлено. {exception.Message}";
        }
        finally
        {
            _stateChangeGate.Release();
        }

        RefreshVisibleNodes();
        OnPropertyChanged(nameof(ResultSummary));
    }

    private PromptNodeViewModel GetOrCreate(PromptTreeNode node)
    {
        if (!_nodes.TryGetValue(node.LogicalKey, out var viewModel))
        {
            viewModel = new PromptNodeViewModel(node, this, _metadataProvider);
            _nodes.Add(node.LogicalKey, viewModel);
        }
        else
        {
            viewModel.UpdateTreeNode(node);
        }
        viewModel.IsSearchMatch = IsSearchMatch(node.LogicalKey);

        return viewModel;
    }

    private void RefreshVisibleNodes()
    {
        var visible = new List<PromptNodeViewModel>();
        if (IsCategoryTray && SelectedCategory is not null)
        {
            SelectedCategory.LoadChildren();
            foreach (var child in SelectedCategory.LoadedChildren)
                AddVisible(child, visible);
        }
        else
        {
            foreach (var root in RootSections)
                AddVisible(root, visible);
        }

        if (HasSearch)
            visible = visible.Where(node => node.IsSearchMatch || HasMatchingDescendant(node)).ToList();
        Reconcile(VisibleNodes, visible);
        OnPropertyChanged(nameof(HasVisibleNodes));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(IsAccordion));
        OnPropertyChanged(nameof(IsCategoryTray));
        OnPropertyChanged(nameof(ResultSummary));
    }

    private void AddVisible(PromptNodeViewModel node, List<PromptNodeViewModel> output)
    {
        output.Add(node);
        if (!node.IsExpanded)
            return;
        node.LoadChildren();
        foreach (var child in node.LoadedChildren)
            AddVisible(child, output);
    }

    private bool HasMatchingDescendant(PromptNodeViewModel node) =>
        node.TreeNode.DescendantsAndSelf().Skip(1).Any(descendant => _searchMatches.Contains(descendant.LogicalKey));

    internal bool IsSearchMatch(string logicalKey) => _searchMatches.Contains(logicalKey);

    private bool MatchesMetadata(PromptTreeNode node, string query)
    {
        var item = node.Item;
        var metadata = _metadataProvider.GetMetadata(item);
        var categories = node;
        var categoryNames = new List<string> { metadata.Category ?? string.Empty };
        while (categories.Parent is not null)
        {
            categories = categories.Parent;
            categoryNames.Add(categories.Item.Name);
        }
        return item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || categoryNames.Any(category => category.Contains(query, StringComparison.OrdinalIgnoreCase))
            || metadata.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
            || metadata.Tags.Any(tag => tag.Contains(query, StringComparison.OrdinalIgnoreCase))
            || metadata.Role.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)
            || metadata.ExclusiveGroup?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
    }

    private void RestoreExpansionAfterSearch()
    {
        foreach (var pair in _expansionBeforeSearch)
        {
            if (_nodes.TryGetValue(pair.Key, out var node))
                node.IsExpanded = pair.Value;
        }
        _expansionBeforeSearch.Clear();
    }

    private string GetLogicalKey(IPromptItem item)
    {
        var metadata = _metadataProvider.GetMetadata(item);
        return string.IsNullOrWhiteSpace(metadata.LogicalKey) ? item.LogicalKey : metadata.LogicalKey.Trim();
    }

    private static void Reconcile(ObservableCollection<PromptNodeViewModel> collection, IReadOnlyList<PromptNodeViewModel> desired)
    {
        for (var index = collection.Count - 1; index >= 0; index--)
        {
            if (!desired.Contains(collection[index]))
                collection.RemoveAt(index);
        }

        for (var index = 0; index < desired.Count; index++)
        {
            if (index < collection.Count && ReferenceEquals(collection[index], desired[index]))
                continue;
            var existingIndex = collection.IndexOf(desired[index]);
            if (existingIndex >= 0)
                collection.Move(existingIndex, index);
            else
                collection.Insert(index, desired[index]);
        }

        while (collection.Count > desired.Count)
            collection.RemoveAt(collection.Count - 1);
    }
}
