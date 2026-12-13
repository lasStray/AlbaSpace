using Avalonia.Controls;
using Avalonia.Input;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class StartupTranslationDialogView : UserControl
{
    public StartupTranslationDialogView()
    {
        InitializeComponent();
        DraggableResizableModalHelper.Attach(
            windowKey: "startup_translation_dialog",
            host: StartupTranslationBackdrop,
            modal: StartupTranslationWindow,
            defaultWidth: 580,
            defaultHeight: 410,
            minWidth: 440,
            minHeight: 300,
            headerDragHeight: 58);
    }

    private void OverlayBackdrop_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        OverlayNavigationHelper.HandleBackdropPointerPressed(this, sender, e);
}
