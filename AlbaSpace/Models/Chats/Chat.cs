using CommunityToolkit.Mvvm.ComponentModel;
using Avalonia.Media.Imaging;
using HarfBuzzSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AlbaSpace.Models;

public partial class Chat : ObservableObject
{
    public int Id { get; set; }

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isFavorite;

    [ObservableProperty]
    private string _characterName = "Ассистент";

    [ObservableProperty]
    private string _avatarInitials = "AS";

    [ObservableProperty]
    private string _updatedAt = string.Empty;

    [ObservableProperty]
    private string _bio = string.Empty;

    [ObservableProperty]
    private string _characterDescription = string.Empty;

    [ObservableProperty]
    private string _age = string.Empty;

    [ObservableProperty]
    private string _sex = string.Empty;

    [ObservableProperty]
    private string _gender = string.Empty;

    [ObservableProperty]
    private string _mainGenre = string.Empty;

    [ObservableProperty]
    private string _tags = "roleplay, assistant";

    [ObservableProperty]
    private string _firstMessage = string.Empty;

    // JSON-массив альтернативных приветствий (первое сообщение = FirstMessage).
    [ObservableProperty]
    private string _alternateGreetings = string.Empty;

    [ObservableProperty]
    private string _avatarPath = string.Empty;

    [ObservableProperty]
    private Bitmap? _avatarBitmap;

    [ObservableProperty]
    private int _tokenCount;

    [ObservableProperty]
    private string _lastMessagePreview = string.Empty;

    [ObservableProperty]
    private int _messageCount;

    public DateTime CreatedAt { get; set; }
    public bool HasAvatar => AvatarBitmap is not null;
    public string LastMessageLabel => string.IsNullOrWhiteSpace(LastMessagePreview)
        ? "Пока нет сообщений"
        : LastMessagePreview;

    partial void OnAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasAvatar));

    public string StatusColor => "#2B2B2B";
    public string FavoriteGlyph => IsFavorite ? "★" : "☆";

    public string[] TagList =>
        (Tags ?? string.Empty)
        .Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(t => !string.IsNullOrWhiteSpace(t))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public string DisplayInitials
    {
        get
        {
            var source = string.IsNullOrWhiteSpace(CharacterName) || CharacterName == "Ассистент"
                ? Title
                : CharacterName;

            if (string.IsNullOrWhiteSpace(source) || source == "Ассистент")
                return "AS";

            foreach (var ch in source.Trim())
            {
                if (char.IsLetterOrDigit(ch))
                    return char.ToUpperInvariant(ch).ToString();
            }

            return "AS";
        }
    }

    public string FormattedTime
    {
        get
        {
            if (DateTime.TryParse(UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
            {
                return dt.ToLocalTime().ToString("HH:mm");
            }

            return CreatedAt.ToLocalTime().ToString("HH:mm");
        }
    }

    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(DisplayInitials));
    partial void OnCharacterNameChanged(string value) => OnPropertyChanged(nameof(DisplayInitials));
    partial void OnIsSelectedChanged(bool value) => OnPropertyChanged(nameof(StatusColor));
    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteGlyph));
    partial void OnUpdatedAtChanged(string value) => OnPropertyChanged(nameof(FormattedTime));
    partial void OnAlternateGreetingsChanged(string value) => OnPropertyChanged(nameof(HasAlternateGreetings));

    public bool HasAlternateGreetings => !string.IsNullOrWhiteSpace(AlternateGreetings)
        && AlternateGreetings != "[]";
    partial void OnLastMessagePreviewChanged(string value) => OnPropertyChanged(nameof(LastMessageLabel));
    partial void OnTagsChanged(string value)
    {
        OnPropertyChanged(nameof(TagList));
    }
}
