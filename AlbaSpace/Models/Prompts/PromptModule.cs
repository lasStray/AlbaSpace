using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.Models;

public sealed class PromptModule : ObservableObject, IPromptItem
{
    private string _name = string.Empty;
    private string _content = string.Empty;
    private bool _isEnabled = true;
    private int _sortOrder;

    public int Id { get; set; }
    /// <summary>system / user / assistant.</summary>
    public string Role { get; set; } = "system";
    /// <summary>0 — в общем system-промпте, 1 — на глубине истории, 2 — перед историей отдельным сообщением.</summary>
    public int InjectionPosition { get; set; }
    public int InjectionDepth { get; set; }
    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string Content
    {
        get => _content;
        set
        {
            if (SetProperty(ref _content, value))
                OnPropertyChanged(nameof(EstimatedTokens));
        }
    }
    public bool IsEnabled { get => _isEnabled; set => SetProperty(ref _isEnabled, value); }
    public int SortOrder { get => _sortOrder; set => SetProperty(ref _sortOrder, value); }
    public string LogicalKey => $"module:{Id}";
    public int EstimatedTokens => string.IsNullOrEmpty(_content) ? 0 : (int)System.Math.Ceiling(_content.Length / 3.5);
}
