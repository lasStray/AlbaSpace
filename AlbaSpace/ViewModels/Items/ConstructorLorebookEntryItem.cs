using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.ViewModels;

public sealed partial class ConstructorLorebookEntryItem : ObservableObject
{
    [ObservableProperty]
    private string _comment = string.Empty;

    [ObservableProperty]
    private string _keys = string.Empty;

    [ObservableProperty]
    private string _content = string.Empty;

    [ObservableProperty]
    private bool _enabled = true;
}
