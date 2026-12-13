using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace AlbaSpace.Views.Helpers;

/// <summary>Общие диалоги выбора файлов (изображения, карточки персонажей, JSON-пресеты).</summary>
internal static class StoragePickerHelper
{
    public static Task<string?> PickImageAsync(Control owner, string title) =>
        PickSingleFileAsync(owner, title, "Изображения", "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp");

    public static Task<string?> PickCharacterCardAsync(Control owner) =>
        PickSingleFileAsync(owner, "Выберите PNG-карточку v2/v3 или JSON", "Карточки персонажей", "*.png", "*.json");

    public static Task<string?> PickJsonPresetAsync(Control owner) =>
        PickSingleFileAsync(owner, "Выберите JSON-пресет SillyTavern", "JSON", "*.json");

    public static async Task<string?> SaveJsonPresetAsync(Control owner, string suggestedFileName)
    {
        var storageProvider = TopLevel.GetTopLevel(owner)?.StorageProvider;
        if (storageProvider is null)
            return null;

        var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Экспорт пресета генерации SillyTavern",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "json",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("SillyTavern JSON пресет") { Patterns = new[] { "*.json" } }
            }
        });

        return file?.Path.LocalPath;
    }

    public static Task<string?> PickLorebookJsonAsync(Control owner) =>
        PickSingleFileAsync(owner, "Выберите JSON-файл лорбука", "Лорбуки JSON", "*.json");

    public static async Task<string?> SaveLorebookJsonAsync(Control owner, string suggestedFileName)
    {
        var storageProvider = TopLevel.GetTopLevel(owner)?.StorageProvider;
        if (storageProvider is null)
            return null;

        var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Экспортировать лорбук",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "json",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("JSON лорбука") { Patterns = new[] { "*.json" } }
            }
        });

        return file?.Path.LocalPath;
    }

    public static Task<string?> PickDataBankDocumentAsync(Control owner) =>
        PickSingleFileAsync(owner, "Выберите документ для Data-Bank", "Текстовые документы", "*.txt", "*.md", "*.json", "*.csv");

    public static async Task<string?> SaveJsonCardAsync(Control owner, string suggestedFileName)
    {
        var storageProvider = TopLevel.GetTopLevel(owner)?.StorageProvider;
        if (storageProvider is null)
            return null;

        var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить JSON-карточку персонажа",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "json",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("JSON-карточка персонажа") { Patterns = new[] { "*.json" } }
            }
        });

        return file?.Path.LocalPath;
    }

    public static async Task<string?> SaveChatJsonAsync(Control owner, string suggestedFileName)
    {
        var storageProvider = TopLevel.GetTopLevel(owner)?.StorageProvider;
        if (storageProvider is null)
            return null;

        var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить копию файла чата",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "json",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("JSON-файл чата") { Patterns = new[] { "*.json" } }
            }
        });

        return file?.Path.LocalPath;
    }

    public static async Task<string?> SaveScreenshotAsync(Control owner, string suggestedFileName)
    {
        var storageProvider = TopLevel.GetTopLevel(owner)?.StorageProvider;
        if (storageProvider is null)
            return null;

        var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить скриншот чата",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "png",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Изображение PNG") { Patterns = new[] { "*.png" } }
            }
        });

        return file?.Path.LocalPath;
    }

    private static async Task<string?> PickSingleFileAsync(
        Control owner,
        string title,
        string filterName,
        params string[] patterns)
    {
        var storageProvider = TopLevel.GetTopLevel(owner)?.StorageProvider;
        if (storageProvider is null)
            return null;

        var files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(filterName) { Patterns = patterns }
            }
        });

        return files.FirstOrDefault()?.Path.LocalPath;
    }
}
