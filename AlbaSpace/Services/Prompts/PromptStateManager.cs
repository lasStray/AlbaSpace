using System;
using System.Collections.Generic;
using System.Linq;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public sealed record PromptStateChange(string LogicalKey, bool WasEnabled, bool IsEnabled);
public sealed record PromptStateChangeReport(IReadOnlyList<PromptStateChange> Changes);

public sealed class PromptStateManager
{
    private readonly IPromptMetadataProvider _metadataProvider;
    private Dictionary<string, bool> _committedStates = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, IPromptItem> _committedItems = new(StringComparer.OrdinalIgnoreCase);

    public PromptStateManager(IPromptMetadataProvider metadataProvider) => _metadataProvider = metadataProvider;

    public void Initialize(IEnumerable<IPromptItem> items)
    {
        var indexed = Index(items);
        _committedStates = indexed.ToDictionary(pair => pair.Key, pair => pair.Value.Item.IsEnabled, StringComparer.OrdinalIgnoreCase);
        _committedItems = indexed.ToDictionary(pair => pair.Key, pair => pair.Value.Item, StringComparer.OrdinalIgnoreCase);
    }

    public void RestoreCommittedStates()
    {
        foreach (var pair in _committedItems)
        {
            if (_committedStates.TryGetValue(pair.Key, out var enabled))
                pair.Value.IsEnabled = enabled;
        }
    }

    public bool GetCommittedState(string logicalKey, bool fallback) =>
        _committedStates.TryGetValue(logicalKey, out var enabled) ? enabled : fallback;

    public void Rollback(PromptStateChangeReport report, IEnumerable<IPromptItem> items)
    {
        var indexed = Index(items);
        foreach (var change in report.Changes)
        {
            if (indexed.TryGetValue(change.LogicalKey, out var entry))
                entry.Item.IsEnabled = change.WasEnabled;
        }

        _committedStates = indexed.ToDictionary(pair => pair.Key, pair => pair.Value.Item.IsEnabled, StringComparer.OrdinalIgnoreCase);
        _committedItems = indexed.ToDictionary(pair => pair.Key, pair => pair.Value.Item, StringComparer.OrdinalIgnoreCase);
    }

    public PromptStateChangeReport ApplyDesiredStates(IEnumerable<IPromptItem> items, IReadOnlyDictionary<string, bool> requestedStates)
    {
        try
        {
            return ApplyDesiredStatesCore(items.ToArray(), requestedStates);
        }
        catch
        {
            foreach (var pair in _committedItems)
            {
                if (_committedStates.TryGetValue(pair.Key, out var enabled))
                    pair.Value.IsEnabled = enabled;
            }
            throw;
        }
    }

    private PromptStateChangeReport ApplyDesiredStatesCore(IPromptItem[] items, IReadOnlyDictionary<string, bool> requestedStates)
    {
        var indexed = Index(items);
        var initial = indexed.ToDictionary(
            pair => pair.Key,
            pair => _committedStates.TryGetValue(pair.Key, out var committed) ? committed : pair.Value.Item.IsEnabled,
            StringComparer.OrdinalIgnoreCase);
        var desired = new Dictionary<string, bool>(initial, StringComparer.OrdinalIgnoreCase);
        var actions = new Queue<(string Key, bool Enabled)>();

        foreach (var request in requestedStates)
        {
            if (!indexed.ContainsKey(request.Key))
                throw new KeyNotFoundException($"Блок промпта «{request.Key}» не найден.");
            actions.Enqueue((request.Key, request.Value));
        }

        var updateCount = 0;
        while (actions.Count > 0)
        {
            var (key, enabled) = actions.Dequeue();
            if (desired[key] == enabled)
                continue;

            desired[key] = enabled;
            if (++updateCount > Math.Max(32, indexed.Count * indexed.Count * 4))
                throw new InvalidOperationException("Правила включения промптов образуют противоречивый цикл.");

            var metadata = indexed[key].Metadata;
            if (enabled)
            {
                if (metadata.GroupMode == PromptGroupMode.PickOne && !string.IsNullOrWhiteSpace(metadata.ExclusiveGroup))
                {
                    foreach (var competitor in indexed.Where(pair => pair.Key != key
                        && pair.Value.Metadata.GroupMode == PromptGroupMode.PickOne
                        && string.Equals(pair.Value.Metadata.ExclusiveGroup, metadata.ExclusiveGroup, StringComparison.OrdinalIgnoreCase)))
                        actions.Enqueue((competitor.Key, false));
                }

                foreach (var requiredKey in metadata.Requires)
                {
                    EnsureKnownKey(indexed, key, requiredKey, "requires");
                    actions.Enqueue((requiredKey, true));
                }

                var conflicts = indexed.Where(pair => metadata.ConflictsWith.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)
                    || pair.Value.Metadata.ConflictsWith.Contains(key, StringComparer.OrdinalIgnoreCase));
                foreach (var conflict in conflicts)
                    actions.Enqueue((conflict.Key, false));
                foreach (var conflictKey in metadata.ConflictsWith)
                    EnsureKnownKey(indexed, key, conflictKey, "conflicts");
            }
            else
            {
                foreach (var dependent in indexed.Where(pair => desired[pair.Key]
                    && pair.Value.Metadata.Requires.Contains(key, StringComparer.OrdinalIgnoreCase)))
                    actions.Enqueue((dependent.Key, false));
            }
        }

