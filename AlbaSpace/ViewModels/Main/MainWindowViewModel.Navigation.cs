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
    // --- Команды навигации, панелей и UI-обёртки ---

    [RelayCommand]
    private void SelectRailSection(string? section)
    {
        if (string.IsNullOrWhiteSpace(section)) return;

        if (ActiveRailSection == section && IsSectionPanelOpen)
        {
            IsSectionPanelOpen = false;
            return;
        }

        if (string.Equals(section, "character-constructor", StringComparison.Ordinal) && CharacterConstructor.IsEditMode)
            CharacterConstructor.BeginCreate();

        ActiveRailSection = section;
        IsLeftPanelCollapsed = true;
        IsSectionPanelOpen = true;
    }

    [RelayCommand]
    private void CloseSectionPanel() => IsSectionPanelOpen = false;

    [RelayCommand]
    private async Task ShowCharacterTopAsync()
    {
        try
        {
            _characterActivityStats = await _db.GetCharacterActivityStatsAsync();
            RefreshCharacterTopChart();
            IsCharacterTopOpen = true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось загрузить рейтинг персонажей: {ex.Message}";
        }
    }

    [RelayCommand]
    private void CloseCharacterTop() => IsCharacterTopOpen = false;

    [RelayCommand]
    private void SetCharacterTopMetric(string? metric)
    {
        IsCharacterTopByMessages = string.Equals(metric, "messages", StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshCharacterTopChart()
    {
        var sorted = IsCharacterTopByMessages
            ? _characterActivityStats.OrderByDescending(item => item.MessageCount).ThenBy(item => item.CharacterName)
            : _characterActivityStats.OrderByDescending(item => item.ChatCount).ThenBy(item => item.CharacterName);
        var topItems = sorted.Take(10).ToList();
        var maximum = topItems.Count == 0
            ? 0
            : topItems.Max(item => IsCharacterTopByMessages ? item.MessageCount : item.ChatCount);

        CharacterTopItems.Clear();
        foreach (var item in topItems)
        {
            var count = IsCharacterTopByMessages ? item.MessageCount : item.ChatCount;
            CharacterTopItems.Add(new CharacterTopItem
            {
                Name = item.CharacterName,
                Count = count,
                BarHeight = maximum == 0 ? 0 : Math.Max(8, 210d * count / maximum)
            });
        }
        OnPropertyChanged(nameof(HasCharacterTopItems));
    }

    [RelayCommand]
    private void TogglePersonaInspector()
    {
        IsSectionPanelOpen = false;
        if (IsPersonaInspectorExpanded)
        {
            IsRightPanelCollapsed = true;
            return;
        }

        IsPersonaInspector = true;
        IsRightPanelCollapsed = false;
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsInspectorProfileTab))] [NotifyPropertyChangedFor(nameof(IsInspectorPromptTab))] private int _inspectorTab;
    public bool IsInspectorProfileTab => InspectorTab == 0;
    public bool IsInspectorPromptTab => InspectorTab == 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RailWidth))]
    private bool _isRailExpanded;

    public double RailWidth => IsRailExpanded ? 250 : 64;

    [RelayCommand]
    private void ToggleRailExpanded() => IsRailExpanded = !IsRailExpanded;
    [RelayCommand]
    private void SelectInspectorTab(string? tab) => InspectorTab = tab == "1" ? 1 : 0;

    [RelayCommand]
    private void ToggleRightPanel()
    {
        if (!HasActiveCharacterChat)
        {
            IsPersonaInspector = false;
            IsRightPanelCollapsed = true;
            return;
        }

        if (IsCharacterInspectorExpanded)
        {
            IsRightPanelCollapsed = true;
            return;
        }

        IsPersonaInspector = false;
        IsRightPanelCollapsed = false;
    }

    [RelayCommand]
    private void ToggleZenMode()
    {
        var enableZen = !(IsLeftPanelCollapsed && !IsRightPanelVisible);
        IsSectionPanelOpen = false;
        if (!enableZen)
            ActiveRailSection = "characters";
        IsPersonaInspector = false;
        IsLeftPanelCollapsed = enableZen;
        IsRightPanelCollapsed = enableZen || !HasActiveCharacterChat;
        StatusMessage = enableZen ? "Zen-режим включён" : "Панели восстановлены";
    }

    [RelayCommand]
    private void OpenStartPage()
    {
        IsSettingsOpen = false;
        IsSectionPanelOpen = false;
        IsStartPageActive = true;
        _ = DiscardTemporaryChatAsync();
    }

    [RelayCommand]
    private void EnterWorkspace()
    {
        IsStartPageActive = false;
        if (SelectedChat is null && Chats.Count > 0)
            _ = OpenChatFromSidebarAsync(Chats[0]);
    }

    [RelayCommand]
    private async Task OpenHomeRecentCharacterAsync(HomeRecentCharacterItem? item)
    {
        if (item is null || IsBusy) return;
        if (item.TargetChat is not null)
        {
            await OpenChatFromSidebarAsync(item.TargetChat);
        }
        else
        {
            EnterWorkspace();
        }
    }

    [RelayCommand]
    private async Task StartQuickDefaultChatAsync()
    {
        if (IsBusy) return;

        // Стандартный персонаж: назначенный главным или «Ассистент»
        var defaultCharName = !string.IsNullOrWhiteSpace(_mainCharacterName)
            ? _mainCharacterName.Trim()
            : "Ассистент";

        var template = Chats.FirstOrDefault(c =>
            string.Equals(c.CharacterName.Trim(), defaultCharName, StringComparison.OrdinalIgnoreCase));

        var count = Chats.Count(c =>
            string.Equals(c.CharacterName.Trim(), defaultCharName, StringComparison.OrdinalIgnoreCase)) + 1;
        var title = $"{defaultCharName} · быстрый чат {count}";
        var now = DateTime.UtcNow;

        var newId = await _db.CreateChatAsync(title, defaultCharName);
        var chat = new Chat
        {
            Id = newId,
            Title = title,
            CharacterName = defaultCharName,
            CreatedAt = now,
            UpdatedAt = now.ToString("O"),
            AvatarInitials = template?.AvatarInitials ?? "AS",
            Bio = template?.Bio ?? string.Empty,
            CharacterDescription = template?.CharacterDescription ?? string.Empty,
            Age = template?.Age ?? string.Empty,
            Sex = template?.Sex ?? string.Empty,
            Gender = template?.Gender ?? string.Empty,
            MainGenre = template?.MainGenre ?? string.Empty,
            Tags = template?.Tags ?? "roleplay, assistant",
            FirstMessage = template?.FirstMessage ?? string.Empty,
            AlternateGreetings = template?.AlternateGreetings ?? string.Empty,
            AvatarPath = template?.AvatarPath ?? string.Empty,
            AvatarBitmap = template?.AvatarBitmap
        };

        await _db.UpdateChatDetailsAsync(chat);
        Chats.Insert(0, chat);
        RebuildChatGroups();
        IsSectionPanelOpen = false;
        await LoadChatAsync(chat);
        IsStartPageActive = false;
        StatusMessage = $"Начат быстрый чат с «{defaultCharName}»";
    }

    [RelayCommand]
    private void OpenHomeApiSettings()
    {
        IsSectionPanelOpen = false;
        IsLeftPanelCollapsed = true;
        SelectedSettingsTab = 0;
        IsSettingsOpen = true;
    }

    [RelayCommand]
    private void ContinueLastChat()
    {
        var latest = HomeRecentCharacters.FirstOrDefault()?.TargetChat ?? Chats.FirstOrDefault() ?? SelectedChat;
        if (latest is not null)
        {
            _ = OpenChatFromSidebarAsync(latest);
        }
        else
        {
            IsStartPageActive = false;
        }
    }

    [RelayCommand]
    private async Task SelectChatTabAsync(WorkspaceTab? tab)
    {
        if (tab is null || IsBusy) return;
        if (SelectedChat?.Id != tab.Chat.Id)
        {
            await LoadChatAsync(tab.Chat);
        }
        IsStartPageActive = false;
    }

    [RelayCommand]
    private void CloseChatTab(WorkspaceTab? tab)
    {
        if (tab is null) return;
        var idx = OpenChatTabs.IndexOf(tab);
        OpenChatTabs.Remove(tab);
        var closedTemporary = tab.Chat.Id == _temporaryChatId;
        if (closedTemporary) _ = DiscardTemporaryChatAsync();

        if (tab.IsActive)
        {
            if (OpenChatTabs.Count > 0)
            {
                var next = OpenChatTabs[Math.Clamp(idx - 1, 0, OpenChatTabs.Count - 1)];
                _ = SelectChatTabAsync(next);
            }
            else
            {
                tab.Chat.IsSelected = false;
                _currentChat = null;
                SelectedChat = null;
                Messages.Clear();
                ResetSwipeState();
                IsStartPageActive = true;
                UpdateContextStats();
            }
        }
    }

    [RelayCommand]
    private async Task OpenChatFromSidebarAsync(Chat? chat)
    {
        if (chat is null || IsBusy) return;
        IsSectionPanelOpen = false;
        if (SelectedChat?.Id != chat.Id)
        {
            await LoadChatAsync(chat);
        }
        else
        {
            EnsureChatTabOpen(chat);
        }
        IsStartPageActive = false;
    }

    [RelayCommand]
    private async Task OpenStarterCharacterAsync(StarterCharacterCard? card)
    {
        if (card is null || IsBusy) return;

        var existing = Chats.FirstOrDefault(c =>
            string.Equals(c.CharacterName, card.Name, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            IsSectionPanelOpen = false;
            await LoadChatAsync(existing);
            IsStartPageActive = false;
            StatusMessage = $"Открыт персонаж: {card.Name}";
            return;
        }

        var now = DateTime.UtcNow;
        var newId = await _db.CreateChatAsync(card.DefaultChatTitle, card.Name);
        var chat = new Chat
        {
            Id = newId,
            Title = card.DefaultChatTitle,
            CreatedAt = now,
            UpdatedAt = now.ToString("O"),
            CharacterName = card.Name
        };

        Chats.Insert(0, chat);
        RebuildChatGroups();
        await LoadChatAsync(chat);
        IsStartPageActive = false;
        StatusMessage = $"Начат чат с персонажем «{card.Name}»";
    }

    [RelayCommand]
    private void ToggleBookMode()
    {
        IsBookMode = !IsBookMode;
        StatusMessage = IsBookMode ? "Включён режим книги" : "Включён режим карточек";
    }

    [RelayCommand]
    private void ToggleCompactDensity()
    {
        IsCompactDensity = !IsCompactDensity;
        StatusMessage = IsCompactDensity ? "Компактная плотность ленты" : "Обычная плотность ленты";
    }

    [RelayCommand]
    private void ToggleFavoritesFilter() => ShowFavoritesOnly = !ShowFavoritesOnly;

    [RelayCommand]
    private void ToggleQuickReplies() => IsQuickRepliesVisible = !IsQuickRepliesVisible;

    [RelayCommand]
    private void SelectPersona(string? name) => SelectPersonaByName(name);

    [RelayCommand]
    private void ToggleCharacterMute()
    {
        IsCharacterMuted = !IsCharacterMuted;
        StatusMessage = IsCharacterMuted
            ? "Персонаж заглушён в текущей сцене"
            : "Персонаж снова активен в сцене";
    }

    [RelayCommand]
    private void ToggleLorebookExpanded() => IsLorebookExpanded = !IsLorebookExpanded;

    [RelayCommand]
    private void ToggleExtensionItem(ExtensionPreviewItem? item)
    {
        if (item is null) return;
        StatusMessage = $"Расширение «{item.Title}» будет подключено на следующем этапе";
    }

    [RelayCommand]
    private void ShowToast(string? message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            StatusMessage = message;
        }
    }

    [RelayCommand]
    private void DismissStatus() => StatusMessage = string.Empty;

}
