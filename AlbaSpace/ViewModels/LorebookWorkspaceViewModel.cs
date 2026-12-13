using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AlbaSpace.Models;
using AlbaSpace.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

public sealed partial class LorebookWorkspaceViewModel : ViewModelBase
{
    private readonly DatabaseService _db;
    private readonly Action<string> _setStatus;
    private readonly Func<ChatMacroContext> _getMacroContext;

    public ObservableCollection<Lorebook> Books { get; } = new();
    public ObservableCollection<LorebookEntry> Entries => SelectedLorebook?.Entries ?? EmptyEntries;
    public ObservableCollection<LorebookCharacterOption> CharacterOptions { get; } = new();
    public IReadOnlyList<string> LorebookTypeOptions { get; } = LorebookTypes.All;
    private static readonly ObservableCollection<LorebookEntry> EmptyEntries = new();

    [ObservableProperty] private Lorebook? _selectedLorebook;
    private bool _syncingCharacterOptions;
    [ObservableProperty] private LorebookEntry? _selectedEntry;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _matchPreviewText = string.Empty;
    [ObservableProperty] private bool _hideEmptyBooks;
    [ObservableProperty] private bool _onlyEnabledBooks;
    [ObservableProperty] private string _bookSortMode = "По типу";
    [ObservableProperty] private bool _isBusy;

    public bool HasSelectedLorebook => SelectedLorebook is not null;
    public bool HasSelectedEntry => SelectedEntry is not null;
    public string CharacterSelectionSummary
    {
        get
        {
            var names = CharacterOptions.Where(option => option.IsSelected).Select(option => option.Name).ToList();
            return names.Count == 0 ? "Выбрать персонажей" : names.Count == 1 ? names[0] : $"Выбрано персонажей: {names.Count}";
        }
    }
    public int EnabledBooksCount => Books.Count(book => book.IsEnabled);
    public string Summary => $"{Books.Count} книг · {Books.Sum(book => book.Entries.Count)} записей · {EnabledBooksCount} активны";
    public string VisibleBooksSummary => $"Показано {FilteredBooks.Count()} из {Books.Count}";
    public string[] BookSortOptions { get; } = { "По типу", "По названию", "По числу записей" };
    public string[] PositionOptions { get; } = { "before_char", "after_char", "at_depth" };
    public string[] SelectiveLogicOptions { get; } = { "AND ANY", "NOT ALL", "NOT ANY", "AND ALL" };
    public IReadOnlyList<LorebookEntry> MatchPreview => SelectedLorebook is null
        ? Array.Empty<LorebookEntry>()
        : LorebookService.PreviewMatches(SelectedLorebook, MatchPreviewText, _getMacroContext());
    public string MatchPreviewSummary => $"Совпадений: {MatchPreview.Count}";
    public IEnumerable<Lorebook> FilteredBooks
    {
        get
        {
            IEnumerable<Lorebook> filtered = Books;
            if (HideEmptyBooks)
                filtered = filtered.Where(book => book.Entries.Count > 0);
            if (OnlyEnabledBooks)
                filtered = filtered.Where(book => book.IsEnabled);
            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                var query = SearchText.Trim();
                filtered = filtered.Where(book => book.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    book.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    book.Type.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    book.BoundCharacterNames.Any(name => name.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                    book.Entries.Any(entry => entry.Comment.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        entry.Keys.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        entry.Content.Contains(query, StringComparison.OrdinalIgnoreCase)));
            }

            return BookSortMode switch
            {
                "По названию" => filtered.OrderBy(book => book.Name, StringComparer.OrdinalIgnoreCase),
                "По числу записей" => filtered.OrderByDescending(book => book.Entries.Count).ThenBy(book => book.Name, StringComparer.OrdinalIgnoreCase),
                _ => filtered.OrderBy(book => GetLorebookTypeOrder(book.Type)).ThenBy(book => book.Name, StringComparer.OrdinalIgnoreCase)
            };
        }
    }

    public LorebookWorkspaceViewModel(DatabaseService db, Action<string> setStatus, Func<ChatMacroContext> getMacroContext)
    {
        _db = db;
        _setStatus = setStatus;
        _getMacroContext = getMacroContext;
        Books.CollectionChanged += (_, _) => NotifyBookSummaryChanged();
    }

