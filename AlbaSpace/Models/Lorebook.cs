using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.Models;

public static class LorebookTypes
{
    public const string Character = "Лор персонажа";
    public const string World = "Лор мира";
    public const string Auxiliary = "Вспомогательные лорбуки";
    public const string Technical = "Технические лорбуки";
    public static IReadOnlyList<string> All { get; } = [Character, World, Auxiliary, Technical];
}

public sealed partial class Lorebook : ObservableObject
{
    public int Id { get; set; }

    [ObservableProperty] private string _name = "Новый лорбук";
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private bool _isEnabled = true;
    [ObservableProperty] private bool _isGlobal = true;
    [ObservableProperty] private string _type = LorebookTypes.World;
    [ObservableProperty] private string _runtimeStatus = "Ожидает проверки";
    [ObservableProperty] private int _scanDepth = 4;
    [ObservableProperty] private int _tokenBudget = 512;
    [ObservableProperty] private bool _recursiveScanning;
    [ObservableProperty] private int _maxRecursionSteps = 2;

    public List<string> BoundCharacterNames { get; } = new();
    public string BoundCharacterName
    {
        get => BoundCharacterNames.FirstOrDefault() ?? string.Empty;
        set => SetBoundCharacterNames(string.IsNullOrWhiteSpace(value) ? Array.Empty<string>() : [value]);
    }

    public string ScopeLabel => Type == LorebookTypes.Character
        ? BoundCharacterNames.Count == 0 ? "Лор персонажа · персонажи не выбраны" : $"Лор персонажа · {string.Join(", ", BoundCharacterNames)}"
        : Type;
    public bool IsCharacterLorebook => Type == LorebookTypes.Character;

    public void SetBoundCharacterNames(IEnumerable<string> names)
    {
        var normalizedNames = names.Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        BoundCharacterNames.Clear();
        BoundCharacterNames.AddRange(normalizedNames);
        OnPropertyChanged(nameof(BoundCharacterName));
        OnPropertyChanged(nameof(ScopeLabel));
    }

    partial void OnIsGlobalChanged(bool value) => OnPropertyChanged(nameof(ScopeLabel));
    partial void OnTypeChanged(string value)
    {
        IsGlobal = value != LorebookTypes.Character;
        OnPropertyChanged(nameof(IsCharacterLorebook));
        OnPropertyChanged(nameof(ScopeLabel));
    }

    public ObservableCollection<LorebookEntry> Entries { get; } = new();
}

public sealed partial class LorebookEntry : ObservableObject
{
    [ObservableProperty] private int _id;
    [ObservableProperty] private string _comment = string.Empty;
    [ObservableProperty] private string _keys = string.Empty;
    [ObservableProperty] private string _secondaryKeys = string.Empty;
    [ObservableProperty] private string _content = string.Empty;
    [ObservableProperty] private bool _enabled = true;
    [ObservableProperty] private bool _constant;
    [ObservableProperty] private bool _selective;
    [ObservableProperty] private int _selectiveLogic;
    [ObservableProperty] private bool _caseSensitive;
    [ObservableProperty] private bool _wholeWords;
    [ObservableProperty] private bool _useProbability;
    [ObservableProperty] private int _insertionOrder;
    [ObservableProperty] private int _probability = 100;
    [ObservableProperty] private string _position = "before_char";
    [ObservableProperty] private int _depth = 4;

    public string DisplayName => !string.IsNullOrWhiteSpace(Comment)
        ? Comment
        : !string.IsNullOrWhiteSpace(Keys)
            ? Keys
            : "Новая запись";

    partial void OnCommentChanged(string value) => OnPropertyChanged(nameof(DisplayName));
    partial void OnKeysChanged(string value) => OnPropertyChanged(nameof(DisplayName));
}
