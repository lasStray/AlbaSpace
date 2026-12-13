using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Sections;

public partial class CharacterConstructorSectionView : UserControl
{
    public CharacterConstructorSectionView()
    {
        InitializeComponent();
    }

    private async void PickAvatar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        e.Handled = true;
        await PickAvatarAsync();
    }

    private async void PickAvatarButton_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await PickAvatarAsync();
    }

    private void StopPointerPropagation(object? sender, PointerPressedEventArgs e) =>
        e.Handled = true;

    private async Task PickAvatarAsync()
    {
        if (DataContext is not CharacterConstructorViewModel vm)
            return;

        var path = await StoragePickerHelper.PickImageAsync(this, "Выберите аватар персонажа");
        if (path is not null)
            vm.SetAvatar(path);
    }
}
