using Avalonia.Controls;
using Avalonia.Input;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class PromptEditorOverlayView : UserControl
{
    public PromptEditorOverlayView()
    {
        InitializeComponent();
        DraggableResizableModalHelper.Attach(
            windowKey: "prompt_editor",
            host: PromptEditorBackdrop,
            modal: PromptEditorWindow,
            defaultWidth: 1060,
            defaultHeight: 780,
            minWidth: 680,
            minHeight: 520,
            headerDragHeight: 96);
    }

    private void OverlayBackdrop_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        OverlayNavigationHelper.HandleBackdropPointerPressed(this, sender, e);
}
