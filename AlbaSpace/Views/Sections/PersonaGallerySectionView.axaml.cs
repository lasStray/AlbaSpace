using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Sections;

public partial class PersonaGallerySectionView : UserControl
{
    public PersonaGallerySectionView()
    {
        InitializeComponent();
    }

    private void PersonaGalleryItem_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (sender is Border { DataContext: PersonaGalleryItem { IsAddCard: false } item } &&
            DataContext is MainWindowViewModel vm)
        {
            _ = vm.SelectPersonaItemAsync(item, closePanel: true);
        }
    }

    private void PersonaGalleryAction_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        e.Handled = true;

    private void PersonaGalleryAction_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: "active-persona", DataContext: PersonaGalleryItem item } &&
            DataContext is MainWindowViewModel vm)
        {
            _ = vm.SelectPersonaItemAsync(item, closePanel: false);
        }

        e.Handled = true;
    }

    private async void PickPersonaAvatar_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { DataContext: PersonaGalleryItem item } ||
            DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        var path = await StoragePickerHelper.PickImageAsync(this, $"Портрет персоны «{item.Name}»");
        if (path is not null)
            await vm.SetPersonaAvatarAsync(item, path);
    }
}
