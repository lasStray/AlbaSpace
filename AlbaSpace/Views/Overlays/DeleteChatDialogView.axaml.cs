using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class DeleteChatDialogView : UserControl
{
    public DeleteChatDialogView()
    {
        InitializeComponent();
        DraggableResizableModalHelper.Attach(
            windowKey: "delete_chat_dialog",
            host: DeleteChatBackdrop,
            modal: DeleteChatWindow,
            defaultWidth: 400,
            defaultHeight: 195,
            minWidth: 320,
            minHeight: 160,
            headerDragHeight: 54);
    }

    private void OverlayBackdrop_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        OverlayNavigationHelper.HandleBackdropPointerPressed(this, sender, e);

    private void CancelDeleteChat_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.CancelDeleteChatConfirmation();
    }

    private async void ConfirmDeleteChat_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            await vm.ConfirmDeleteChatAsync();
    }
}
