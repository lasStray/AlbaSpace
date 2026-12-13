using Avalonia.Controls;
using Avalonia.Input;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class CharacterTopOverlayView : UserControl
{
    public CharacterTopOverlayView()
    {
        InitializeComponent();
        DraggableResizableModalHelper.Attach(
            windowKey: "character_top",
            host: CharacterTopBackdrop,
            modal: CharacterTopWindow,
            defaultWidth: 1020,
            defaultHeight: 590,
            minWidth: 560,
            minHeight: 440,
            headerDragHeight: 80);
    }

    private void OverlayBackdrop_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        OverlayNavigationHelper.HandleBackdropPointerPressed(this, sender, e);
}
