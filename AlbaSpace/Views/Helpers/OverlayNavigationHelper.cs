using Avalonia.Controls;
using Avalonia.Input;
using AlbaSpace.ViewModels;

namespace AlbaSpace.Views.Helpers;

/// <summary>Централизованное закрытие верхнего открытого модального окна по Esc или клику по фону.</summary>
internal static class OverlayNavigationHelper
{
    public static void HandleBackdropPointerPressed(Control owner, object? sender, PointerPressedEventArgs e)
    {
        if (e.Source == sender && owner.DataContext is MainWindowViewModel vm && CloseTopOverlay(vm))
            e.Handled = true;
    }

    public static bool CloseTopOverlay(MainWindowViewModel vm)
    {
        if (vm.PromptInspector.IsOpen)
        {
            vm.PromptInspector.CloseCommand.Execute(null);
            return true;
        }
        if (vm.IsDeleteConfirmationOpen)
        {
            vm.CancelDeleteChatConfirmation();
            return true;
        }
        if (vm.HasExpandedGreetingTile)
        {
            vm.ExpandedGreetingTile = null;
            return true;
        }
        if (vm.IsAlternateGreetingsOpen)
        {
            vm.IsAlternateGreetingsOpen = false;
            return true;
        }
        if (vm.IsCharacterTopOpen)
        {
            vm.IsCharacterTopOpen = false;
            return true;
        }
        if (vm.IsStartupTranslationPromptOpen && !vm.IsBusy)
        {
            vm.CancelPendingCharacterCardImportCommand.Execute(null);
            return true;
        }
        if (vm.PromptWorkspace.IsEditorOpen)
        {
            vm.PromptWorkspace.ClosePromptEditorCommand.Execute(null);
            return true;
        }
        if (vm.IsCommandPaletteOpen)
        {
            vm.IsCommandPaletteOpen = false;
            return true;
        }
        if (vm.PersonaEditor.IsOpen)
        {
            vm.PersonaEditor.CloseCommand.Execute(null);
            return true;
        }
        if (vm.CharacterConstructor.IsAdvancedOpen)
        {
            vm.CharacterConstructor.IsAdvancedOpen = false;
            return true;
        }
        if (vm.IsSectionPanelOpen)
        {
            vm.IsSectionPanelOpen = false;
            return true;
        }
        if (vm.IsSettingsOpen)
        {
            vm.IsSettingsOpen = false;
            return true;
        }
        return false;
    }
}
