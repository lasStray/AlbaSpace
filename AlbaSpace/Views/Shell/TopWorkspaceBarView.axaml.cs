using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using AlbaSpace.ViewModels;

namespace AlbaSpace.Views.Shell;

public partial class TopWorkspaceBarView : UserControl
{
    public TopWorkspaceBarView()
    {
        InitializeComponent();
    }

    private void StartTab_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (DataContext is MainWindowViewModel vm)
        {
            if (vm.IsStartPageActive)
                vm.EnterWorkspaceCommand.Execute(null);
            else
                vm.OpenStartPageCommand.Execute(null);
        }
    }

    private void WorkspaceTab_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual v && v.FindAncestorOfType<Button>() is not null) return;
        if (sender is Border { DataContext: WorkspaceTab tab } &&
            DataContext is MainWindowViewModel vm)
        {
            _ = vm.SelectChatTabCommand.ExecuteAsync(tab);
        }
    }
}
