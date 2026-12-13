using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AlbaSpace.Views.Shell;

public partial class NavigationRailView : UserControl
{
    public NavigationRailView()
    {
        InitializeComponent();
    }

    private void CloseApplicationButton_Click(object? sender, RoutedEventArgs e) =>
        (TopLevel.GetTopLevel(this) as Window)?.Close();
}
