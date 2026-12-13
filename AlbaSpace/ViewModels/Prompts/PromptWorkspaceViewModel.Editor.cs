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
        try
        {
            IsSavingEditor = true;
            SetEditorError(string.Empty);
            _editingItem.Name = ReplaceHeadingTitle(originalName, EditorName.Trim());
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
            await _source.SaveAsync([_editingItem], CancellationToken.None);
            RefreshItems();
            IsEditorOpen = false;
            _editingItem = null;
        }
        catch (Exception ex)
        {
            _editingItem.Name = originalName;
            _editingItem.Content = originalContent;
            RefreshItems();
            SetEditorError($"Не удалось сохранить промпт: {ex.Message}");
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
