using Avalonia.Controls;
using Avalonia.Interactivity;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Sections;

public partial class MemoryBlockSectionView : UserControl
{
    public MemoryBlockSectionView()
    {
        InitializeComponent();
    }

    private async void ImportDataBankFile_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MemoryWorkspaceViewModel vm)
            return;

        var path = await StoragePickerHelper.PickDataBankDocumentAsync(this);
        if (path is not null)
            await vm.ImportDataBankFileAsync(path);
    }
}
