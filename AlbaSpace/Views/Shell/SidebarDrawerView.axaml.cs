using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Shell;

public partial class SidebarDrawerView : UserControl
{
    public SidebarDrawerView()
    {
        InitializeComponent();
    }

    private void ChatItem_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual v && v.FindAncestorOfType<Button>() is not null) return;
        if (sender is Border { DataContext: Models.Chat chat } &&
            DataContext is MainWindowViewModel vm)
        {
            _ = vm.OpenChatFromSidebarCommand.ExecuteAsync(chat);
        }
    }

    private async void ImportCharacterCard_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var path = await StoragePickerHelper.PickCharacterCardAsync(this);
        if (path is not null)
            await vm.ImportCharacterCardAsync(path);
    }
}
