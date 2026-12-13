using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public sealed class PromptTreeNode
{
    internal PromptTreeNode(IPromptItem item, string logicalKey, int level)
    {
        Item = item;
        LogicalKey = logicalKey;
        Level = level;
    }

    public IPromptItem Item { get; }
    public string LogicalKey { get; }
    public int Level { get; }
    public PromptTreeNode? Parent { get; internal set; }
    public List<PromptTreeNode> Children { get; } = [];

    public IEnumerable<PromptTreeNode> DescendantsAndSelf()
    {
        yield return this;
        foreach (var child in Children)
        {
            foreach (var descendant in child.DescendantsAndSelf())
                yield return descendant;
        }
    }
}

public sealed class PromptHierarchy
{
    private static readonly Regex HeadingMarker = new(@"^\s*(#{1,6})\s*", RegexOptions.Compiled);

    private PromptHierarchy(List<PromptTreeNode> roots, List<PromptTreeNode> orderedNodes)
    {
        Roots = roots;
        OrderedNodes = orderedNodes;
    }

    public IReadOnlyList<PromptTreeNode> Roots { get; }
    public IReadOnlyList<PromptTreeNode> OrderedNodes { get; }

    public static PromptHierarchy Build(IEnumerable<IPromptItem> items, IPromptMetadataProvider metadataProvider)
    {
        var roots = new List<PromptTreeNode>();
        var orderedNodes = new List<PromptTreeNode>();
        var ancestors = new Stack<PromptTreeNode>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items.OrderBy(item => item.SortOrder).ThenBy(item => item.LogicalKey, StringComparer.OrdinalIgnoreCase))
        {
            var metadata = metadataProvider.GetMetadata(item);
            var logicalKey = string.IsNullOrWhiteSpace(metadata.LogicalKey) ? item.LogicalKey : metadata.LogicalKey.Trim();
            if (!keys.Add(logicalKey))
                throw new InvalidOperationException($"Логический ключ промпта «{logicalKey}» используется более одного раза.");

            var heading = HeadingMarker.Match(item.Name);
            var level = metadata.HierarchyLevel ?? (heading.Success ? heading.Groups[1].Length : 1);
            var node = new PromptTreeNode(item, logicalKey, level);
            while (ancestors.Count > 0 && ancestors.Peek().Level >= level)
                ancestors.Pop();

            if (ancestors.Count == 0)
                roots.Add(node);
            else
            {
                node.Parent = ancestors.Peek();
                node.Parent.Children.Add(node);
            }

            ancestors.Push(node);
            orderedNodes.Add(node);
        }

        return new PromptHierarchy(roots, orderedNodes);
    }

    public IReadOnlyList<IPromptItem> GetBranchItems(string logicalKey)
    {
        var root = OrderedNodes.FirstOrDefault(node => string.Equals(node.LogicalKey, logicalKey, StringComparison.OrdinalIgnoreCase));
        return root is null ? [] : root.DescendantsAndSelf().Select(node => node.Item).ToArray();
    }

    public IReadOnlyList<IPromptItem> MoveBranch(string logicalKey, int destinationIndex)
    {
        var rootIndex = OrderedNodes.ToList().FindIndex(node => string.Equals(node.LogicalKey, logicalKey, StringComparison.OrdinalIgnoreCase));
        if (rootIndex < 0)
            throw new KeyNotFoundException($"Блок промпта «{logicalKey}» не найден.");

        var branchNodes = OrderedNodes[rootIndex].DescendantsAndSelf().ToArray();
        var branchItems = branchNodes.Select(node => node.Item).ToArray();
        var flattened = OrderedNodes.Select(node => node.Item).ToList();
        var removeSet = new HashSet<IPromptItem>(branchItems);
        flattened.RemoveAll(removeSet.Contains);
        destinationIndex = Math.Clamp(destinationIndex, 0, flattened.Count);
        flattened.InsertRange(destinationIndex, branchItems);
        for (var index = 0; index < flattened.Count; index++)
            flattened[index].SortOrder = index;
        return flattened;
    }
}
