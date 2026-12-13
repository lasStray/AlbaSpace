using System;
using AlbaSpace.Models;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.ViewModels;

/// <summary>
/// Карточка недавнего персонажа на стартовом экране (PlayStation-карусель, 5–6 последних персонажей).
/// </summary>
public sealed class HomeRecentCharacterItem : ObservableObject
{
    private string _name = string.Empty;
    private string _initials = "AS";
    private Bitmap? _avatarBitmap;
    private string _relativeTimeLabel = "Недавно";
    private bool _isActiveStory;
    private Chat? _targetChat;

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string Initials { get => _initials; set => SetProperty(ref _initials, value); }
    public Bitmap? AvatarBitmap
    {
        get => _avatarBitmap;
        set
        {
            if (SetProperty(ref _avatarBitmap, value))
                OnPropertyChanged(nameof(HasAvatar));
        }
    }
    public bool HasAvatar => AvatarBitmap is not null;
    public string RelativeTimeLabel { get => _relativeTimeLabel; set => SetProperty(ref _relativeTimeLabel, value); }
    public bool IsActiveStory { get => _isActiveStory; set => SetProperty(ref _isActiveStory, value); }
    public Chat? TargetChat { get => _targetChat; set => SetProperty(ref _targetChat, value); }

    public static string FormatRelativeRussianTime(DateTime utcTime)
    {
        var now = DateTime.UtcNow;
        var span = now - utcTime;
        if (span.TotalSeconds < 60)
            return "Только что";
        if (span.TotalMinutes < 60)
        {
            var mins = Math.Max(1, (int)Math.Floor(span.TotalMinutes));
            return $"{mins} {Pluralize(mins, "минуту", "минуты", "минут")} назад";
        }
        if (span.TotalHours < 24 && now.ToLocalTime().Date == utcTime.ToLocalTime().Date)
        {
            var hrs = Math.Max(1, (int)Math.Floor(span.TotalHours));
            return $"{hrs} {Pluralize(hrs, "час", "часа", "часов")} назад";
        }

        var localDays = (now.ToLocalTime().Date - utcTime.ToLocalTime().Date).Days;
        if (localDays <= 1)
            return "Вчера";
        if (localDays < 7)
            return $"{localDays} {Pluralize(localDays, "день", "дня", "дней")} назад";
        if (localDays < 14)
            return "На прошлой неделе";
        if (localDays < 30)
        {
            var weeks = Math.Max(2, localDays / 7);
            return $"{weeks} {Pluralize(weeks, "неделю", "недели", "недель")} назад";
        }
        if (localDays < 365)
        {
            var months = Math.Max(1, localDays / 30);
            return $"{months} {Pluralize(months, "месяц", "месяца", "месяцев")} назад";
        }

        return utcTime.ToLocalTime().ToString("dd.MM.yyyy");
    }

    private static string Pluralize(int n, string one, string few, string many)
    {
        var mod100 = Math.Abs(n) % 100;
        var mod10 = mod100 % 10;
        if (mod100 is >= 11 and <= 19) return many;
        if (mod10 == 1) return one;
        if (mod10 is >= 2 and <= 4) return few;
        return many;
    }
}
