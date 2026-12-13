using Avalonia.Controls;
using Avalonia.Input;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class AlternateGreetingsOverlayView : UserControl
{
    public AlternateGreetingsOverlayView()
    {
        InitializeComponent();
        DraggableResizableModalHelper.Attach(
            windowKey: "alternate_greetings",
            host: AlternateGreetingsBackdrop,
            modal: AlternateGreetingsWindow,
            defaultWidth: 760,
            defaultHeight: 620,
            minWidth: 540,
            minHeight: 400,
            headerDragHeight: 76);
    }

    private void OverlayBackdrop_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        OverlayNavigationHelper.HandleBackdropPointerPressed(this, sender, e);
}
