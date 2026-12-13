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

    [RelayCommand]
    private async Task BranchCurrentChatAsync(Chat? source = null)
    {
        source ??= _currentChat;
        if (IsBusy || source is null) return;

        var characterName = $"{source.CharacterName} (копия)";
        var title = $"{source.Title} (копия)";
        var now = DateTime.UtcNow;
        var newId = await _db.CreateChatAsync(title, characterName);
        var duplicate = new Chat
        {
            Id = newId,
            Title = title,
            CharacterName = characterName,
            AvatarInitials = source.AvatarInitials,
            CreatedAt = now,
            UpdatedAt = now.ToString("O"),
            Bio = source.Bio,
            CharacterDescription = source.CharacterDescription,
            Age = source.Age,
            Sex = source.Sex,
            Gender = source.Gender,
            MainGenre = source.MainGenre,
            Tags = source.Tags,
            FirstMessage = source.FirstMessage,
            AlternateGreetings = source.AlternateGreetings,
            AvatarPath = source.AvatarPath
        };

        await _db.UpdateChatDetailsAsync(duplicate);
        Chats.Insert(0, duplicate);
        RebuildChatGroups();
        IsStartPageActive = false;
        await LoadChatAsync(duplicate);
        StatusMessage = "Карточка персонажа продублирована";
    }

    private async Task RunSearchAsync(string query)
    {
        var version = ++_searchVersion;
        var trimmed = query.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            _fullTextMatchedChatIds.Clear();
            RebuildChatGroups();
            return;
        }

        var matchedIds = await _db.SearchChatIdsByMessageAsync(trimmed);
        if (version != _searchVersion) return;

        _fullTextMatchedChatIds = matchedIds;
        RebuildChatGroups();
    }

    private void RebuildChatGroups()
    {
        ChatGroups.Clear();

        var query = GlobalSearchQuery.Trim();
        IEnumerable<Chat> filtered = Chats;

        if (ShowFavoritesOnly)
        {
            filtered = filtered.Where(c => c.IsFavorite);
        }

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(c =>
                c.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                c.CharacterName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                _fullTextMatchedChatIds.Contains(c.Id));
        }

        foreach (var group in filtered.GroupBy(c => c.CharacterName))
        {
            var chatGroup = new ChatGroup { CharacterName = group.Key };
            foreach (var chat in group)
            {
                chatGroup.Chats.Add(chat);
            }
            ChatGroups.Add(chatGroup);
        }
    }

    private void ResetSwipeState()
    {
        foreach (var m in Messages) m.IsSwipeTarget = false;
        SwipeGroupId = string.Empty;
        SwipeCount = 0;
        SwipePosition = 0;
    }

    private async Task LoadChatAsync(Chat chat)
    {
        if (_temporaryChatId != 0 && chat.Id != _temporaryChatId)
            await DiscardTemporaryChatAsync();

        foreach (var c in Chats) c.IsSelected = false;
        chat.IsSelected = true;

        SelectedChat = chat;
        _currentChat = chat;
        EnsureChatTabOpen(chat);

        PopulateCharacterInspectorFields(chat);

        Messages.Clear();
        ResetSwipeState();

        var history = await _db.GetMessagesAsync(chat.Id);
        if (history.Count == 0 && !string.IsNullOrWhiteSpace(chat.FirstMessage))
        {
            var greetings = BuildGreetingList(chat);
            var groupId = Guid.NewGuid().ToString("N");
            await _db.SeedGreetingVariantsAsync(chat.Id, groupId, 1, greetings, 0);

            var openingMessage = new Message
            {
                ChatId = chat.Id,
                Role = MessageRole.Assistant,
                Content = greetings[0],
                SequenceNumber = 1,
                CreatedAt = DateTime.UtcNow,
                GroupId = groupId,
                VariantIndex = 0
            };
            history.Add(openingMessage);

            var updatedAt = await _db.TouchChatAsync(chat.Id);
            MoveCurrentChatToTop(updatedAt);
        }

        foreach (var msg in history) Messages.Add(msg);
        foreach (var msg in history) QueueInlineImageProcessing(msg);

        RebuildAlternateGreetingTiles(chat);
        await InitGreetingMessageAsync();

        var lastMsg = Messages.LastOrDefault();
        if (lastMsg is not null && !lastMsg.IsUser && !string.IsNullOrEmpty(lastMsg.GroupId) && !lastMsg.IsGreeting)
        {
            var variants = await _db.GetVariantsAsync(lastMsg.GroupId);
            if (variants.Count > 0)
            {
                lastMsg.IsSwipeTarget = true;
                SwipeGroupId = lastMsg.GroupId;
                SwipeCount = variants.Count;
                var currentIdx = variants.FindIndex(v => v.Id == lastMsg.Id);
                SwipePosition = currentIdx >= 0 ? currentIdx : 0;
            }
        }

        await MemoryWorkspace.LoadForChatAsync(chat);
        await SceneWorkspace.LoadForChatAsync(chat);
        IsRoadwayPanelOpen = false;
        RoadwayOptions.Clear();
        UpdateContextStats();
        OnPropertyChanged(nameof(IsEmptyChatState));
    }


    private void MoveCurrentChatToTop(string updatedAt)
    {
        if (_currentChat is null) return;
        _currentChat.UpdatedAt = updatedAt;

        var idx = Chats.IndexOf(_currentChat);
        if (idx > 0)
        {
            Chats.Move(idx, 0);
            RebuildChatGroups();
        }
        RefreshCurrentCharacterChats();
    }

    [RelayCommand]
    private async Task SelectChatAsync(Chat? chat)
    {
        if (chat is null || IsBusy) return;
        IsStartPageActive = false;
        if (chat.Id != SelectedChat?.Id)
        {
            await LoadChatAsync(chat);
        }
    }

    [RelayCommand]
    private async Task ToggleChatFavoriteAsync(Chat? chat)
    {
        if (chat is null) return;
        chat.IsFavorite = !chat.IsFavorite;
        await _db.SetChatFavoriteAsync(chat.Id, chat.IsFavorite);
        if (ShowFavoritesOnly) RebuildChatGroups();
    }

    [RelayCommand]
    private async Task CreateChatAsync()
    {
        if (IsBusy) return;

        var source = HasActiveCharacterChat ? _currentChat : null;
        var characterName = string.IsNullOrWhiteSpace(source?.CharacterName)
            ? "Ассистент"
            : source.CharacterName.Trim();
        var characterChatNumber = Chats.Count(chat =>
            string.Equals(chat.CharacterName.Trim(), characterName, StringComparison.OrdinalIgnoreCase)) + 1;
        var title = source is null
            ? $"Чат {Chats.Count + 1}"
            : $"{characterName} · чат {characterChatNumber}";
        var now = DateTime.UtcNow;

        var newId = await _db.CreateChatAsync(title, characterName);
        var chat = new Chat
        {
            Id = newId,
            Title = title,
            CharacterName = characterName,
            CreatedAt = now,
            UpdatedAt = now.ToString("O"),
            AvatarInitials = source?.AvatarInitials ?? "AS",
            Bio = source?.Bio ?? string.Empty,
            CharacterDescription = source?.CharacterDescription ?? string.Empty,
            Age = source?.Age ?? string.Empty,
            Sex = source?.Sex ?? string.Empty,
            Gender = source?.Gender ?? string.Empty,
            MainGenre = source?.MainGenre ?? string.Empty,
            Tags = source?.Tags ?? "roleplay, assistant",
            FirstMessage = source?.FirstMessage ?? string.Empty,
            AlternateGreetings = source?.AlternateGreetings ?? string.Empty,
            AvatarPath = source?.AvatarPath ?? string.Empty,
            AvatarBitmap = source?.AvatarBitmap
        };

        await _db.UpdateChatDetailsAsync(chat);
        Chats.Insert(0, chat);
        RebuildChatGroups();
        IsStartPageActive = false;
        await LoadChatAsync(chat);
        StatusMessage = $"Создан новый чат с персонажем «{characterName}»";
    }

    [RelayCommand]
    private void ToggleCurrentCharacterChats()
    {
        if (SelectedChat is null) return;
        IsCurrentCharacterChatListOpen = !IsCurrentCharacterChatListOpen;
    }

    [RelayCommand]
    private async Task DeleteChatAsync()
    {
        if (!IsBusy && SelectedChat is not null)
        {
            _pendingGalleryCharacterDelete = null;
            OnPropertyChanged(nameof(DeleteConfirmationMessage));
            IsDeleteConfirmationOpen = true;
        }
    }

    private string _mainCharacterName = string.Empty;
    private int _temporaryChatId;

    public async Task ToggleMainCharacterAsync(CharacterGalleryItem? item)
    {
        if (item is null || item.IsAddCard) return;

        _mainCharacterName = item.IsMain ? string.Empty : item.Name;
        await _db.SaveGenerationSettingsAsync(BuildGenerationSettings());
        RefreshCharacterGalleryItems();
        StatusMessage = string.IsNullOrEmpty(_mainCharacterName)
            ? "Главная карточка снята"
            : $"Главная карточка: «{_mainCharacterName}»";
    }

    private async Task DiscardTemporaryChatAsync()
    {
        if (_temporaryChatId == 0) return;
        var id = _temporaryChatId;
        _temporaryChatId = 0;

        var tab = OpenChatTabs.FirstOrDefault(t => t.Chat.Id == id);
        if (tab is not null) OpenChatTabs.Remove(tab);
        var chat = Chats.FirstOrDefault(c => c.Id == id);
        if (chat is not null) Chats.Remove(chat);
        await _db.DeleteChatAsync(id);
        RebuildChatGroups();
    }

    public void RequestDeleteGalleryCharacter(CharacterGalleryItem? item)
    {
        if (IsBusy || item is null || item.IsAddCard) return;

        _pendingGalleryCharacterDelete = item.Name;
        OnPropertyChanged(nameof(DeleteConfirmationMessage));
        IsDeleteConfirmationOpen = true;
    }

    public void CancelDeleteChatConfirmation()
    {
        _pendingGalleryCharacterDelete = null;
        OnPropertyChanged(nameof(DeleteConfirmationMessage));
        IsDeleteConfirmationOpen = false;
    }

    public async Task ConfirmDeleteChatAsync()
    {
        if (IsBusy) return;
        IsDeleteConfirmationOpen = false;

        var galleryCharacterName = _pendingGalleryCharacterDelete;
        _pendingGalleryCharacterDelete = null;
        OnPropertyChanged(nameof(DeleteConfirmationMessage));

        if (galleryCharacterName is not null)
        {
            var characterChats = Chats
                .Where(chat => string.Equals(chat.CharacterName.Trim(), galleryCharacterName, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (characterChats.Length == 0) return;

            var selectedChatWasDeleted = characterChats.Any(chat => chat.Id == SelectedChat?.Id);
            var deletedChatIndex = selectedChatWasDeleted ? Chats.IndexOf(SelectedChat!) : 0;
            foreach (var chat in characterChats)
            {
                var galleryTab = OpenChatTabs.FirstOrDefault(tab => tab.Chat.Id == chat.Id);
                if (galleryTab is not null)
                    OpenChatTabs.Remove(galleryTab);

                await _db.DeleteChatAsync(chat.Id);
                Chats.Remove(chat);
            }

            RebuildChatGroups();
            await LoadChatAfterDeletionAsync(deletedChatIndex);

            StatusMessage = $"Персонаж «{galleryCharacterName}» и связанные чаты удалены";
            return;
        }

        if (SelectedChat is null) return;
        var toDelete = SelectedChat;
        var index = Chats.IndexOf(toDelete);

        var openTab = OpenChatTabs.FirstOrDefault(t => t.Chat.Id == toDelete.Id);
        if (openTab is not null)
        {
            OpenChatTabs.Remove(openTab);
        }

        await _db.DeleteChatAsync(toDelete.Id);
        Chats.Remove(toDelete);

        await LoadChatAfterDeletionAsync(index);
        StatusMessage = "Чат удалён";
    }

    // После удаления карточки открывается временный чат с ассистентом, он удаляется при выходе из него
    private async Task LoadChatAfterDeletionAsync(int deletedChatIndex)
    {
        await DiscardTemporaryChatAsync();

        var now = DateTime.UtcNow;
        const string title = "Временный чат";
        var newId = await _db.CreateChatAsync(title, "Ассистент");
        var chat = new Chat
        {
            Id = newId,
            Title = title,
            CharacterName = "Ассистент",
            CreatedAt = now,
            UpdatedAt = now.ToString("O")
        };
        Chats.Insert(0, chat);
        RebuildChatGroups();
        await LoadChatAsync(chat);
        _temporaryChatId = newId;
        IsStartPageActive = false;
    }

}
