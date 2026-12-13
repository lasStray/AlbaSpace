using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AlbaSpace.Services;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class SettingsOverlayView : UserControl
{
    public SettingsOverlayView()
    {
        InitializeComponent();
        DraggableResizableModalHelper.Attach(
            windowKey: "settings",
            host: SettingsModal,
            modal: SettingsWindow,
            defaultWidth: 860,
            defaultHeight: 620,
            minWidth: 640,
            minHeight: 460,
            headerDragHeight: 64);
    }

    private void SettingsModal_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source == SettingsModal &&
            DataContext is MainWindowViewModel vm &&
            vm.IsSettingsOpen)
        {
            vm.IsSettingsOpen = false;
        }
    }

    private void ResetChatAppearance_Click(object? sender, RoutedEventArgs e) =>
        ChatAppearanceSettings.Instance.Reset();

    private async void PickBackgroundButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var path = await StoragePickerHelper.PickImageAsync(this, "Выберите фон приложения");
        if (path is not null)
            await vm.SetBackgroundImageAsync(path);
    }
}
