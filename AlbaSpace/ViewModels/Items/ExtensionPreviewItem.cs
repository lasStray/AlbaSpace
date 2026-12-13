using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.ViewModels;

public partial class ExtensionPreviewItem : ObservableObject
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;

    [ObservableProperty]
    private bool _isEnabled;
}
