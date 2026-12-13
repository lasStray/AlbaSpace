using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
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
    private readonly Action<Lorebook> _onOpenLorebook;
    private readonly Func<string, Task<string>> _onExpandDescriptionAsync;
    private readonly Func<string, string, Task> _onSaveDescriptionPromptAsync;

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

    [ObservableProperty] private bool _isPromptSettingsTab;
    [ObservableProperty] private string _promptStatus = string.Empty;
    [ObservableProperty] private bool _isPromptBusy;
    [ObservableProperty] private string _descriptionExpansionPrompt = DefaultDescriptionExpansionPrompt;
    private string _firstMessageExpansionPrompt = DefaultFirstMessageExpansionPrompt;
    public string FirstMessageExpansionPrompt
    {
        get => _firstMessageExpansionPrompt;
        set => SetProperty(ref _firstMessageExpansionPrompt, value);
    }

    public IAsyncRelayCommand ExpandFirstMessageCommand { get; }

    public const string DefaultDescriptionExpansionPrompt = "Раскрой идею в цельное описание персонажа для ролевой карточки. Сохрани заданные факты и тон, добавь связные детали внешности, характера, привычек и манеры речи. Не противоречь исходным тезисам. Верни только готовое описание, без заголовков и пояснений.\n\nИсходный текст:\n{{idea}}";
    public const string DefaultFirstMessageExpansionPrompt = "Улучши и разверни первое сообщение персонажа для ролевого чата. Сохрани исходные события, намерение, обращение и точку зрения персонажа; добавь атмосферные детали и естественную подачу, но не пиши за пользователя и не меняй смысл сцены. Верни только готовое первое сообщение, без пояснений.\n\nИсходный текст:\n{{idea}}";
    public bool HasPromptStatus => !string.IsNullOrWhiteSpace(PromptStatus);

    partial void OnPromptStatusChanged(string value) => OnPropertyChanged(nameof(HasPromptStatus));

    public ObservableCollection<ConstructorAlternateGreetingItem> AlternateGreetings { get; } = new();
    public ObservableCollection<Lorebook> LinkedLorebooks { get; } = new();
    public bool HasLinkedLorebooks => LinkedLorebooks.Count > 0;

    public CharacterConstructorViewModel(
        Func<CharacterCardData, string, Task> onCharacterCreatedAsync,
        Func<string, CharacterCardData, string, Task> onCharacterUpdatedAsync,
        Action<string?> onCloseRequested,
        Action<string> onNotify,
        Action onModeChanged,
        Action<Lorebook> onOpenLorebook,
        Func<string, Task<string>> onExpandDescriptionAsync,
        Func<string, string, Task> onSaveDescriptionPromptAsync)
    {
        _onCharacterCreatedAsync = onCharacterCreatedAsync;
        _onCharacterUpdatedAsync = onCharacterUpdatedAsync;
        _onCloseRequested = onCloseRequested;
        _onNotify = onNotify;
        _onModeChanged = onModeChanged;
        _onOpenLorebook = onOpenLorebook;
        _onExpandDescriptionAsync = onExpandDescriptionAsync;
        _onSaveDescriptionPromptAsync = onSaveDescriptionPromptAsync;
        ExpandFirstMessageCommand = new AsyncRelayCommand(ExpandFirstMessageAsync);

        AlternateGreetings.CollectionChanged += (_, _) =>
        {
            RenumberAlternateGreetings();
            OnPropertyChanged(nameof(HasAlternateGreetings));
            OnPropertyChanged(nameof(FirstMessageSectionSummary));
        };

        LinkedLorebooks.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasLinkedLorebooks));
    }

    public bool HasAvatar => AvatarBitmap is not null;
    public bool HasAlternateGreetings => AlternateGreetings.Count > 0;
    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationError);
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
    partial void OnAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasAvatar));
    partial void OnValidationErrorChanged(string value) => OnPropertyChanged(nameof(HasValidationError));
    partial void OnIsEditModeChanged(bool value)
    {
        OnPropertyChanged(nameof(PrimaryActionLabel));
        _onModeChanged();
    }

    public void SetLinkedLorebooks(IEnumerable<Lorebook> books)
    {
        LinkedLorebooks.Clear();
        foreach (var book in books)
            LinkedLorebooks.Add(book);

        if (LinkedLorebooks.FirstOrDefault() is { } linkedBook)
            _attachedLorebookRawJson = LorebookService.Serialize(linkedBook);
    }

    [RelayCommand]
    private void OpenLinkedLorebook(Lorebook? book)
    {
        if (book is not null)
            _onOpenLorebook(book);
    }

    public void BeginCreate()
    {
        SetLinkedLorebooks(Array.Empty<Lorebook>());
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
        _attachedLorebookRawJson = embeddedBook?.NormalizedJson;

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
    private Task ExpandDescriptionAsync() => ExpandFieldAsync(
        Description,
        DescriptionExpansionPrompt,
        value => Description = value,
        "описания");

    private Task ExpandFirstMessageAsync() => ExpandFieldAsync(
        FirstMessage,
        FirstMessageExpansionPrompt,
        value => FirstMessage = value,
        "первого сообщения");

    private async Task ExpandFieldAsync(string source, string template, Action<string> setValue, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            PromptStatus = $"Сначала заполните поле {fieldName}.";
            return;
        }

        await RunPromptActionAsync(async () =>
        {
            var prompt = template.Contains("{{idea}}", StringComparison.OrdinalIgnoreCase)
                ? template.Replace("{{idea}}", source.Trim(), StringComparison.OrdinalIgnoreCase)
                : template.Trim() + "\n\nИсходный текст:\n" + source.Trim();
            var expanded = CleanExpandedText(await _onExpandDescriptionAsync(prompt));
            if (string.IsNullOrWhiteSpace(expanded))
                throw new InvalidDataException("Модель вернула пустой текст. Повторите запрос или измените промпт.");
            if (string.Equals(expanded.Trim(), source.Trim(), StringComparison.Ordinal))
                throw new InvalidDataException("Модель вернула исходный текст без изменений. Попробуйте ещё раз или уточните промпт.");
            setValue(expanded);
            PromptStatus = $"Дополнение {fieldName} готово. Проверьте результат перед сохранением.";
        });
    }

    [RelayCommand]
    private async Task SaveDescriptionPromptAsync()
    {
        try
        {
            DescriptionExpansionPrompt = string.IsNullOrWhiteSpace(DescriptionExpansionPrompt)
                ? DefaultDescriptionExpansionPrompt
                : DescriptionExpansionPrompt.Trim();
            FirstMessageExpansionPrompt = string.IsNullOrWhiteSpace(FirstMessageExpansionPrompt)
                ? DefaultFirstMessageExpansionPrompt
                : FirstMessageExpansionPrompt.Trim();
            await _onSaveDescriptionPromptAsync(DescriptionExpansionPrompt, FirstMessageExpansionPrompt);
            PromptStatus = "Шаблоны дополнения сохранены.";
        }
        catch (Exception ex)
        {
            PromptStatus = $"Не удалось сохранить промпт: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ShowCharacterFields() => IsPromptSettingsTab = false;

    [RelayCommand]
    private void ShowPromptSettings() => IsPromptSettingsTab = true;

    private async Task RunPromptActionAsync(Func<Task> action)
    {
        if (IsPromptBusy) return;
        IsPromptBusy = true;
        PromptStatus = "Выполняю запрос к модели…";
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            PromptStatus = $"Не удалось дополнить текст: {ex.Message}";
        }
        finally
        {
            IsPromptBusy = false;
        }
    }

    private static string CleanExpandedText(string response)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(
            response.Trim(),
            @"<(think|analysis|reasoning)\b[^>]*>[\s\S]*?</\1\s*>",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"<(think|analysis|reasoning)\b[^>]*>[\s\S]*$",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = text.IndexOf('\n');
            var lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
            if (firstNewLine >= 0 && lastFence > firstNewLine)
                text = text[(firstNewLine + 1)..lastFence].Trim();
        }
        return text;
    }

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
        PromptStatus = string.Empty;
        IsPromptSettingsTab = false;
        _attachedLorebookRawJson = null;
        FirstMessage = string.Empty;
        Scenario = string.Empty;
        SystemPrompt = string.Empty;
        PostHistoryInstructions = string.Empty;
        ExampleDialogue = string.Empty;
        ClearAvatar();

        foreach (var greeting in AlternateGreetings)
            greeting.PropertyChanged -= AlternateGreeting_PropertyChanged;
        AlternateGreetings.Clear();


        IsFirstMessageExpanded = true;
        IsScenarioExpanded = false;
        ValidationError = string.Empty;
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
        LorebookName: string.Empty,
        LorebookRawJson: _attachedLorebookRawJson,
        LorebookEntries: Array.Empty<CharacterCardLorebookEntryDraft>(),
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
