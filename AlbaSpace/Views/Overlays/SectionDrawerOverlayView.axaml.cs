using Avalonia.Controls;
using Avalonia.Input;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class SectionDrawerOverlayView : UserControl
{
    public SectionDrawerOverlayView()
    {
        InitializeComponent();

        DraggableResizableModalHelper.Attach(
            windowKey: "section_drawer",
            host: SectionPanel,
            modal: SectionDrawerWindow,
            defaultWidth: 1162,
            defaultHeight: 600,
            minWidth: 680,
            minHeight: 440,
            headerDragHeight: 64,
            defaultOffsetY: 56);

        DraggableResizableModalHelper.Attach(
            windowKey: "generation_settings",
            host: SectionPanel,
            modal: GenerationSettingsWindow,
            defaultWidth: 780,
            defaultHeight: 680,
            minWidth: 620,
            minHeight: 500,
            headerDragHeight: 76,
            gripStrokeHex: "#547181",
            gripHoverStrokeHex: "#9EDDE7");
    }

    private void SectionPanel_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source == SectionPanel &&
            DataContext is MainWindowViewModel vm &&
            vm.IsSectionPanelOpen)
        {
            vm.IsSectionPanelOpen = false;
        }
    }
}
