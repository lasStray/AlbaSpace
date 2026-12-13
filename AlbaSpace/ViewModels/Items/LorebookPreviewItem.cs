using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.ViewModels;

public partial class LorebookPreviewItem : ObservableObject
{
    public string Icon { get; set; } = "📘";
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    [ObservableProperty]
    private bool _isEnabled;
}
