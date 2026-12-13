using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.ViewModels;

public sealed partial class ConstructorAlternateGreetingItem : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private int _index;

    [ObservableProperty]
    private string _content = string.Empty;

    public string Label => $"Альтернативное приветствие #{Index}";
}
