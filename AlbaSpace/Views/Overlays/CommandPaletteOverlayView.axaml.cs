using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class CommandPaletteOverlayView : UserControl
{
    private MainWindowViewModel? _subscribedVm;

    public CommandPaletteOverlayView()
    {
        InitializeComponent();
        DraggableResizableModalHelper.Attach(
            windowKey: "command_palette",
            host: CommandPaletteModal,
            modal: CommandPaletteWindow,
            defaultWidth: 540,
            defaultHeight: 410,
            minWidth: 400,
            minHeight: 260,
            headerDragHeight: 64,
            defaultOffsetY: 96);
        CommandPaletteInput.AddHandler(KeyDownEvent, CommandPaletteInput_KeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => AttachViewModel();
    }

    private void AttachViewModel()
    {
        if (_subscribedVm is not null)
            _subscribedVm.PropertyChanged -= ViewModel_PropertyChanged;

        if (DataContext is MainWindowViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.IsCommandPaletteOpen) &&
            _subscribedVm?.IsCommandPaletteOpen == true)
        {
            Dispatcher.UIThread.Post(() =>
            {
                CommandPaletteInput.Focus();
                CommandPaletteInput.SelectAll();
            }, DispatcherPriority.Background);
        }
    }

    private void CommandPaletteInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainWindowViewModel vm)
        {
            e.Handled = true;
            if (vm.ExecuteTopPaletteItemCommand.CanExecute(null))
                _ = vm.ExecuteTopPaletteItemCommand.ExecuteAsync(null);
        }
    }

    private void CommandPaletteModal_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source == CommandPaletteModal &&
            DataContext is MainWindowViewModel vm &&
            vm.IsCommandPaletteOpen)
        {
            vm.IsCommandPaletteOpen = false;
        }
    }
}
