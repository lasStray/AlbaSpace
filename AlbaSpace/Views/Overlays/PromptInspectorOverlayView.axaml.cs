using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Overlays;

public partial class PromptInspectorOverlayView : UserControl
{
    public PromptInspectorOverlayView()
    {
        InitializeComponent();
        DraggableResizableModalHelper.Attach(
            windowKey: "prompt_inspector",
            host: PromptInspectorBackdrop,
            modal: PromptInspectorWindow,
            defaultWidth: 1120,
            defaultHeight: 760,
            minWidth: 680,
            minHeight: 500,
            headerDragHeight: 68);
    }

    private void Backdrop_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source == sender && DataContext is PromptInspectorViewModel vm && vm.IsOpen)
        {
            vm.CloseCommand.Execute(null);
            e.Handled = true;
        }
    }

    private async void SimulatedInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is PromptInspectorViewModel vm)
        {
            e.Handled = true;
            await vm.RefreshAsync();
        }
    }

    private async void CopyRawJson_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not PromptInspectorViewModel vm || string.IsNullOrEmpty(vm.RawJson))
            return;

        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(vm.RawJson);
            vm.NotifyCopied("JSON запроса");
        }
    }

    private async void CopyPlainText_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not PromptInspectorViewModel vm || string.IsNullOrEmpty(vm.PlainTextTranscript))
            return;

        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(vm.PlainTextTranscript);
            vm.NotifyCopied("текст промпта");
        }
    }

    private async void CopySingleMessage_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: PromptInspectorMessageItem item } ||
            DataContext is not PromptInspectorViewModel vm)
            return;

        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(item.Content);
            vm.NotifyCopied($"сообщение #{item.OrderNumber} ({item.Role})");
        }
    }

    private async void CopySummarizerSystem_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not PromptInspectorViewModel vm || string.IsNullOrEmpty(vm.SummarizerSystemPrompt))
            return;

        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(vm.SummarizerSystemPrompt);
            vm.NotifyCopied("System-промпт саммаризатора");
        }
    }

    private async void CopySummarizerUser_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not PromptInspectorViewModel vm || string.IsNullOrEmpty(vm.SummarizerUserPrompt))
            return;

        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(vm.SummarizerUserPrompt);
            vm.NotifyCopied("User-промпт саммаризатора");
        }
    }
}
