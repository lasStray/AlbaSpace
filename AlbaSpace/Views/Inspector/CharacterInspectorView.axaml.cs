using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Inspector;

public partial class CharacterInspectorView : UserControl
{
    public CharacterInspectorView()
    {
        InitializeComponent();
    }

    private async void ImportCharacterCard_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var path = await StoragePickerHelper.PickCharacterCardAsync(this);
        if (path is not null)
            await vm.ImportCharacterCardAsync(path);
    }

    private async void PickCharacterAvatar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (DataContext is not MainWindowViewModel vm) return;
        var path = await StoragePickerHelper.PickImageAsync(this, "Выберите портрет персонажа");
        if (path is not null)
            await vm.SetCharacterAvatarAsync(path);
    }

    private async void PickUserAvatar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (DataContext is not MainWindowViewModel vm) return;
        var path = await StoragePickerHelper.PickImageAsync(this, "Выберите портрет пользователя");
        if (path is not null)
            await vm.SetUserAvatarAsync(path);
    }
}
