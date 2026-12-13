using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;
using AlbaSpace.Services;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    public async Task SetCharacterAvatarAsync(string path)
    {
        if (_currentChat is null) return;

        try
        {
            var storedPath = LocalMediaStorageService.StoreAvatarImage(path, "characters");
            var bitmap = LocalMediaStorageService.TryLoadBitmap(storedPath)
                ?? throw new InvalidDataException("Не удалось прочитать выбранное изображение.");
            var previousPath = _currentChat.AvatarPath;
            _currentChat.AvatarPath = storedPath;
            try
            {
                await _db.UpdateChatDetailsAsync(_currentChat);
            }
            catch
            {
                _currentChat.AvatarPath = previousPath;
                bitmap.Dispose();
                throw;
            }

            _currentChat.AvatarBitmap = bitmap;
            CharacterAvatarBitmap = bitmap;
            ChatAvatarPreviewBitmap = null;
            StatusMessage = "Портрет персонажа обновлён";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка загрузки аватара: {ex.Message}";
        }
    }

    public async Task ImportCharacterCardAsync(string path)
    {
        try
        {
            var card = CharacterCardImporter.Load(path);
            if (OfferStartupMessageTranslation &&
                !string.IsNullOrWhiteSpace(card.FirstMessage) &&
                !IsLikelyRussian(card.FirstMessage))
            {
                _pendingCharacterCardImport = card;
                _pendingCharacterCardImportPath = path;
                StartupTranslationError = string.Empty;
                OnPropertyChanged(nameof(PendingCharacterCardName));
                OnPropertyChanged(nameof(PendingStartupMessage));
                IsStartupTranslationPromptOpen = true;
                return;
            }

            await ImportCharacterCardDataAsync(card, path);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка импорта карточки: {ex.Message}";
        }
    }

    public async Task ImportCharacterCardJsonAsync(string json, string sourceName, string? avatarPath = null)
    {
        try
        {
            var card = CharacterCardImporter.ParseJson(json, avatarPathOverride: avatarPath);
            if (OfferStartupMessageTranslation &&
                !string.IsNullOrWhiteSpace(card.FirstMessage) &&
                !IsLikelyRussian(card.FirstMessage))
            {
                _pendingCharacterCardImport = card;
                _pendingCharacterCardImportPath = string.Empty;
                StartupTranslationError = string.Empty;
                OnPropertyChanged(nameof(PendingCharacterCardName));
                OnPropertyChanged(nameof(PendingStartupMessage));
                IsStartupTranslationPromptOpen = true;
                StatusMessage = $"Карточка «{card.Name}» найдена на {sourceName}; выберите действие с первым сообщением.";
                return;
            }

            await ImportCharacterCardDataAsync(card, string.Empty);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось импортировать карточку из {sourceName}: {ex.Message}";
        }
    }

    public void EditGalleryCharacter(CharacterGalleryItem? item)
    {
        if (item is null || item.IsAddCard || item.LatestChat is null)
            return;

        OpenCharacterInEditor(item.LatestChat, returnSection: "characters");
    }

    [RelayCommand]
    private void EditCharacter(Chat? chat)
    {
        var target = chat ?? _currentChat;
        if (target is null)
            return;

        var returnSection = IsSectionPanelOpen ? ActiveRailSection : null;
        OpenCharacterInEditor(target, returnSection);
    }

    private Task<string> ExpandCharacterDescriptionAsync(string prompt) =>
        GeneratePromptExpansionTextAsync(prompt);

    private async Task SaveCharacterDescriptionPromptAsync(string descriptionPrompt, string firstMessagePrompt)
    {
        _descriptionExpansionPrompt = string.IsNullOrWhiteSpace(descriptionPrompt)
            ? CharacterConstructorViewModel.DefaultDescriptionExpansionPrompt
            : descriptionPrompt.Trim();
        _firstMessageExpansionPrompt = string.IsNullOrWhiteSpace(firstMessagePrompt)
            ? CharacterConstructorViewModel.DefaultFirstMessageExpansionPrompt
            : firstMessagePrompt.Trim();
        await _db.SaveGenerationSettingsAsync(BuildGenerationSettings());
    }

    private async Task<string> GeneratePromptExpansionTextAsync(string prompt)
    {
        if (SelectedProfile is null || string.IsNullOrWhiteSpace(BaseUrl) || string.IsNullOrWhiteSpace(ModelName))
            throw new InvalidOperationException("Сначала настройте и выберите активное подключение к текстовой модели.");

        var history = new List<Message>
        {
            new() { Role = MessageRole.System, Content = "Выполни задачу из сообщения пользователя и верни только готовый текст. Не добавляй вступления и пояснения." },
            new() { Role = MessageRole.User, Content = prompt }
        };
        var settings = BuildGenerationSettings();
        settings.SystemPrompt = string.Empty;
        settings.Injections.Clear();
        settings.MaxTokens = Math.Max(settings.MaxTokens, 1200);
        settings.SwipesPerGeneration = 1;
        settings.StreamResponse = false;
        settings.RequestReasoning = false;
        settings.EnableTools = false;
        return await _llm.SendChatAsync(BuildActiveProfile(), settings, history);
    }

    private void OpenLorebookFromCharacterEditor(Lorebook book)
    {
        LorebookWorkspace.SelectedLorebook = book;
        ActiveRailSection = "lorebooks";
        IsLeftPanelCollapsed = true;
        IsSectionPanelOpen = true;
        OnPropertyChanged(nameof(SectionPanelTitle));
    }

    [RelayCommand]
    private async Task OpenCharacterLorebookAsync()
    {
        if (_currentChat is null)
            return;

        var characterName = string.IsNullOrWhiteSpace(_currentChat.CharacterName)
            ? _currentChat.Title.Trim()
            : _currentChat.CharacterName.Trim();
        await LorebookWorkspace.UpsertCharacterLorebookAsync(characterName, null);
        LorebookWorkspace.SelectedLorebook = LorebookWorkspace.Books.FirstOrDefault(book => book.Type == LorebookTypes.Character &&
            book.BoundCharacterNames.Contains(characterName, StringComparer.OrdinalIgnoreCase));
        ActiveRailSection = "lorebooks";
        IsLeftPanelCollapsed = true;
        IsSectionPanelOpen = true;
        OnPropertyChanged(nameof(SectionPanelTitle));
    }

    private void OpenCharacterInEditor(Chat chat, string? returnSection)
    {
        var alternates = ParseAlternateGreetings(chat.AlternateGreetings);
        CharacterConstructor.LoadCharacterForEdit(chat, alternates, returnSection);
        var characterName = string.IsNullOrWhiteSpace(chat.CharacterName) ? chat.Title.Trim() : chat.CharacterName.Trim();
        CharacterConstructor.SetLinkedLorebooks(LorebookWorkspace.Books.Where(book => book.Type == LorebookTypes.Character &&
            book.BoundCharacterNames.Contains(characterName, StringComparer.OrdinalIgnoreCase)));
        ActiveRailSection = "character-constructor";
        IsLeftPanelCollapsed = true;
        IsSectionPanelOpen = true;
        OnPropertyChanged(nameof(SectionPanelTitle));
    }

    private async Task CreateCharacterFromConstructorAsync(CharacterCardData card, string savedJsonPath)
    {
        await ImportCharacterCardDataAsync(card, savedJsonPath);
        StatusMessage = $"Персонаж «{card.Name}» создан ({Path.GetFileName(savedJsonPath)})";
    }

    private async Task UpdateCharacterFromConstructorAsync(string originalName, CharacterCardData card, string savedJsonPath)
    {
        var trimmedOriginal = originalName.Trim();
        var matchingChats = Chats
            .Where(chat =>
            {
                var key = string.IsNullOrWhiteSpace(chat.CharacterName) ? chat.Title.Trim() : chat.CharacterName.Trim();
                return string.Equals(key, trimmedOriginal, StringComparison.OrdinalIgnoreCase);
            })
            .ToList();

        if (matchingChats.Count == 0 && _currentChat is not null)
            matchingChats.Add(_currentChat);

        if (matchingChats.Count == 0)
            return;

        var formattedDescription = BuildImportedDescription(card);
        var updatedAvatarPath = !string.IsNullOrWhiteSpace(card.AvatarPath) && File.Exists(card.AvatarPath)
            ? LocalMediaStorageService.StoreAvatarImage(card.AvatarPath, "characters")
            : string.Empty;
        var updatedAvatarBitmap = LocalMediaStorageService.TryLoadBitmap(updatedAvatarPath);
        var timestamp = DateTime.UtcNow.ToString("O");

        var currentChatUpdated = false;
        foreach (var chat in matchingChats)
        {
            var previousTitle = chat.Title.Trim();
            var previousBio = chat.Bio.Trim();
            chat.CharacterName = card.Name;
            if (string.IsNullOrWhiteSpace(previousTitle) ||
                string.Equals(previousTitle, trimmedOriginal, StringComparison.OrdinalIgnoreCase))
            {
                chat.Title = card.Name;
            }

            if (string.IsNullOrWhiteSpace(previousBio) ||
                string.Equals(previousBio, trimmedOriginal, StringComparison.OrdinalIgnoreCase))
            {
                chat.Bio = card.Name;
            }

            chat.CharacterDescription = formattedDescription;
            chat.FirstMessage = card.FirstMessage;
            chat.AlternateGreetings = card.AlternateGreetings;
            chat.AvatarPath = updatedAvatarPath;
            chat.AvatarBitmap = updatedAvatarBitmap;
            chat.UpdatedAt = timestamp;
            await _db.UpdateChatDetailsAsync(chat);

            if (ReferenceEquals(chat, _currentChat))
                currentChatUpdated = true;
        }

        await LorebookWorkspace.UpsertCharacterLorebookAsync(card.Name, card.CharacterBookJson, trimmedOriginal);

        if (string.Equals(_mainCharacterName, trimmedOriginal, StringComparison.OrdinalIgnoreCase))
        {
            _mainCharacterName = card.Name;
            await _db.SaveGenerationSettingsAsync(BuildGenerationSettings());
        }

        if (currentChatUpdated && _currentChat is not null)
        {
            _isLoadingChatFields = true;
            try
            {
                CharacterBio = _currentChat.Bio;
                CharacterDescription = _currentChat.CharacterDescription;
                FirstChatMessage = _currentChat.FirstMessage;
                CharacterAvatarBitmap = updatedAvatarBitmap;
                ChatAvatarPreviewBitmap = null;
            }
            finally
            {
                _isLoadingChatFields = false;
            }

            ChatMacroProcessor.CharName = _currentChat.CharacterName;
            RebuildAlternateGreetingTiles(_currentChat);
            OnPropertyChanged(nameof(StageTitle));
            OnPropertyChanged(nameof(SubHeaderTitle));
            UpdateChatPromptStats();
            UpdateContextStats();
        }

        RebuildChatGroups();
        RefreshCharacterGalleryItems();
        RefreshCurrentCharacterChats();
        StatusMessage = $"Персонаж «{card.Name}» обновлён ({Path.GetFileName(savedJsonPath)})";
    }

    private static string BuildImportedDescription(CharacterCardData card)
    {
        var descriptionSections = new[]
        {
            ("Описание", card.Description),
            ("Характер", card.Personality),
            ("Сценарий", card.Scenario),
            ("Примеры диалога", card.ExampleDialogue),
            ("Заметки автора", card.CreatorNotes),
            ("Инструкция персонажа", card.SystemPrompt),
            ("Инструкции после истории", card.PostHistoryInstructions)
        };

        return string.Join(
            Environment.NewLine + Environment.NewLine,
            descriptionSections
                .Where(section => !string.IsNullOrWhiteSpace(section.Item2))
                .Select(section => $"{section.Item1}:\n{section.Item2.Trim()}"));
    }

    private async Task ImportCharacterCardDataAsync(
        CharacterCardData card,
        string path,
        string? translatedFirstMessage = null,
        string? translatedAlternates = null)
    {
        try
        {
            var importedDescription = BuildImportedDescription(card);

            var now = DateTime.UtcNow;
            var avatarSourcePath = Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase)
                ? path
                : card.AvatarPath;
            var avatarPath = !string.IsNullOrWhiteSpace(avatarSourcePath) && File.Exists(avatarSourcePath)
                ? LocalMediaStorageService.StoreAvatarImage(avatarSourcePath, "characters")
                : string.Empty;
            var importedChat = new Chat
            {
                Id = await _db.CreateChatAsync(card.Name, card.Name),
                Title = card.Name,
                CharacterName = card.Name,
                CreatedAt = now,
                UpdatedAt = now.ToString("O"),
                Bio = string.IsNullOrWhiteSpace(card.FullName) ? card.Name : card.FullName,
                CharacterDescription = importedDescription,
                Age = card.Age,
                Sex = card.Sex,
                Gender = card.Gender,
                MainGenre = card.Genre,
                Tags = string.IsNullOrWhiteSpace(card.Tags) ? "roleplay, assistant" : card.Tags,
                FirstMessage = translatedFirstMessage ?? card.FirstMessage,
                AlternateGreetings = translatedAlternates ?? card.AlternateGreetings,
                AvatarPath = avatarPath
            };
            importedChat.AvatarBitmap = LocalMediaStorageService.TryLoadBitmap(avatarPath);

            await _db.UpdateChatDetailsAsync(importedChat);
            await LorebookWorkspace.UpsertCharacterLorebookAsync(card.Name, card.CharacterBookJson);
            Chats.Insert(0, importedChat);
            RebuildChatGroups();
            await LoadChatAsync(importedChat);
            IsStartPageActive = false;
            StatusMessage = $"Карточка «{card.Name}» импортирована";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка импорта карточки: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ImportPendingCharacterCardAsync()
    {
        var card = _pendingCharacterCardImport;
        var path = _pendingCharacterCardImportPath;
        if (card is null || path is null || IsBusy) return;

        ClearPendingCharacterCardImport();
        IsStartupTranslationPromptOpen = false;
        await ImportCharacterCardDataAsync(card, path);
    }

    [RelayCommand]
    private async Task TranslatePendingStartupMessageAsync()
    {
        var card = _pendingCharacterCardImport;
        var path = _pendingCharacterCardImportPath;
        if (card is null || path is null || IsBusy) return;

        IsBusy = true;
        StartupTranslationError = string.Empty;
        StatusMessage = $"Перевод стартового сообщения: Google Translate...";
        try
        {
            var translation = await TranslateStartupMessageAsync(card.FirstMessage);
            if (string.IsNullOrWhiteSpace(translation))
                throw new InvalidOperationException("Сервис перевода вернул пустой текст.");

            var translatedAlts = new List<string>();
            foreach (var alt in ParseAlternateGreetings(card.AlternateGreetings))
            {
                var t = await TranslateStartupMessageAsync(alt);
                translatedAlts.Add(string.IsNullOrWhiteSpace(t) ? alt : t.Trim());
            }
            var altJson = translatedAlts.Count > 0 ? JsonSerializer.Serialize(translatedAlts) : card.AlternateGreetings;

            ClearPendingCharacterCardImport();
            IsStartupTranslationPromptOpen = false;
            await ImportCharacterCardDataAsync(card, path, translation.Trim(), altJson);
        }
        catch (Exception ex)
        {
            StartupTranslationError = $"Не удалось перевести стартовое сообщение: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Task<string> TranslateStartupMessageAsync(string text) =>
        _googleTranslateService.TranslateToRussianAsync(text);

    [RelayCommand]
    private void CancelPendingCharacterCardImport()
    {
        ClearPendingCharacterCardImport();
        IsStartupTranslationPromptOpen = false;
    }

    private void ClearPendingCharacterCardImport()
    {
        _pendingCharacterCardImport = null;
        _pendingCharacterCardImportPath = null;
        StartupTranslationError = string.Empty;
        OnPropertyChanged(nameof(PendingCharacterCardName));
        OnPropertyChanged(nameof(PendingStartupMessage));
    }

    private static bool IsLikelyRussian(string text)
    {
        var letters = text.Where(char.IsLetter).ToArray();
        if (letters.Length == 0) return true;

        const string otherCyrillicLetters = "іІїЇєЄґҐўЎјЈљЉњЊћЋџЏђЂѓЃќЌѕЅѝЍ";
        if (letters.Any(otherCyrillicLetters.Contains)) return false;

        var cyrillicCount = letters.Count(character => character is >= '\u0400' and <= '\u04FF');
        return cyrillicCount >= letters.Length * 0.6;
    }

    private string BuildCharacterPrompt(Chat? chat)
    {
        if (chat is null)
            return string.Empty;

        var charName = chat.CharacterName?.Trim() ?? string.Empty;
        var bio = !string.IsNullOrWhiteSpace(chat.Bio) &&
                  !string.Equals(chat.Bio.Trim(), charName, StringComparison.OrdinalIgnoreCase)
            ? chat.Bio.Trim()
            : string.Empty;
        var tags = chat.Tags?.Trim() ?? string.Empty;
        var description = chat.CharacterDescription?.Trim() ?? string.Empty;
        var personality = ExtractCharacterSection(description, "Характер");
        var scenario = ExtractCharacterSection(description, "Сценарий");

        var template = string.IsNullOrWhiteSpace(CharacterPromptTemplate)
            ? GenerationSettings.DefaultCharacterPromptTemplate
            : CharacterPromptTemplate;

        var rendered = template
            .Replace("{{bio}}", bio, StringComparison.OrdinalIgnoreCase)
            .Replace("{{tags}}", tags, StringComparison.OrdinalIgnoreCase)
            .Replace("{{description}}", description, StringComparison.OrdinalIgnoreCase)
            .Replace("{{personality}}", personality, StringComparison.OrdinalIgnoreCase)
            .Replace("{{scenario}}", scenario, StringComparison.OrdinalIgnoreCase)
            .Replace("{{char}}", charName, StringComparison.OrdinalIgnoreCase)
            .Replace("{{user}}", string.IsNullOrWhiteSpace(ActivePersonaName) ? "Пользователь" : ActivePersonaName.Trim(), StringComparison.OrdinalIgnoreCase);

        rendered = ChatMacroProcessor.Apply(rendered);

        // Убираем строки-заглушки с пустым значением (например, "Полное имя персонажа: " если Bio пусто)
        var cleanedLines = rendered
            .Replace("\r\n", "\n")
            .Split('\n')
            .Where(line =>
            {
                var trimmed = line.Trim();
                if (trimmed.EndsWith(":", StringComparison.Ordinal) &&
                    (trimmed.StartsWith("Имя персонажа:", StringComparison.OrdinalIgnoreCase) ||
                     trimmed.StartsWith("Полное имя персонажа:", StringComparison.OrdinalIgnoreCase) ||
                     trimmed.StartsWith("Теги персонажа:", StringComparison.OrdinalIgnoreCase) ||
                     trimmed.StartsWith("Характер:", StringComparison.OrdinalIgnoreCase) ||
                     trimmed.StartsWith("Сценарий:", StringComparison.OrdinalIgnoreCase)))
                {
                    return false;
                }
                return true;
            })
            .ToList();

        return string.Join(Environment.NewLine, cleanedLines).Trim();
    }

    private static string ExtractCharacterSection(string? rawDescription, string sectionTitle)
    {
        if (string.IsNullOrWhiteSpace(rawDescription))
            return string.Empty;

        var prefix = sectionTitle + ":";
        var lines = rawDescription.Replace("\r\n", "\n").Split('\n');
        var collecting = false;
        var collected = new List<string>();
        var knownHeaders = new[]
        {
            "Описание:", "Характер:", "Сценарий:", "Примеры диалога:",
            "Альтернативные приветствия:", "Инструкция персонажа:", "Пост-инструкция:"
        };

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (!collecting)
            {
                if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    collecting = true;
                    var rest = trimmed[prefix.Length..].Trim();
                    if (!string.IsNullOrEmpty(rest))
                        collected.Add(rest);
                }
            }
            else
            {
                if (knownHeaders.Any(h => trimmed.StartsWith(h, StringComparison.OrdinalIgnoreCase)))
                    break;
                collected.Add(line);
            }
        }

        return string.Join(Environment.NewLine, collected).Trim();
    }

    public async Task SetUserAvatarAsync(string path)
    {
        try
        {
            var storedPath = LocalMediaStorageService.StoreAvatarImage(path, "user");
            var bitmap = LocalMediaStorageService.TryLoadBitmap(storedPath)
                ?? throw new InvalidDataException("Не удалось прочитать выбранное изображение.");
            var previousPath = UserAvatarPath;
            var previousBitmap = UserAvatarBitmap;
            UserAvatarPath = storedPath;
            UserAvatarBitmap = bitmap;
            try
            {
                await _db.SaveGenerationSettingsAsync(BuildGenerationSettings());
            }
            catch
            {
                UserAvatarPath = previousPath;
                UserAvatarBitmap = previousBitmap;
                bitmap.Dispose();
                throw;
            }

            SyncActivePersonaAvatar(storedPath, bitmap);
            ChatAvatarPreviewBitmap = null;
            StatusMessage = "Портрет пользователя обновлён";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка загрузки аватара: {ex.Message}";
        }
    }

    public async Task SetBackgroundImageAsync(string sourcePath)
    {
        try
        {
            var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (extension is not ".png" and not ".jpg" and not ".jpeg" and not ".webp" and not ".bmp")
                throw new InvalidDataException("Выберите изображение PNG, JPG, WEBP или BMP.");

            var backgroundFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AlbaSpace", "backgrounds");
            Directory.CreateDirectory(backgroundFolder);
            var copiedPath = Path.Combine(backgroundFolder, $"background-{Guid.NewGuid():N}{extension}");
            File.Copy(sourcePath, copiedPath);

            var bitmap = LocalMediaStorageService.TryLoadBitmap(copiedPath, maxDecodeWidth: 1920)
                ?? throw new InvalidDataException("Не удалось прочитать выбранное изображение.");
            var previousPath = BackgroundImagePath;
            BackgroundImagePath = copiedPath;
            try
            {
                await _db.SaveGenerationSettingsAsync(BuildGenerationSettings());
            }
            catch
            {
                BackgroundImagePath = previousPath;
                bitmap.Dispose();
                throw;
            }

            var previousBitmap = BackgroundBitmap;
            BackgroundBitmap = bitmap;
            previousBitmap?.Dispose();
            StatusMessage = "Фон приложения обновлён";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка загрузки фона: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ClearBackgroundImageAsync()
    {
        var previousPath = BackgroundImagePath;
        BackgroundImagePath = string.Empty;
        try
        {
            await _db.SaveGenerationSettingsAsync(BuildGenerationSettings());
            var previousBitmap = BackgroundBitmap;
            BackgroundBitmap = null;
            previousBitmap?.Dispose();
            StatusMessage = "Фон приложения сброшен";
        }
        catch (Exception ex)
        {
            BackgroundImagePath = previousPath;
            StatusMessage = $"Ошибка сброса фона: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SaveCharacterDetailsAsync()
    {
        if (_currentChat is null) return;
        try
        {
            await _db.UpdateChatDetailsAsync(_currentChat);
            await _db.SaveGenerationSettingsAsync(BuildGenerationSettings());
            StatusMessage = "Карточка персонажа сохранена";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка сохранения карточки: {ex.Message}";
        }
    }

    private void CharacterGalleryChat_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is Chat chat && e.PropertyName is nameof(Chat.CharacterName)
            or nameof(Chat.Bio)
            or nameof(Chat.CharacterDescription)
            or nameof(Chat.FirstMessage)
            or nameof(Chat.Tags))
        {
            UpdateGalleryTokenCount(chat);
        }

        if (e.PropertyName is nameof(Chat.CharacterName) or nameof(Chat.TokenCount) or nameof(Chat.AvatarBitmap))
            RefreshCharacterGalleryItems();

        if (e.PropertyName == nameof(Chat.CharacterName))
        {
            if (ReferenceEquals(sender, SelectedChat))
                ChatMacroProcessor.CharName = SelectedChat?.CharacterName ?? "";
                RefreshCurrentCharacterChats();
                LorebookWorkspace.RefreshCharacters(CharacterGalleryItems
                    .Where(item => !item.IsAddCard)
                    .Select(item => item.Name));
        }
    }

    private void RefreshCurrentCharacterChats()
    {
        CurrentCharacterChats.Clear();
        RecentCharacterChats.Clear();
        var characterName = HasActiveCharacterChat ? SelectedChat?.CharacterName : null;
        if (string.IsNullOrWhiteSpace(characterName)) return;

        var trimmedName = characterName.Trim();
        var matched = Chats
            .Where(chat => string.Equals(chat.CharacterName.Trim(), trimmedName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(chat => chat.UpdatedAt, StringComparer.Ordinal)
            .ThenByDescending(chat => chat.CreatedAt)
            .ToList();

        foreach (var chat in matched)
            CurrentCharacterChats.Add(chat);

        foreach (var chat in matched.Take(10))
            RecentCharacterChats.Add(chat);
    }

    private void UpdateSelectedChatMessageSummary()
    {
        if (SelectedChat is null) return;

        var visibleMessages = Messages.Where(message => message.Role != MessageRole.System).ToArray();
        SelectedChat.MessageCount = visibleMessages.Length;
        SelectedChat.LastMessagePreview = visibleMessages.LastOrDefault()?.Content ?? string.Empty;
    }

    private void CurrentChatMessage_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Message.Content))
            UpdateSelectedChatMessageSummary();
    }

    private void UpdateGalleryTokenCount(Chat chat, int? historyTokenCount = null)
    {
        if (historyTokenCount.HasValue)
            _chatHistoryTokenCounts[chat.Id] = historyTokenCount.Value;

        var historyTokens = _chatHistoryTokenCounts.GetValueOrDefault(chat.Id);
        var cardTokens = EstimateTokens(BuildCharacterPrompt(chat)) + EstimateTokens(chat.FirstMessage);
        chat.TokenCount = historyTokens + cardTokens;
    }

    private void RefreshCharacterGalleryItems()
    {
        var items = Chats
            .GroupBy(chat => string.IsNullOrWhiteSpace(chat.CharacterName) ? "Ассистент" : chat.CharacterName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var groupedChats = group.ToList();
                var latestChat = groupedChats[0];
                var avatarChat = groupedChats.FirstOrDefault(chat => chat.HasAvatar) ?? latestChat;

                return new CharacterGalleryItem
                {
                    Name = group.Key,
                    Initials = latestChat.DisplayInitials,
                    AvatarBitmap = avatarChat.AvatarBitmap,
                    TokenCount = groupedChats.Sum(chat => chat.TokenCount),
                    ChatCount = groupedChats.Count,
                    LatestChat = latestChat,
                    IsMain = string.Equals(group.Key, _mainCharacterName, StringComparison.OrdinalIgnoreCase)
                };
            })
            .OrderByDescending(item => item.IsMain)
            .ThenByDescending(item => item.ChatCount)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var hasAddCardAtEnd = CharacterGalleryItems.LastOrDefault()?.IsAddCard == true;
        var sameOrder = hasAddCardAtEnd && items.Count == CharacterGalleryItems.Count - 1 &&
            items.Select(item => item.Name).SequenceEqual(
                CharacterGalleryItems.Take(items.Count).Select(item => item.Name),
                StringComparer.OrdinalIgnoreCase);

        if (sameOrder)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var current = CharacterGalleryItems[i];
                var updated = items[i];
                current.Initials = updated.Initials;
                current.AvatarBitmap = updated.AvatarBitmap;
                current.TokenCount = updated.TokenCount;
                current.ChatCount = updated.ChatCount;
                current.LatestChat = updated.LatestChat;
                current.IsMain = updated.IsMain;
            }
            return;
        }

        CharacterGalleryItems.Clear();
        foreach (var item in items)
            CharacterGalleryItems.Add(item);
        CharacterGalleryItems.Add(new CharacterGalleryItem
        {
            Name = "Импортировать персонажа",
            IsAddCard = true
        });

        CharacterMarqueeItems.Clear();
        var marqueeItems = items.Take(10).ToArray();
        if (marqueeItems.Length > 0)
        {
            var cycles = Math.Max(2, (int)Math.Ceiling(5.0 / marqueeItems.Length) + 1);
            for (var cycle = 0; cycle < cycles; cycle++)
            {
                foreach (var item in marqueeItems)
                    CharacterMarqueeItems.Add(item);
            }
        }

        OnPropertyChanged(nameof(CharacterMarqueeTrackWidth));
        OnPropertyChanged(nameof(CharacterMarqueeLoopWidth));
        RefreshHomeRecentCharacters();
    }

    private void RefreshHomeRecentCharacters()
    {
        var recent = Chats
            .GroupBy(chat => string.IsNullOrWhiteSpace(chat.CharacterName) ? "Ассистент" : chat.CharacterName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var ordered = group
                    .OrderByDescending(c => ParseChatTimestampUtc(c))
                    .ToList();
                var latest = ordered[0];
                var avatarChat = ordered.FirstOrDefault(c => c.HasAvatar) ?? latest;
                var ts = ParseChatTimestampUtc(latest);
                return (Name: group.Key, Latest: latest, AvatarChat: avatarChat, TimestampUtc: ts);
            })
            .OrderByDescending(x => x.TimestampUtc)
            .Take(6)
            .ToList();

        HomeRecentCharacters.Clear();
        for (var i = 0; i < recent.Count; i++)
        {
            var entry = recent[i];
            HomeRecentCharacters.Add(new HomeRecentCharacterItem
            {
                Name = entry.Name,
                Initials = entry.Latest.DisplayInitials,
                AvatarBitmap = entry.AvatarChat.AvatarBitmap,
                RelativeTimeLabel = HomeRecentCharacterItem.FormatRelativeRussianTime(entry.TimestampUtc),
                IsActiveStory = i == 0,
                TargetChat = entry.Latest
            });
        }

        OnPropertyChanged(nameof(HasHomeRecentCharacters));
        OnPropertyChanged(nameof(HomeLastChatSubtitle));
    }

    private static DateTime ParseChatTimestampUtc(Chat chat)
    {
        if (!string.IsNullOrWhiteSpace(chat.UpdatedAt) &&
            DateTime.TryParse(chat.UpdatedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
        {
            return parsed.Kind == DateTimeKind.Utc ? parsed : parsed.ToUniversalTime();
        }

        return chat.CreatedAt.Kind == DateTimeKind.Utc ? chat.CreatedAt : chat.CreatedAt.ToUniversalTime();
    }
}
