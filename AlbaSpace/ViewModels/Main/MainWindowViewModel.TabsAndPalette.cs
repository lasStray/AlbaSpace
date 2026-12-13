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
    private void SeedUiPreviewCollections()
    {
        StarterCharacters.Add(new StarterCharacterCard
        {
            Initials = "С",
            Name = "Серафина",
            Subtitle = "Классический стартовый персонаж · Алхимия",
            DefaultChatTitle = "Серафина · Таверна",
            AccentTint = "#2B2B2B",
            Tag = "RP"
        });
        StarterCharacters.Add(new StarterCharacterCard
        {
            Initials = "Э",
            Name = "Элис · Нео-Токио",
            Subtitle = "Киберпанк-детектив · Неоновые улицы",
            DefaultChatTitle = "Элис · Нео-Токио",
            AccentTint = "#2B2B2B",
            Tag = "Sci-Fi"
        });
        StarterCharacters.Add(new StarterCharacterCard
        {
            Initials = "М",
            Name = "Мастер Подземелий",
            Subtitle = "Тёмное фэнтези · Интерактивный ГМ",
            DefaultChatTitle = "Хроники Элдена (GM)",
            AccentTint = "#2B2B2B",
            Tag = "RPG"
        });
        StarterCharacters.Add(new StarterCharacterCard
        {
            Initials = "AS",
            Name = "Ассистент",
            Subtitle = "Универсальный помощник для текста и идей",
            DefaultChatTitle = "Новый чат",
            AccentTint = "#2B2B2B",
            Tag = "AI"
        });

        var lore1 = new LorebookPreviewItem
        {
            Icon = "🌍",
            Title = "Нео-Токио 2099",
            Description = "Корпорации, районы и ключевые локации сеттинга",
            IsEnabled = true
        };
        var lore2 = new LorebookPreviewItem
        {
            Icon = "📘",
            Title = "Правила боёвки",
            Description = "Броски d20 и баланс сцен",
            IsEnabled = true
        };
        var lore3 = new LorebookPreviewItem
        {
            Icon = "🏰",
            Title = "Архив магии",
            Description = "Школы заклинаний и артефакты",
            IsEnabled = false
        };

        foreach (var item in new[] { lore1, lore2, lore3 })
        {
            item.PropertyChanged += (_, _) => OnPropertyChanged(nameof(ActiveLorebooksBadge));
            PreviewLorebooks.Add(item);
        }

        PreviewExtensions.Add(new ExtensionPreviewItem
        {
            Title = "Quick Replies & Макросы",
            Subtitle = "Быстрые вставки {{char}}, {{user}} и d20",
            IsEnabled = true
        });
        PreviewExtensions.Add(new ExtensionPreviewItem
        {
            Title = "Переводчик сообщений",
            Subtitle = "Автоперевод реплик (будет подключено)",
            IsEnabled = false
        });
        PreviewExtensions.Add(new ExtensionPreviewItem
        {
            Title = "Суммаризация сцены",
            Subtitle = "Сжатие длинных диалогов (будет подключено)",
            IsEnabled = false
        });
        PreviewExtensions.Add(new ExtensionPreviewItem
        {
            Title = "Озвучка голосом (TTS)",
            Subtitle = "Синтез речи персонажей (будет подключено)",
            IsEnabled = false
        });
    }

    private void EnsureChatTabOpen(Chat chat)
    {
        if (OpenChatTabs.All(t => t.Chat.Id != chat.Id))
        {
            OpenChatTabs.Add(new WorkspaceTab(chat));
            while (OpenChatTabs.Count > 9)
            {
                var toRemove = OpenChatTabs.FirstOrDefault(t => t.Chat.Id != chat.Id);
                if (toRemove is null) break;
                OpenChatTabs.Remove(toRemove);
            }
        }

        SyncOpenTabsActiveState();
    }

    private void SyncOpenTabsActiveState()
    {
        foreach (var tab in OpenChatTabs)
        {
            tab.IsActive = !IsStartPageActive && SelectedChat is not null && tab.Chat.Id == SelectedChat.Id;
        }
    }

    private void RebuildCommandPalette()
    {
        FilteredPaletteItems.Clear();
        var q = CommandSearchQuery.Trim();

        var actions = new List<CommandPaletteItem>
        {
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/dev/star.svg", Title = "Открыть стартовую панель", Subtitle = "Обзор, быстрые действия и персонажи", Shortcut = "Home", ActionKey = "start" },
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/chat/03-characters.svg", Title = "Создать новый чат", Subtitle = "Начать чистый диалог", Shortcut = "Новый", ActionKey = "new_chat" },
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/chat/10-api-plug.svg", Title = "Настроить API-подключение", Subtitle = "OpenAI, Claude, Local, OpenRouter", Shortcut = "API", ActionKey = "settings_api" },
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/chat/09-parameters.svg", Title = "Открыть пресеты генерации", Subtitle = "Temperature, Max Tokens, пресеты", Shortcut = "Пресеты", ActionKey = "settings_presets" },
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/dev/code.svg", Title = "Открыть инспектор всего промпта", Subtitle = "Точные messages[], слои, токены, JSON и саммаризатор", Shortcut = "Промпт", ActionKey = "prompt_inspector" },
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/dev/brain.svg", Title = "Открыть Блок Памяти", Subtitle = "Воспоминания, дорожная карта, Data-Bank, WREC и промпты памяти", Shortcut = "Память", ActionKey = "memory_block" },
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/chat/06-lorebook.svg", Title = "Открыть Сводку текущей сцены и RPG", Subtitle = "Локация, Costume Lock, NPC, инвентарь, деньги, навыки, квесты", Shortcut = "Сцена", ActionKey = "scene_summary" },
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/dev/compass.svg", Title = "Режиссёр развилок (Roadway)", Subtitle = "Сгенерировать 6 вариантов следующего хода и Impersonate", Shortcut = "Roadway", ActionKey = "roadway" },
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/dev/log-out.svg", Title = "Переключить Zen-режим", Subtitle = "Скрыть или вернуть боковые панели", Shortcut = "Ctrl+\\", ActionKey = "zen" },
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/chat/06-lorebook.svg", Title = "Переключить режим книги / карточек", Subtitle = "Стиль отображения сообщений в ленте", Shortcut = "Вид", ActionKey = "book" },
            new() { IconAsset = "avares://AlbaSpace/Assets/Icons/dev/trash.svg", Title = "Очистить текущий чат", Subtitle = "Удалить сообщения активного диалога", Shortcut = "Очистить", ActionKey = "clear" }
        };

        foreach (var action in actions)
        {
            if (string.IsNullOrEmpty(q) ||
                action.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                action.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredPaletteItems.Add(action);
            }
        }

        foreach (var chat in Chats)
        {
            if (string.IsNullOrEmpty(q) ||
                chat.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                chat.CharacterName.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredPaletteItems.Add(new CommandPaletteItem
                {
                    IconAsset = "avares://AlbaSpace/Assets/Icons/dev/robot.svg",
                    Title = $"Перейти в чат: {chat.Title}",
                    Subtitle = chat.CharacterName,
                    Shortcut = chat.FormattedTime,
                    ActionKey = "open_chat",
                    TargetChat = chat
                });
            }
        }
    }

    [RelayCommand]
    private void ToggleSettings() => IsSettingsOpen = !IsSettingsOpen;

    [RelayCommand]
    private void OpenSettingsTab(string? tabIndex)
    {
        IsSectionPanelOpen = false;
        IsLeftPanelCollapsed = true;
        if (int.TryParse(tabIndex, out var idx))
        {
            SelectedSettingsTab = idx;
        }
        IsSettingsOpen = true;
    }

    [RelayCommand]
    private void SelectSettingsTab(string? tabIndex)
    {
        if (int.TryParse(tabIndex, out var idx))
        {
            SelectedSettingsTab = idx;
        }
    }

    [RelayCommand]
    private void OpenCommandPalette() => IsCommandPaletteOpen = true;

    [RelayCommand]
    private void CloseCommandPalette() => IsCommandPaletteOpen = false;

    [RelayCommand]
    private async Task ExecutePaletteItemAsync(CommandPaletteItem? item)
    {
        if (item is null) return;
        IsCommandPaletteOpen = false;

        switch (item.ActionKey)
        {
            case "start":
                OpenStartPage();
                break;
            case "new_chat":
                await CreateChatAsync();
                break;
            case "settings_api":
                OpenSettingsTab("0");
                break;
            case "settings_presets":
                IsSettingsOpen = false;
                ActiveRailSection = "generation";
                IsLeftPanelCollapsed = true;
                IsSectionPanelOpen = true;
                break;
            case "prompt_inspector":
                await OpenPromptInspectorAsync(null);
                break;
            case "memory_block":
                IsSettingsOpen = false;
                ActiveRailSection = "memory";
                IsLeftPanelCollapsed = true;
                IsSectionPanelOpen = true;
                break;
            case "scene_summary":
                IsSettingsOpen = false;
                ActiveRailSection = "scene";
                IsLeftPanelCollapsed = true;
                IsSectionPanelOpen = true;
                break;
            case "roadway":
                IsSettingsOpen = false;
                IsSectionPanelOpen = false;
                await GenerateRoadwayOptionsAsync();
                break;
            case "zen":
                ToggleZenMode();
                break;
            case "book":
                ToggleBookMode();
                break;
            case "clear":
                await ClearChatAsync();
                break;
            case "open_chat" when item.TargetChat is not null:
                await OpenChatFromSidebarAsync(item.TargetChat);
                break;
        }
    }

    [RelayCommand]
    private async Task ExecuteTopPaletteItemAsync()
    {
        var first = FilteredPaletteItems.FirstOrDefault();
        if (first is not null)
        {
            await ExecutePaletteItemAsync(first);
        }
    }

}