    public async Task LoadAsync()
    {
        Books.Clear();
        foreach (var book in await _db.GetLorebooksAsync())
        {
            ObserveBook(book);
            Books.Add(book);
        }
        SelectedLorebook = Books.FirstOrDefault();
    }

    partial void OnSelectedLorebookChanged(Lorebook? value)
    {
        SelectedEntry = value?.Entries.FirstOrDefault();
        SyncCharacterOptions();
        OnPropertyChanged(nameof(CharacterSelectionSummary));
        OnPropertyChanged(nameof(Entries));
        OnPropertyChanged(nameof(HasSelectedLorebook));
        OnPropertyChanged(nameof(MatchPreview));
        OnPropertyChanged(nameof(MatchPreviewSummary));
    }

    partial void OnSelectedEntryChanged(LorebookEntry? value)
    {
        OnPropertyChanged(nameof(HasSelectedEntry));
        OnPropertyChanged(nameof(HasSelectedLorebook));
    }

    partial void OnSearchTextChanged(string value) => NotifyBookSummaryChanged();
    partial void OnHideEmptyBooksChanged(bool value) => NotifyBookSummaryChanged();
    partial void OnOnlyEnabledBooksChanged(bool value) => NotifyBookSummaryChanged();
    partial void OnBookSortModeChanged(string value) => NotifyBookSummaryChanged();

    partial void OnMatchPreviewTextChanged(string value)
    {
        OnPropertyChanged(nameof(MatchPreview));
        OnPropertyChanged(nameof(MatchPreviewSummary));
    }

    public void RefreshCharacters(IEnumerable<string> characterNames)
    {
        var names = characterNames.Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        var selectedNames = SelectedLorebook?.BoundCharacterNames ?? new List<string>();
        _syncingCharacterOptions = true;
        try
        {
            CharacterOptions.Clear();
            foreach (var name in names)
            {
                var option = new LorebookCharacterOption(name, selectedNames.Contains(name, StringComparer.OrdinalIgnoreCase));
                option.PropertyChanged += CharacterOption_PropertyChanged;
                CharacterOptions.Add(option);
            }
        }
        finally { _syncingCharacterOptions = false; }
        OnPropertyChanged(nameof(CharacterSelectionSummary));
    }

    private void SyncCharacterOptions()
    {
        _syncingCharacterOptions = true;
        try
        {
            foreach (var option in CharacterOptions)
                option.IsSelected = SelectedLorebook?.BoundCharacterNames.Contains(option.Name, StringComparer.OrdinalIgnoreCase) == true;
        }
        finally { _syncingCharacterOptions = false; }
    }

