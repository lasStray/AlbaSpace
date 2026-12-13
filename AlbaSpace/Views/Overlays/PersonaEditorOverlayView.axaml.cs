using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class PersonaEditorOverlayView : UserControl
{
    public PersonaEditorOverlayView()
    {
        InitializeComponent();
        DraggableResizableModalHelper.Attach(
            windowKey: "persona_editor",
            host: PersonaEditorBackdrop,
            modal: PersonaEditorWindow,
            defaultWidth: 760,
            defaultHeight: 580,
            minWidth: 560,
            minHeight: 420,
            headerDragHeight: 64);
    }

    private void Backdrop_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source == sender && DataContext is PersonaEditorViewModel vm && vm.IsOpen)
        {
            vm.CloseCommand.Execute(null);
            e.Handled = true;
        }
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
        if (DataContext is not PersonaEditorViewModel vm)
            return;

        var path = await StoragePickerHelper.PickImageAsync(this, "Выберите портрет персоны");
        if (path is not null)
            vm.SetAvatar(path);
    }
}
