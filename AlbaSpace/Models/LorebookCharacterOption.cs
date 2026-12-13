using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.Models;

public sealed partial class LorebookCharacterOption : ObservableObject
{
    public string Name { get; }

    [ObservableProperty]
    private bool _isSelected;

    public LorebookCharacterOption(string name, bool isSelected = false)
    {
        Name = name;
        _isSelected = isSelected;
    }
}
