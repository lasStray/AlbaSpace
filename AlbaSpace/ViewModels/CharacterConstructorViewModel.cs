using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AlbaSpace.Models;
using AlbaSpace.Services;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

public sealed partial class CharacterConstructorViewModel : ObservableObject
{
    private readonly Func<CharacterCardData, string, Task> _onCharacterCreatedAsync;
    private readonly Func<string, CharacterCardData, string, Task> _onCharacterUpdatedAsync;
    private readonly Action<string?> _onCloseRequested;
    private readonly Action<string> _onNotify;
    private readonly Action _onModeChanged;

    private string? _editingOriginalName;
    private string? _editingSourceJsonPath;
    private string? _returnSectionAfterClose;
    private string _preservedPersonality = string.Empty;
    private string _preservedCreatorNotes = string.Empty;

    [ObservableProperty]
    private bool _isEditMode;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private string _firstMessage = string.Empty;

    [ObservableProperty]
    private string _scenario = string.Empty;

    [ObservableProperty]
    private string _systemPrompt = string.Empty;

    [ObservableProperty]
    private string _postHistoryInstructions = string.Empty;

    [ObservableProperty]
    private string _exampleDialogue = string.Empty;

    [ObservableProperty]
    private string _lorebookName = string.Empty;

    [ObservableProperty]
    private string _attachedLorebookFileName = string.Empty;

    [ObservableProperty]
    private string _attachedLorebookSummary = string.Empty;

    private string? _attachedLorebookRawJson;

    [ObservableProperty]
    private string _avatarPath = string.Empty;

    [ObservableProperty]
    private Bitmap? _avatarBitmap;

    [ObservableProperty]
    private bool _isFirstMessageExpanded = true;

    [ObservableProperty]
    private bool _isScenarioExpanded;

    [ObservableProperty]
    private bool _isAdvancedOpen;

    [ObservableProperty]
    private bool _isCreating;

    [ObservableProperty]
    private string _validationError = string.Empty;

    [ObservableProperty]
    private string _lorebookError = string.Empty;

    public ObservableCollection<ConstructorAlternateGreetingItem> AlternateGreetings { get; } = new();
    public ObservableCollection<ConstructorLorebookEntryItem> LorebookEntries { get; } = new();

