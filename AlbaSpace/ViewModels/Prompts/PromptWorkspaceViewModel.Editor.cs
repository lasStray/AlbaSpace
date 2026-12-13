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
    internal void OpenPromptEditor(PromptNodeViewModel node)
    {
        _editingItem = node.TreeNode.Item;
        var metadata = _metadataProvider.GetMetadata(_editingItem);
        EditorName = node.Name;
        EditorDescription = metadata.Description ?? string.Empty;
        EditorTags = string.Join(", ", metadata.Tags);
        EditorRequires = string.Join(", ", metadata.Requires);
        EditorConflicts = string.Join(", ", metadata.ConflictsWith);
        EditorGroup = metadata.ExclusiveGroup ?? string.Empty;
        EditorPromptContent = _metadataProvider.RemoveMetadata(_editingItem.Content);
        SelectedEditorRole = EditorRoleOptions.First(option => option.Role == metadata.Role);
        SelectedEditorGroupMode = EditorGroupModeOptions.First(option => option.Mode == metadata.GroupMode);

        if (_editingItem is PromptModule pm)
        {
            EditorInjectionRole = string.IsNullOrWhiteSpace(pm.Role) ? "system" : pm.Role.ToLowerInvariant();
            EditorInjectionPosition = Math.Clamp(pm.InjectionPosition, 0, 3);
            EditorInjectionDepth = Math.Clamp(pm.InjectionDepth, 0, 50);
        }
        else
        {
            EditorInjectionRole = "system";
            EditorInjectionPosition = 0;
            EditorInjectionDepth = 0;
        }
        SelectedEditorInjectionPosition = EditorInjectionPositionOptions.FirstOrDefault(o => o.Position == EditorInjectionPosition)
            ?? EditorInjectionPositionOptions[0];

        var path = new Stack<string>();
        for (var current = node.TreeNode; current is not null; current = current.Parent)
            path.Push(PromptNodeViewModel.StripHeading(current.Item.Name));
        EditorSectionPath = string.Join("  /  ", path);
        EditorError = string.Empty;
        OnPropertyChanged(nameof(HasEditorError));
        IsEditorOpen = true;
    }

    private async Task SavePromptEditorAsync()
    {
        if (_editingItem is null)
            return;
        if (string.IsNullOrWhiteSpace(EditorName))
        {
            SetEditorError("Добавьте название блока.");
            return;
        }
        if (IsEditorPickOne && string.IsNullOrWhiteSpace(EditorGroup))
        {
            SetEditorError("Для режима «Выбрать один вариант» укажите название группы.");
            return;
        }

        var originalName = _editingItem.Name;
        var originalContent = _editingItem.Content;
        var originalMetadata = _metadataProvider.GetMetadata(_editingItem);
        var originalRole = (_editingItem as PromptModule)?.Role;
        var originalPos = (_editingItem as PromptModule)?.InjectionPosition ?? 0;
        var originalDepth = (_editingItem as PromptModule)?.InjectionDepth ?? 0;

        PromptStateChangeReport? changeReport = null;
        IReadOnlyList<IPromptItem>? validationItems = null;
        try
        {
            IsSavingEditor = true;
            SetEditorError(string.Empty);
            _editingItem.Name = ReplaceHeadingTitle(originalName, EditorName.Trim());

            if (_editingItem is PromptModule pm)
            {
                pm.Role = string.IsNullOrWhiteSpace(EditorInjectionRole) ? "system" : EditorInjectionRole.Trim().ToLowerInvariant();
                pm.InjectionPosition = Math.Clamp(EditorInjectionPosition, 0, 3);
                pm.InjectionDepth = Math.Clamp(EditorInjectionDepth, 0, 50);
            }

            var updatedMetadata = new PromptMetadata
            {
                LogicalKey = originalMetadata.LogicalKey,
                Category = originalMetadata.Category,
                Icon = originalMetadata.Icon,
                AccentColor = originalMetadata.AccentColor,
                Description = string.IsNullOrWhiteSpace(EditorDescription) ? null : EditorDescription.Trim(),
                Tags = ParseEditorList(EditorTags),
                Role = SelectedEditorRole?.Role ?? PromptItemRole.Text,
                ExclusiveGroup = IsEditorPickOne ? EditorGroup.Trim() : null,
                GroupMode = SelectedEditorGroupMode?.Mode ?? PromptGroupMode.None,
                Requires = ParseEditorList(EditorRequires),
                ConflictsWith = ParseEditorList(EditorConflicts),
                SetValues = originalMetadata.SetValues,
                UnsetValues = originalMetadata.UnsetValues,
                HierarchyLevel = originalMetadata.HierarchyLevel
            };
            _editingItem.Content = _metadataProvider.UpdateMetadata(originalContent, updatedMetadata, EditorPromptContent);

            // Проверяем правила Requires / ConflictsWith / PickOne с помощью PromptStateManager:
            var allItems = _source.Items.ToList();
            var targetIdx = allItems.FindIndex(i => string.Equals(i.LogicalKey, _editingItem.LogicalKey, StringComparison.OrdinalIgnoreCase));
            if (targetIdx >= 0) allItems[targetIdx] = _editingItem;
            else allItems.Add(_editingItem);
            validationItems = allItems;

            changeReport = _stateManager.ApplyDesiredStates(allItems, new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            {
                [_editingItem.LogicalKey] = _editingItem.IsEnabled
            });

            var itemsToSave = allItems
                .Where(item => ReferenceEquals(item, _editingItem) ||
                               changeReport.Changes.Any(change => string.Equals(change.LogicalKey, item.LogicalKey, StringComparison.OrdinalIgnoreCase)))
                .ToArray();
            await _source.SaveAsync(itemsToSave, CancellationToken.None);
            RefreshItems();
            IsEditorOpen = false;
            _editingItem = null;
        }
        catch (Exception ex)
        {
            _editingItem.Name = originalName;
            _editingItem.Content = originalContent;
            if (_editingItem is PromptModule pm)
            {
                pm.Role = originalRole ?? "system";
                pm.InjectionPosition = originalPos;
                pm.InjectionDepth = originalDepth;
            }
            if (changeReport is not null)
                _stateManager.Rollback(changeReport, validationItems ?? _source.Items);
            else
                _stateManager.RestoreCommittedStates();
            RefreshItems();
            SetEditorError($"Ошибка сохранения / валидации правил: {ex.Message}");
        }
        finally
        {
            IsSavingEditor = false;
        }
    }

    private void ClosePromptEditor()
    {
        if (IsSavingEditor)
            return;
        IsEditorOpen = false;
        _editingItem = null;
        SetEditorError(string.Empty);
    }

    private void SetEditorError(string message)
    {
        if (SetProperty(ref _editorError, message, nameof(EditorError)))
            OnPropertyChanged(nameof(HasEditorError));
    }

    private static IReadOnlyList<string> ParseEditorList(string value) => value
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private static string ReplaceHeadingTitle(string originalName, string title)
    {
        var trimmed = originalName.TrimStart();
        var leadingWhitespace = originalName.Length - trimmed.Length;
        var headingLength = 0;
        while (headingLength < trimmed.Length && trimmed[headingLength] == '#')
            headingLength++;
        var hasHeadingSpace = headingLength > 0 && headingLength < trimmed.Length && char.IsWhiteSpace(trimmed[headingLength]);
        var prefixLength = leadingWhitespace + headingLength + (hasHeadingSpace ? 1 : 0);
        return originalName[..prefixLength] + title;
    }
    public PromptNodeViewModel? SelectedMoveTarget
    {
        get => _selectedMoveTarget;
        set => SetProperty(ref _selectedMoveTarget, value);
    }
    public PromptNodeViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (!SetProperty(ref _selectedNode, value) || value is null || !IsCategoryTray)
                return;
            var root = value.TreeNode;
            while (root.Parent is not null)
                root = root.Parent;
            SelectedCategory = GetOrCreate(root);
        }
    }
}
