using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public sealed class PromptModuleWorkspaceDataSource : IPromptWorkspaceDataSource
{
    private static readonly Regex HierarchyLevelDirective = new(@"(\blevel\s*=\s*)\d+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private readonly ObservableCollection<PromptModule> _modules;
    private readonly IPromptMetadataProvider _metadataProvider;
    private readonly Func<IReadOnlyCollection<IPromptItem>, CancellationToken, Task> _saveAsync;

    public PromptModuleWorkspaceDataSource(
        ObservableCollection<PromptModule> modules,
        IPromptMetadataProvider metadataProvider,
        Func<IReadOnlyCollection<IPromptItem>, CancellationToken, Task> saveAsync)
    {
        _modules = modules;
        _metadataProvider = metadataProvider;
        _saveAsync = saveAsync;
    }

    public IReadOnlyList<IPromptItem> Items => _modules.Cast<IPromptItem>().ToArray();

    public Task<IReadOnlyCollection<string>> SearchTextAsync(string query, CancellationToken cancellationToken)
    {
        var snapshot = _modules.ToArray();
        return Task.Run<IReadOnlyCollection<string>>(() =>
        {
            var matches = new List<string>();
            foreach (var module in snapshot)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var cleanText = _metadataProvider.RemoveMetadata(module.Content);
                if (cleanText.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    var metadata = _metadataProvider.GetMetadata(module);
                    matches.Add(string.IsNullOrWhiteSpace(metadata.LogicalKey) ? module.LogicalKey : metadata.LogicalKey.Trim());
                }
            }
            return matches;
        }, cancellationToken);
    }

    public Task SaveAsync(IReadOnlyCollection<IPromptItem> items, CancellationToken cancellationToken) =>
        _saveAsync(items, cancellationToken);

    public async Task MoveToSectionAsync(string logicalKey, string sectionLogicalKey, CancellationToken cancellationToken)
    {
        var hierarchy = PromptHierarchy.Build(Items, _metadataProvider);
        var movingRoot = hierarchy.OrderedNodes.FirstOrDefault(node => string.Equals(node.LogicalKey, logicalKey, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Блок «{logicalKey}» не найден.");
        var target = hierarchy.Roots.FirstOrDefault(node => string.Equals(node.LogicalKey, sectionLogicalKey, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Секция «{sectionLogicalKey}» не найдена.");
        if (movingRoot.DescendantsAndSelf().Any(node => ReferenceEquals(node, target)))
            throw new InvalidOperationException("Нельзя переместить секцию внутрь самой себя.");
        var currentSection = movingRoot;
        while (currentSection.Parent is not null)
            currentSection = currentSection.Parent;
        if (ReferenceEquals(currentSection, target))
            return;
        if (target.Level >= 6)
            throw new InvalidOperationException("В выбранной секции достигнута максимальная глубина вложенности.");

        var branch = movingRoot.DescendantsAndSelf().ToArray();
        var branchItems = branch.Select(node => node.Item).ToArray();
        var oldNames = branchItems.ToDictionary(item => item, item => item.Name);
        var oldContents = branchItems.ToDictionary(item => item, item => item.Content);
        var oldOrders = hierarchy.OrderedNodes.ToDictionary(node => node.Item, node => node.Item.SortOrder);
        var ordered = hierarchy.OrderedNodes.Select(node => node.Item).ToList();
        var branchSet = branchItems.ToHashSet();
        ordered.RemoveAll(branchSet.Contains);
        var targetIndex = ordered.FindIndex(item => string.Equals(GetLogicalKey(item), target.LogicalKey, StringComparison.OrdinalIgnoreCase));
        var targetSubtree = target.DescendantsAndSelf().Select(node => node.Item).ToHashSet();
        var insertIndex = ordered.FindIndex(targetIndex + 1, item => !targetSubtree.Contains(item));
        if (insertIndex < 0)
            insertIndex = ordered.Count;

        var newRootLevel = target.Level + 1;
        foreach (var node in branch)
        {
            var item = node.Item;
            var relativeLevel = node.Level - movingRoot.Level;
            var level = Math.Clamp(newRootLevel + relativeLevel, 1, 6);
            item.Name = SetHeadingLevel(item.Name, level);
            item.Content = HierarchyLevelDirective.Replace(item.Content, match => $"{match.Groups[1].Value}{level}");
        }

        ordered.InsertRange(insertIndex, branchItems);
        for (var index = 0; index < ordered.Count; index++)
            ordered[index].SortOrder = index;

        try
        {
            await _saveAsync(ordered, cancellationToken);
        }
        catch
        {
            foreach (var item in branchItems)
            {
                item.Name = oldNames[item];
                item.Content = oldContents[item];
            }
            foreach (var pair in oldOrders)
                pair.Key.SortOrder = pair.Value;
            throw;
        }
    }

    private string GetLogicalKey(IPromptItem item)
    {
        var metadata = _metadataProvider.GetMetadata(item);
        return string.IsNullOrWhiteSpace(metadata.LogicalKey) ? item.LogicalKey : metadata.LogicalKey.Trim();
    }

    private static string SetHeadingLevel(string name, int level)
    {
        var title = name.TrimStart();
        var markerLength = title.TakeWhile(character => character == '#').Count();
        if (markerLength > 0)
            title = title[markerLength..].TrimStart();
        return $"{new string('#', level)} {title}";
    }
}