    private void CharacterOption_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncingCharacterOptions || e.PropertyName != nameof(LorebookCharacterOption.IsSelected) || SelectedLorebook is null)
            return;
        SelectedLorebook.SetBoundCharacterNames(CharacterOptions.Where(option => option.IsSelected).Select(option => option.Name));
        OnPropertyChanged(nameof(CharacterSelectionSummary));
    }

    [RelayCommand]
    private void AddLorebook(string? type)
    {
        var selectedType = LorebookTypes.All.Contains(type, StringComparer.Ordinal) ? type! : LorebookTypes.World;
        var book = new Lorebook { Name = "Новый лорбук", Type = selectedType };
        book.Entries.Add(new LorebookEntry { Id = 0, InsertionOrder = 100 });
        ObserveBook(book);
        Books.Insert(0, book);
        SelectedLorebook = book;
        SelectedEntry = book.Entries[0];
    }

    [RelayCommand]
    private void AddEntry()
    {
        if (SelectedLorebook is null) return;
        var entry = new LorebookEntry
        {
            Id = SelectedLorebook.Entries.Count == 0 ? 0 : SelectedLorebook.Entries.Max(item => item.Id) + 1,
            InsertionOrder = (SelectedLorebook.Entries.Count + 1) * 100
        };
        SelectedLorebook.Entries.Add(entry);
        SelectedEntry = entry;
        OnPropertyChanged(nameof(Entries));
        NotifyBookSummaryChanged();
    }

    [RelayCommand]
    private void RemoveEntry(LorebookEntry? entry)
    {
        if (entry is null || SelectedLorebook is null) return;
        var index = SelectedLorebook.Entries.IndexOf(entry);
        SelectedLorebook.Entries.Remove(entry);
        SelectedEntry = SelectedLorebook.Entries.Count == 0 ? null : SelectedLorebook.Entries[Math.Clamp(index, 0, SelectedLorebook.Entries.Count - 1)];
        OnPropertyChanged(nameof(Entries));
        NotifyBookSummaryChanged();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (SelectedLorebook is null) return;
        try
        {
            IsBusy = true;
            Validate(SelectedLorebook);
            await _db.SaveLorebookAsync(SelectedLorebook);
            _setStatus($"Лорбук «{SelectedLorebook.Name}» сохранён");
            NotifyBookSummaryChanged();
        }
        catch (Exception ex)
        {
            _setStatus($"Ошибка сохранения лорбука: {ex.Message}");
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (SelectedLorebook is null) return;
        try
        {
            IsBusy = true;
            var book = SelectedLorebook;
            if (book.Id > 0) await _db.DeleteLorebookAsync(book.Id);
            Books.Remove(book);
            SelectedLorebook = Books.FirstOrDefault();
            _setStatus("Лорбук удалён");
            NotifyBookSummaryChanged();
        }
        catch (Exception ex)
        {
            _setStatus($"Ошибка удаления лорбука: {ex.Message}");
        }
        finally { IsBusy = false; }
    }

    public async Task ImportAsync(string path)
    {
        try
        {
            IsBusy = true;
            var book = LorebookService.Parse(await File.ReadAllTextAsync(path));
            ObserveBook(book);
            await _db.SaveLorebookAsync(book);
            Books.Insert(0, book);
            SelectedLorebook = book;
            _setStatus($"Импортирован лорбук «{book.Name}» · {book.Entries.Count} записей");
            NotifyBookSummaryChanged();
        }
        catch (Exception ex)
        {
            _setStatus($"Ошибка импорта лорбука: {ex.Message}");
        }
        finally { IsBusy = false; }
    }

    public async Task ExportAsync(string path)
    {
        if (SelectedLorebook is null) return;
        try
        {
            await File.WriteAllTextAsync(path, LorebookService.Serialize(SelectedLorebook));
            _setStatus($"Экспортирован лорбук «{SelectedLorebook.Name}»");
        }
        catch (Exception ex)
        {
            _setStatus($"Ошибка экспорта лорбука: {ex.Message}");
        }
    }

    public async Task UpsertCharacterLorebookAsync(string characterName, string? json, string? previousCharacterName = null)
    {
        var ownerName = characterName.Trim();
        if (ownerName.Length == 0)
            return;

        var existing = Books.FirstOrDefault(book => book.Type == LorebookTypes.Character &&
            (book.BoundCharacterNames.Contains(ownerName, StringComparer.OrdinalIgnoreCase) ||
             (!string.IsNullOrWhiteSpace(previousCharacterName) &&
              book.BoundCharacterNames.Contains(previousCharacterName.Trim(), StringComparer.OrdinalIgnoreCase))));

        if (string.IsNullOrWhiteSpace(json))
        {
            if (existing is not null)
            {
                var updatedNames = UpdateCharacterBindings(existing, ownerName, previousCharacterName);
                if (!existing.BoundCharacterNames.SequenceEqual(updatedNames, StringComparer.OrdinalIgnoreCase))
                {
                    existing.SetBoundCharacterNames(updatedNames);
                    await _db.SaveLorebookAsync(existing);
                }
                return;
            }

            var emptyBook = new Lorebook
            {
                Name = $"{ownerName} — лорбук",
                Type = LorebookTypes.Character,
                IsGlobal = false
            };
            emptyBook.SetBoundCharacterNames([ownerName]);
            ObserveBook(emptyBook);
            await _db.SaveLorebookAsync(emptyBook);
            Books.Insert(0, emptyBook);
            NotifyBookSummaryChanged();
            return;
        }

        var book = LorebookService.Parse(json);
        book.Type = LorebookTypes.Character;
        book.IsGlobal = false;
        book.SetBoundCharacterNames(UpdateCharacterBindings(existing, ownerName, previousCharacterName));
        if (existing is not null)
            book.Id = existing.Id;
        ObserveBook(book);
        await _db.SaveLorebookAsync(book);

        if (existing is null)
        {
            Books.Insert(0, book);
        }
        else
        {
            var index = Books.IndexOf(existing);
            Books[index] = book;
            if (ReferenceEquals(SelectedLorebook, existing))
                SelectedLorebook = book;
        }
        NotifyBookSummaryChanged();
    }

    private static int GetLorebookTypeOrder(string type) => type switch
    {
        LorebookTypes.Character => 0,
        LorebookTypes.World => 1,
        LorebookTypes.Auxiliary => 2,
        LorebookTypes.Technical => 3,
        _ => int.MaxValue
    };

    private static IReadOnlyList<string> UpdateCharacterBindings(Lorebook? existing, string ownerName, string? previousCharacterName)
    {
        var names = existing?.BoundCharacterNames ?? new List<string>();
        var renamed = !string.IsNullOrWhiteSpace(previousCharacterName) &&
            !string.Equals(previousCharacterName.Trim(), ownerName, StringComparison.OrdinalIgnoreCase);
        return names.Where(name => !renamed ||
                !string.Equals(name, previousCharacterName!.Trim(), StringComparison.OrdinalIgnoreCase))
            .Append(ownerName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void UpdateRuntimeStatuses(string? characterName, IReadOnlyList<PromptInjection> injections)
    {
        foreach (var book in Books)
        {
            if (!book.IsEnabled)
            {
                book.RuntimeStatus = "Отключён";
            }
            else if (book.Type == LorebookTypes.Character && (string.IsNullOrWhiteSpace(characterName) ||
                     !book.BoundCharacterNames.Contains(characterName.Trim(), StringComparer.OrdinalIgnoreCase)))
            {
                book.RuntimeStatus = "Не для этого персонажа";
            }
            else
            {
                var source = $"Лорбук: {book.Name}";
                var blocks = injections.Count(injection => string.Equals(injection.Source, source, StringComparison.OrdinalIgnoreCase));
                book.RuntimeStatus = blocks > 0 ? $"Сработал · блоков: {blocks}" : "Включён · нет совпадений";
            }
        }
    }

    private void ObserveBook(Lorebook book)
    {
        book.PropertyChanged += Book_PropertyChanged;
        book.Entries.CollectionChanged += (_, _) =>
        {
            NotifyBookSummaryChanged();
            OnPropertyChanged(nameof(MatchPreview));
            OnPropertyChanged(nameof(MatchPreviewSummary));
        };
    }

    private async void Book_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Lorebook.IsEnabled) && sender is Lorebook book && book.Id > 0)
        {
            try { await _db.SaveLorebookAsync(book); }
            catch (Exception ex) { _setStatus($"Ошибка сохранения лорбука: {ex.Message}"); }
        }
        NotifyBookSummaryChanged();
    }

    private void NotifyBookSummaryChanged()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(EnabledBooksCount));
        OnPropertyChanged(nameof(FilteredBooks));
        OnPropertyChanged(nameof(VisibleBooksSummary));
    }

    private static void Validate(Lorebook book)
    {
        if (string.IsNullOrWhiteSpace(book.Name)) throw new InvalidDataException("Укажите название лорбука.");
        book.Name = book.Name.Trim();
        book.ScanDepth = Math.Clamp(book.ScanDepth, 1, 200);
        book.TokenBudget = Math.Clamp(book.TokenBudget, 1, 100000);
        book.MaxRecursionSteps = Math.Clamp(book.MaxRecursionSteps, 0, 20);
        foreach (var entry in book.Entries)
        {
            entry.Probability = Math.Clamp(entry.Probability, 0, 100);
            entry.Depth = Math.Clamp(entry.Depth, 0, 50);
        }
    }
}
