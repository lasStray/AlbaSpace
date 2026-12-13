using Avalonia.Controls;
using Avalonia.Interactivity;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Sections;

public partial class GenerationSettingsSectionView : UserControl
{
    public GenerationSettingsSectionView()
    {
        InitializeComponent();
    }

    private async void ImportPromptPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var path = await StoragePickerHelper.PickJsonPresetAsync(this);
        if (path is not null)
            await vm.ImportPromptPresetAsync(path);
    }

    private async void ExportPromptPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var presetName = string.IsNullOrWhiteSpace(vm.GenerationPresetName)
            ? (vm.SelectedGenerationPreset?.Name ?? "preset")
            : vm.GenerationPresetName;
        var path = await StoragePickerHelper.SaveJsonPresetAsync(this, $"{presetName}.json");
        if (path is not null)
            await vm.ExportPromptPresetAsync(path);
    }
}