        foreach (var request in requestedStates)
        {
            if (initial[request.Key] != request.Value && desired[request.Key] != request.Value)
                throw new InvalidOperationException($"Запрошенное состояние блока «{request.Key}» несовместимо с его правилами связей.");
        }

        ValidateFinalState(indexed, desired);
        var changes = indexed
            .Where(pair => initial[pair.Key] != desired[pair.Key])
            .Select(pair => new PromptStateChange(pair.Key, initial[pair.Key], desired[pair.Key]))
            .ToArray();

        foreach (var pair in indexed)
            pair.Value.Item.IsEnabled = desired[pair.Key];
        _committedStates = desired;
        _committedItems = indexed.ToDictionary(pair => pair.Key, pair => pair.Value.Item, StringComparer.OrdinalIgnoreCase);
        return new PromptStateChangeReport(changes);
    }

    public PromptStateChangeReport SetBranchEnabled(IEnumerable<IPromptItem> items, PromptHierarchy hierarchy, string logicalKey, bool enabled)
    {
        var root = hierarchy.OrderedNodes.FirstOrDefault(node => string.Equals(node.LogicalKey, logicalKey, StringComparison.OrdinalIgnoreCase));
        if (root is null)
            throw new KeyNotFoundException($"Ветка промпта «{logicalKey}» не найдена.");
        var desired = root.DescendantsAndSelf().ToDictionary(node => node.LogicalKey, _ => enabled, StringComparer.OrdinalIgnoreCase);
        return ApplyDesiredStates(items, desired);
    }

    private Dictionary<string, (IPromptItem Item, PromptMetadata Metadata)> Index(IEnumerable<IPromptItem> items)
    {
        var result = new Dictionary<string, (IPromptItem, PromptMetadata)>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var metadata = _metadataProvider.GetMetadata(item);
            var key = string.IsNullOrWhiteSpace(metadata.LogicalKey) ? item.LogicalKey : metadata.LogicalKey.Trim();
            if (!result.TryAdd(key, (item, metadata)))
                throw new InvalidOperationException($"Логический ключ промпта «{key}» используется более одного раза.");
        }
        return result;
    }

    private static void EnsureKnownKey(
        IReadOnlyDictionary<string, (IPromptItem Item, PromptMetadata Metadata)> indexed,
        string sourceKey,
        string referencedKey,
        string rule)
    {
        if (!indexed.ContainsKey(referencedKey))
            throw new InvalidOperationException($"Блок «{sourceKey}» ссылается в правиле {rule} на неизвестный ключ «{referencedKey}».");
    }

    private static void ValidateFinalState(
        IReadOnlyDictionary<string, (IPromptItem Item, PromptMetadata Metadata)> indexed,
        IReadOnlyDictionary<string, bool> states)
    {
        foreach (var pair in indexed.Where(pair => states[pair.Key]))
        {
            foreach (var required in pair.Value.Metadata.Requires)
            {
                EnsureKnownKey(indexed, pair.Key, required, "requires");
                if (!states[required])
                    throw new InvalidOperationException($"Нельзя включить «{pair.Key}»: обязательный блок «{required}» выключен.");
            }

            foreach (var conflict in pair.Value.Metadata.ConflictsWith)
            {
                EnsureKnownKey(indexed, pair.Key, conflict, "conflicts");
                if (states[conflict])
                    throw new InvalidOperationException($"Блоки «{pair.Key}» и «{conflict}» конфликтуют.");
            }
        }

        var duplicatePickGroups = indexed.Where(pair => states[pair.Key]
                && pair.Value.Metadata.GroupMode == PromptGroupMode.PickOne
                && !string.IsNullOrWhiteSpace(pair.Value.Metadata.ExclusiveGroup))
            .GroupBy(pair => pair.Value.Metadata.ExclusiveGroup!, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicatePickGroups is not null)
            throw new InvalidOperationException($"В группе «{duplicatePickGroups.Key}» включено больше одного блока.");
    }
}
