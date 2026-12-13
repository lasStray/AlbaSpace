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
    // Превращает первое сообщение в группу приветствий с заполненными стрелками реролла.
    private async Task InitGreetingMessageAsync()
    {
        if (_currentChat is null) return;

        var greeting = Messages.FirstOrDefault(m => m.IsAssistant && m.SequenceNumber == 1);
        if (greeting is null) return;

        // Старые чаты без группы приветствий: создаём её из текущего FirstMessage + alternates.
        if (string.IsNullOrEmpty(greeting.GroupId))
        {
            var greetings = BuildGreetingList(_currentChat);
            var groupId = Guid.NewGuid().ToString("N");
            await _db.SeedGreetingVariantsAsync(_currentChat.Id, groupId, 1, greetings, 0);
            greeting.GroupId = groupId;
        }

        var variants = await _db.GetVariantsAsync(greeting.GroupId);
        if (variants.Count == 0)
            return;

        var active = variants.FirstOrDefault(v => v.Content == greeting.Content) ?? variants[0];
        greeting.Content = active.Content;
        greeting.VariantIndex = active.VariantIndex;
        greeting.IsGreeting = true;
        greeting.GreetingTotal = variants.Count;
        greeting.GreetingPosition = variants.IndexOf(active);
    }

    [RelayCommand]
    private async Task SwipeGreetingAsync(string? direction)
    {
        if (IsBusy || _currentChat is null) return;

        var greeting = Messages.FirstOrDefault(m => m.IsGreeting && !string.IsNullOrEmpty(m.GroupId));
        if (greeting is null) return;

        var variants = await _db.GetVariantsAsync(greeting.GroupId);
        if (variants.Count == 0) return;

        greeting.GreetingTotal = variants.Count;
        var count = variants.Count;
        var newPos = ((direction == "left" ? greeting.GreetingPosition - 1 : greeting.GreetingPosition + 1) % count + count) % count;

        var target = variants[newPos];
        await _db.SetActiveVariantAsync(greeting.GroupId, target.VariantIndex);

        greeting.Id = target.Id;
        greeting.Content = target.Content;
        greeting.VariantIndex = target.VariantIndex;
        greeting.GreetingPosition = newPos;

        UpdateContextStats();
    }

    // Собирает список приветствий: основное FirstMessage + все alternate greetings.
    private static List<string> BuildGreetingList(Chat chat)
    {
        var result = new List<string>();
        if (!string.IsNullOrWhiteSpace(chat.FirstMessage))
            result.Add(chat.FirstMessage.Trim());

        foreach (var alt in ParseAlternateGreetings(chat.AlternateGreetings))
        {
            if (!string.IsNullOrWhiteSpace(alt))
                result.Add(alt.Trim());
        }

        return result.Count > 0 ? result : new List<string> { string.Empty };
    }

    private static List<string> ParseAlternateGreetings(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new List<string>();

        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(json);
            return list ?? new List<string>();
        }
        catch
        {
            return new List<string>();
        }
    }

    private void RebuildAlternateGreetingTiles(Chat chat)
    {
        AlternateGreetingTiles.Clear();
        var greetings = BuildGreetingList(chat);
        for (var i = 0; i < greetings.Count; i++)
        {
            var text = greetings[i];
            if (string.IsNullOrWhiteSpace(text)) continue;
            var preview = text.Length > 200 ? text[..200] + "…" : text;
            AlternateGreetingTiles.Add(new AlternateGreetingTile
            {
                Index = i,
                Title = i == 0 ? "Основное приветствие" : $"ALT Greeting {i}",
                Content = text,
                Preview = preview
            });
        }
        OnPropertyChanged(nameof(HasAlternateGreetings));
    }

    [RelayCommand]
    private void OpenAlternateGreetings()
    {
        if (_currentChat is null) return;
        RebuildAlternateGreetingTiles(_currentChat);
        OnPropertyChanged(nameof(HasAlternateGreetings));
        IsAlternateGreetingsOpen = true;
    }

    [RelayCommand]
    private void CloseAlternateGreetings()
    {
        ExpandedGreetingTile = null;
        IsAlternateGreetingsOpen = false;
    }

    [RelayCommand]
    private void ToggleAlternateGreetingTile(AlternateGreetingTile? tile) => ExpandedGreetingTile = tile;

    [RelayCommand]
    private void CollapseGreetingTile() => ExpandedGreetingTile = null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExpandedGreetingTile))]
    private AlternateGreetingTile? _expandedGreetingTile;

    public bool HasExpandedGreetingTile => ExpandedGreetingTile is not null;

    // Применяет выбранное приветствие как текущее первое сообщение.
    [RelayCommand]
    private async Task ApplyAlternateGreetingAsync(AlternateGreetingTile? tile)
    {
        if (tile is null || _currentChat is null)
            return;

        IsAlternateGreetingsOpen = false;

        var greeting = Messages.FirstOrDefault(m => m.IsGreeting && !string.IsNullOrEmpty(m.GroupId));
        if (greeting is null)
        {
            await InitGreetingMessageAsync();
            greeting = Messages.FirstOrDefault(m => m.IsGreeting && !string.IsNullOrEmpty(m.GroupId));
        }
        if (greeting is null) return;

        var variants = await _db.GetVariantsAsync(greeting.GroupId);
        var target = variants.FirstOrDefault(v => v.VariantIndex == tile.Index);
        if (target is null) return;

        await _db.SetActiveVariantAsync(greeting.GroupId, tile.Index);

        greeting.Id = target.Id;
        greeting.Content = target.Content;
        greeting.VariantIndex = target.VariantIndex;
        greeting.GreetingTotal = variants.Count;
        greeting.GreetingPosition = variants.IndexOf(target);

        UpdateContextStats();
        StatusMessage = tile.Title;
    }
}
