using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Sections;

public partial class LorebookSectionView : UserControl
{
    public LorebookSectionView() => InitializeComponent();

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not LorebookWorkspaceViewModel workspace) return;
        var path = await StoragePickerHelper.PickLorebookJsonAsync(this);
        if (path is not null) await workspace.ImportAsync(path);
    }

    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not LorebookWorkspaceViewModel workspace || workspace.SelectedLorebook is null) return;
        var fileName = string.Concat(workspace.SelectedLorebook.Name.Split(Path.GetInvalidFileNameChars()));
        var path = await StoragePickerHelper.SaveLorebookJsonAsync(this, $"{fileName}.json");
        if (path is not null) await workspace.ExportAsync(path);
    }

    private void CreateLorebook_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string type } && DataContext is LorebookWorkspaceViewModel workspace)
            workspace.AddLorebookCommand.Execute(type);
    }
}
