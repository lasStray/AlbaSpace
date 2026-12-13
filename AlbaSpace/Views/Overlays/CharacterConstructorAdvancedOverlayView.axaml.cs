using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class CharacterConstructorAdvancedOverlayView : UserControl
{
    public CharacterConstructorAdvancedOverlayView()
    {
        InitializeComponent();
        DraggableResizableModalHelper.Attach(
            windowKey: "character_constructor_advanced",
            host: AdvancedBackdrop,
            modal: AdvancedWindow,
            defaultWidth: 820,
            defaultHeight: 660,
            minWidth: 580,
            minHeight: 440,
            headerDragHeight: 74);
    }

    private void Backdrop_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source == sender && DataContext is CharacterConstructorViewModel vm && vm.IsAdvancedOpen)
        {
            vm.IsAdvancedOpen = false;
            e.Handled = true;
        }
    }

    private async void AttachLorebook_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not CharacterConstructorViewModel vm)
            return;

        var path = await StoragePickerHelper.PickLorebookJsonAsync(this);
        if (path is not null)
            vm.AttachLorebookFile(path);
    }

    private async void ExportJson_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not CharacterConstructorViewModel vm)
            return;

        if (string.IsNullOrWhiteSpace(vm.Name))
        {
            vm.ValidationError = "Укажите название карточки на основной странице перед сохранением JSON.";
            return;
        }

        var path = await StoragePickerHelper.SaveJsonCardAsync(this, vm.GetSuggestedFileName());
        if (path is not null)
            vm.TryExportJsonToFile(path);
    }
}