    public CharacterConstructorViewModel(
        Func<CharacterCardData, string, Task> onCharacterCreatedAsync,
        Func<string, CharacterCardData, string, Task> onCharacterUpdatedAsync,
        Action<string?> onCloseRequested,
        Action<string> onNotify,
        Action onModeChanged)
    {
        _onCharacterCreatedAsync = onCharacterCreatedAsync;
        _onCharacterUpdatedAsync = onCharacterUpdatedAsync;
        _onCloseRequested = onCloseRequested;
        _onNotify = onNotify;
        _onModeChanged = onModeChanged;

        AlternateGreetings.CollectionChanged += (_, _) =>
        {
            RenumberAlternateGreetings();
            OnPropertyChanged(nameof(HasAlternateGreetings));
            OnPropertyChanged(nameof(FirstMessageSectionSummary));
        };

        LorebookEntries.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasLorebookEntries));
            NotifyAdvancedSummaryChanged();
        };
    }

    public bool HasAvatar => AvatarBitmap is not null;
    public bool HasAlternateGreetings => AlternateGreetings.Count > 0;
    public bool HasLorebookEntries => LorebookEntries.Count > 0;
    public bool HasAttachedLorebookFile => !string.IsNullOrWhiteSpace(_attachedLorebookRawJson);
    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationError);
    public bool HasLorebookError => !string.IsNullOrWhiteSpace(LorebookError);
    public string PrimaryActionLabel => IsEditMode ? "Сохранить изменения" : "Создать персонажа!";

    public string Initials
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Name))
            {
                foreach (var ch in Name.Trim())
                {
                    if (char.IsLetterOrDigit(ch))
                        return char.ToUpperInvariant(ch).ToString();
                }
            }

            return "?";
        }
    }

    public string DescriptionTokensLabel => FormatTokens(Description);

    public string FirstMessageSectionSummary
    {
        get
        {
            var filledAlternates = AlternateGreetings.Count(item => !string.IsNullOrWhiteSpace(item.Content));
            var baseText = string.IsNullOrWhiteSpace(FirstMessage) ? "Не заполнено" : FormatTokens(FirstMessage);
            return filledAlternates > 0 ? $"{baseText} · +{filledAlternates} альт." : baseText;
        }
    }

    public string ScenarioSectionSummary =>
        string.IsNullOrWhiteSpace(Scenario) ? "Не заполнено" : FormatTokens(Scenario);

    public int FilledAdvancedCount
    {
        get
        {
            var count = 0;
            if (!string.IsNullOrWhiteSpace(SystemPrompt) || !string.IsNullOrWhiteSpace(PostHistoryInstructions))
                count++;
            if (!string.IsNullOrWhiteSpace(ExampleDialogue))
                count++;
            if (HasAttachedLorebookFile ||
                !string.IsNullOrWhiteSpace(LorebookName) ||
                LorebookEntries.Any(e => !string.IsNullOrWhiteSpace(e.Keys) || !string.IsNullOrWhiteSpace(e.Content)))
                count++;
            return count;
        }
    }

    public string AdvancedButtonLabel =>
        FilledAdvancedCount > 0 ? $"Расширенные настройки ({FilledAdvancedCount})" : "Расширенные настройки";

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(Initials));
        if (!string.IsNullOrWhiteSpace(value) && HasValidationError)
            ValidationError = string.Empty;
    }

    partial void OnDescriptionChanged(string value) => OnPropertyChanged(nameof(DescriptionTokensLabel));
    partial void OnFirstMessageChanged(string value) => OnPropertyChanged(nameof(FirstMessageSectionSummary));
    partial void OnScenarioChanged(string value) => OnPropertyChanged(nameof(ScenarioSectionSummary));
    partial void OnSystemPromptChanged(string value) => NotifyAdvancedSummaryChanged();
    partial void OnPostHistoryInstructionsChanged(string value) => NotifyAdvancedSummaryChanged();
    partial void OnExampleDialogueChanged(string value) => NotifyAdvancedSummaryChanged();
    partial void OnLorebookNameChanged(string value) => NotifyAdvancedSummaryChanged();
    partial void OnAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasAvatar));
    partial void OnValidationErrorChanged(string value) => OnPropertyChanged(nameof(HasValidationError));
    partial void OnLorebookErrorChanged(string value) => OnPropertyChanged(nameof(HasLorebookError));
    partial void OnIsEditModeChanged(bool value)
    {
        OnPropertyChanged(nameof(PrimaryActionLabel));
        _onModeChanged();
    }

    public void BeginCreate()
    {
        ClearEditingContext();
        ResetForm();
        IsAdvancedOpen = false;
    }

    public void LoadCharacterForEdit(Chat chat, System.Collections.Generic.IReadOnlyList<string> alternateGreetings, string? returnSection)
    {
        ResetForm();
        _editingOriginalName = string.IsNullOrWhiteSpace(chat.CharacterName) ? chat.Title.Trim() : chat.CharacterName.Trim();
        _editingSourceJsonPath = CharacterCardExporter.FindLatestCardPathByName(_editingOriginalName);
        _returnSectionAfterClose = returnSection;

        var sections = CharacterCardExporter.ParseStructuredDescription(chat.CharacterDescription);
        Name = _editingOriginalName;
        Description = sections.GetValueOrDefault("Описание", string.Empty);
        Scenario = sections.GetValueOrDefault("Сценарий", string.Empty);
        ExampleDialogue = sections.GetValueOrDefault("Примеры диалога", string.Empty);
        SystemPrompt = sections.GetValueOrDefault("Инструкция персонажа", string.Empty);
        PostHistoryInstructions = sections.GetValueOrDefault("Инструкции после истории", string.Empty);
        _preservedPersonality = sections.GetValueOrDefault("Характер", string.Empty);
        _preservedCreatorNotes = sections.GetValueOrDefault("Заметки автора", string.Empty);
        FirstMessage = chat.FirstMessage ?? string.Empty;

        foreach (var greeting in alternateGreetings)
        {
            var item = new ConstructorAlternateGreetingItem
            {
                Index = AlternateGreetings.Count + 2,
                Content = greeting
            };
            item.PropertyChanged += AlternateGreeting_PropertyChanged;
            AlternateGreetings.Add(item);
        }

        if (!string.IsNullOrWhiteSpace(chat.AvatarPath) && File.Exists(chat.AvatarPath))
        {
            // Загружаем отдельный экземпляр Bitmap, чтобы очистка или закрытие формы не затронули галерею.
            var previewBitmap = LocalMediaStorageService.TryLoadBitmap(chat.AvatarPath);
            if (previewBitmap is not null)
            {
                AvatarPath = chat.AvatarPath;
                AvatarBitmap = previewBitmap;
            }
        }

        var embeddedBook = CharacterCardExporter.TryExtractCharacterBook(_editingSourceJsonPath);
        if (embeddedBook is { } book)
        {
            _attachedLorebookRawJson = book.NormalizedJson;
            LorebookName = book.DetectedName;
            AttachedLorebookFileName = Path.GetFileName(_editingSourceJsonPath!);
            AttachedLorebookSummary = $"Встроенный лорбук · записей: {book.EntryCount}";
            OnPropertyChanged(nameof(HasAttachedLorebookFile));
            NotifyAdvancedSummaryChanged();
        }

        IsFirstMessageExpanded = true;
        IsScenarioExpanded = !string.IsNullOrWhiteSpace(Scenario);
        IsAdvancedOpen = false;
        IsEditMode = true;
    }

    private void ClearEditingContext()
    {
        _editingOriginalName = null;
        _editingSourceJsonPath = null;
        _returnSectionAfterClose = null;
        _preservedPersonality = string.Empty;
        _preservedCreatorNotes = string.Empty;
        IsEditMode = false;
    }

    [RelayCommand]
    private void ToggleFirstMessageExpanded() => IsFirstMessageExpanded = !IsFirstMessageExpanded;

    [RelayCommand]
    private void ToggleScenarioExpanded() => IsScenarioExpanded = !IsScenarioExpanded;

    [RelayCommand]
    private void OpenAdvanced() => IsAdvancedOpen = true;

    [RelayCommand]
    private void CloseAdvanced() => IsAdvancedOpen = false;

    [RelayCommand]
    private void Close()
    {
        var returnSection = _returnSectionAfterClose;
        var wasEdit = IsEditMode;
        IsAdvancedOpen = false;
        if (wasEdit)
        {
            ClearEditingContext();
            ResetForm();
        }
        _onCloseRequested(returnSection);
    }

    [RelayCommand]
    private void AddAlternateGreeting()
    {
        var item = new ConstructorAlternateGreetingItem { Index = AlternateGreetings.Count + 2 };
        item.PropertyChanged += AlternateGreeting_PropertyChanged;
        AlternateGreetings.Add(item);
        IsFirstMessageExpanded = true;
    }

    [RelayCommand]
    private void RemoveAlternateGreeting(ConstructorAlternateGreetingItem? item)
    {
        if (item is null)
            return;

        item.PropertyChanged -= AlternateGreeting_PropertyChanged;
        AlternateGreetings.Remove(item);
    }

    [RelayCommand]
    private void AddLorebookEntry()
    {
        var entry = new ConstructorLorebookEntryItem();
        entry.PropertyChanged += LorebookEntry_PropertyChanged;
        LorebookEntries.Add(entry);
    }

    [RelayCommand]
    private void RemoveLorebookEntry(ConstructorLorebookEntryItem? entry)
    {
        if (entry is null)
            return;

        entry.PropertyChanged -= LorebookEntry_PropertyChanged;
        LorebookEntries.Remove(entry);
    }

    [RelayCommand]
    private void ClearAttachedLorebook()
    {
        _attachedLorebookRawJson = null;
        AttachedLorebookFileName = string.Empty;
        AttachedLorebookSummary = string.Empty;
        LorebookError = string.Empty;
        OnPropertyChanged(nameof(HasAttachedLorebookFile));
        NotifyAdvancedSummaryChanged();
    }

    public void SetAvatar(string path)
    {
        try
        {
            var bitmap = LocalMediaStorageService.TryLoadBitmap(path)
                ?? throw new InvalidDataException("Не удалось открыть выбранное изображение.");

            var previous = AvatarBitmap;
            AvatarPath = path;
            AvatarBitmap = bitmap;
            previous?.Dispose();
            ValidationError = string.Empty;
        }
        catch (Exception ex)
        {
            ValidationError = $"Ошибка загрузки аватара: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ClearAvatar()
    {
        var previous = AvatarBitmap;
        AvatarPath = string.Empty;
        AvatarBitmap = null;
        previous?.Dispose();
    }

    public void AttachLorebookFile(string filePath)
    {
        try
        {
            var (normalizedJson, detectedName, entryCount) = CharacterCardExporter.ParseLorebookFile(filePath);
            _attachedLorebookRawJson = normalizedJson;
            AttachedLorebookFileName = Path.GetFileName(filePath);
            AttachedLorebookSummary = $"Валидный JSON · записей: {entryCount}";
            if (string.IsNullOrWhiteSpace(LorebookName) && !string.IsNullOrWhiteSpace(detectedName))
                LorebookName = detectedName;
            LorebookError = string.Empty;
            OnPropertyChanged(nameof(HasAttachedLorebookFile));
            NotifyAdvancedSummaryChanged();
        }
        catch (Exception ex)
        {
            LorebookError = ex.Message;
        }
    }

    public string GetSuggestedFileName() => $"{CharacterCardExporter.BuildSafeFileName(Name)}.json";

    public bool TryExportJsonToFile(string filePath)
    {
        try
        {
            var json = CharacterCardExporter.SerializeToV2Json(BuildDraft(), AvatarPath);
            CharacterCardExporter.WriteJsonToFile(filePath, json);
            ValidationError = string.Empty;
            _onNotify($"JSON-карточка сохранена: {Path.GetFileName(filePath)}");
            return true;
        }
        catch (Exception ex)
        {
            ValidationError = ex.Message;
            _onNotify($"Не удалось сохранить JSON: {ex.Message}");
            return false;
        }
    }

    [RelayCommand]
    private async Task CreateCharacterAsync()
    {
        if (IsCreating)
            return;

        if (string.IsNullOrWhiteSpace(Name))
        {
            ValidationError = "Укажите название карточки персонажа.";
            return;
        }

        IsCreating = true;
        ValidationError = string.Empty;

        try
        {
            var storedAvatarPath = !string.IsNullOrWhiteSpace(AvatarPath) && File.Exists(AvatarPath)
                ? LocalMediaStorageService.StoreAvatarImage(AvatarPath, "characters")
                : null;

            var saved = CharacterCardExporter.SaveCardToLibrary(
                BuildDraft(),
                storedAvatarPath,
                IsEditMode ? _editingSourceJsonPath : null);

            // Читаем сохранённый JSON обратно через основной импортёр для гарантии совместимости.
            var importedCard = CharacterCardImporter.Load(saved.FilePath);
            var returnSection = _returnSectionAfterClose;

            if (IsEditMode && !string.IsNullOrWhiteSpace(_editingOriginalName))
            {
                await _onCharacterUpdatedAsync(_editingOriginalName, importedCard, saved.FilePath);
                ClearEditingContext();
            }
            else
            {
                await _onCharacterCreatedAsync(importedCard, saved.FilePath);
            }

            ResetForm();
            IsAdvancedOpen = false;
            _onCloseRequested(returnSection);
        }
        catch (Exception ex)
        {
            ValidationError = IsEditMode
                ? $"Ошибка сохранения карточки: {ex.Message}"
                : $"Ошибка создания карточки: {ex.Message}";
        }
        finally
        {
            IsCreating = false;
        }
    }

    [RelayCommand]
    private void ResetForm()
    {
        Name = string.Empty;
        Description = string.Empty;
        FirstMessage = string.Empty;
        Scenario = string.Empty;
        SystemPrompt = string.Empty;
        PostHistoryInstructions = string.Empty;
        ExampleDialogue = string.Empty;
        LorebookName = string.Empty;
        ClearAttachedLorebook();
        ClearAvatar();

        foreach (var greeting in AlternateGreetings)
            greeting.PropertyChanged -= AlternateGreeting_PropertyChanged;
        AlternateGreetings.Clear();

        foreach (var entry in LorebookEntries)
            entry.PropertyChanged -= LorebookEntry_PropertyChanged;
        LorebookEntries.Clear();

        IsFirstMessageExpanded = true;
        IsScenarioExpanded = false;
        ValidationError = string.Empty;
        LorebookError = string.Empty;
    }

    private CharacterCardDraft BuildDraft() => new(
        Name: Name,
        Description: Description,
        FirstMessage: FirstMessage,
        AlternateGreetings: AlternateGreetings.Select(item => item.Content).ToList(),
        Scenario: Scenario,
        SystemPrompt: SystemPrompt,
        PostHistoryInstructions: PostHistoryInstructions,
        ExampleDialogue: ExampleDialogue,
        LorebookName: LorebookName,
        LorebookRawJson: _attachedLorebookRawJson,
        LorebookEntries: LorebookEntries
            .Select(e => new CharacterCardLorebookEntryDraft(e.Keys, e.Content, e.Comment, e.Enabled))
            .ToList(),
        Personality: _preservedPersonality,
        CreatorNotes: _preservedCreatorNotes);

    private void RenumberAlternateGreetings()
    {
        for (var i = 0; i < AlternateGreetings.Count; i++)
            AlternateGreetings[i].Index = i + 2;
    }

    private void AlternateGreeting_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConstructorAlternateGreetingItem.Content))
            OnPropertyChanged(nameof(FirstMessageSectionSummary));
    }

    private void LorebookEntry_PropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        NotifyAdvancedSummaryChanged();

    private void NotifyAdvancedSummaryChanged()
    {
        OnPropertyChanged(nameof(FilledAdvancedCount));
        OnPropertyChanged(nameof(AdvancedButtonLabel));
    }

    private static string FormatTokens(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "0 токенов";

        var tokens = (int)Math.Ceiling(text.Trim().Length / 3.5);
        return $"≈ {tokens:N0} токенов";
    }
}
