using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.ViewModels;

// Плитка альтернативного приветствия в окне выбора.
public partial class AlternateGreetingTile : ObservableObject
{
    public int Index { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isExpanded;

    public void Toggle() => IsExpanded = !IsExpanded;
}
