using System;
using System.Collections.Generic;
using System.Linq;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public static class PromptSnapshotService
{
    public static PromptConfigurationSnapshot Capture(IEnumerable<IPromptItem> items, IPromptMetadataProvider metadataProvider)
    {
        var states = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var metadata = metadataProvider.GetMetadata(item);
            var key = string.IsNullOrWhiteSpace(metadata.LogicalKey) ? item.LogicalKey : metadata.LogicalKey.Trim();
            if (!states.TryAdd(key, item.IsEnabled))
                throw new InvalidOperationException($"Логический ключ промпта «{key}» используется более одного раза.");
        }
        return new PromptConfigurationSnapshot { States = states };
    }

    public static PromptSnapshotApplyReport Apply(
        PromptConfigurationSnapshot snapshot,
        IEnumerable<IPromptItem> items,
        IPromptMetadataProvider metadataProvider,
        PromptStateManager stateManager)
    {
        var current = items.ToArray();
        var snapshotStates = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var state in snapshot.States)
        {
            if (!snapshotStates.TryAdd(state.Key, state.Value))
                throw new InvalidOperationException($"Слепок содержит повторяющийся логический ключ «{state.Key}».");
        }

        var currentKeys = current.Select(item =>
        {
            var metadata = metadataProvider.GetMetadata(item);
            return string.IsNullOrWhiteSpace(metadata.LogicalKey) ? item.LogicalKey : metadata.LogicalKey.Trim();
        }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matched = snapshotStates.Keys.Intersect(currentKeys, StringComparer.OrdinalIgnoreCase).OrderBy(key => key).ToArray();
        var added = currentKeys.Except(snapshotStates.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(key => key).ToArray();
        var stale = snapshotStates.Keys.Except(currentKeys, StringComparer.OrdinalIgnoreCase).OrderBy(key => key).ToArray();
        var desired = matched.ToDictionary(key => key, key => snapshotStates[key], StringComparer.OrdinalIgnoreCase);
        var changes = stateManager.ApplyDesiredStates(current, desired);
        return new PromptSnapshotApplyReport(matched, added, stale, changes);
    }
}
