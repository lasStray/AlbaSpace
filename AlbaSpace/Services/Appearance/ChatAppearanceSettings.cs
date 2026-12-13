using System;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.Services;

/// <summary>Настройки оформления центральной панели чата. Хранятся в JSON в LocalApplicationData.</summary>
public sealed partial class ChatAppearanceSettings : ObservableObject
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AlbaSpace", "chat-appearance.json");

    public static ChatAppearanceSettings Instance { get; } = Load();

    private bool _loading;

    [ObservableProperty] private double _chatWidth = 900;
    [ObservableProperty] private string _fontFamilyName = "";
    [ObservableProperty] private double _fontSize = 14.5;
    [ObservableProperty] private double _lineHeight = 22;
    [ObservableProperty] private string _textColor = "";
    [ObservableProperty] private string _italicColor = "#B9C8CDE1";
    [ObservableProperty] private string _boldColor = "";
    [ObservableProperty] private bool _italicEnabled = true;
    [ObservableProperty] private bool _boldEnabled = true;

    public IBrush? TextBrush => TryBrush(TextColor) ?? DefaultTextBrush();
    public IBrush? ItalicBrush => TryBrush(ItalicColor);
    public IBrush? BoldBrush => TryBrush(BoldColor);

    private static IBrush? DefaultTextBrush() =>
        Application.Current?.TryGetResource("Theme.ForegroundBrush", null, out var r) == true ? r as IBrush : null;

    private static IBrush? TryBrush(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        value = value.Trim();
        if (Color.TryParse(value, out var color) ||
            (!value.StartsWith('#') && Color.TryParse('#' + value, out color)))
            return new SolidColorBrush(color);
        return null;
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        switch (e.PropertyName)
        {
            case nameof(TextColor): OnPropertyChanged(nameof(TextBrush)); break;
            case nameof(ItalicColor): OnPropertyChanged(nameof(ItalicBrush)); break;
            case nameof(BoldColor): OnPropertyChanged(nameof(BoldBrush)); break;
        }

        if (!_loading)
            Save();
    }

    public void Reset()
    {
        ChatWidth = 900;
        FontFamilyName = "";
        FontSize = 14.5;
        LineHeight = 22;
        TextColor = "";
        ItalicColor = "#B9C8CDE1";
        BoldColor = "";
        ItalicEnabled = true;
        BoldEnabled = true;
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new Dto(
                ChatWidth, FontSize, LineHeight, FontFamilyName, TextColor, ItalicColor, BoldColor, ItalicEnabled, BoldEnabled)));
        }
        catch
        {
            // Настройки оформления не критичны.
        }
    }

    private static ChatAppearanceSettings Load()
    {
        var result = new ChatAppearanceSettings { _loading = true };
        try
        {
            if (File.Exists(FilePath) &&
                JsonSerializer.Deserialize<Dto>(File.ReadAllText(FilePath)) is { } d)
            {
                result.ChatWidth = d.ChatWidth;
                result.FontSize = d.FontSize;
                result.FontFamilyName = d.FontFamilyName ?? "";
                result.LineHeight = d.LineHeight;
                result.TextColor = d.TextColor ?? "";
                result.ItalicColor = d.ItalicColor ?? "";
                result.BoldColor = d.BoldColor ?? "";
                result.ItalicEnabled = d.ItalicEnabled;
                result.BoldEnabled = d.BoldEnabled;
            }
        }
        catch
        {
        }

        result._loading = false;
        return result;
    }

    private sealed record Dto(
        double ChatWidth, double FontSize, double LineHeight, string? FontFamilyName,
        string? TextColor, string? ItalicColor, string? BoldColor,
        bool ItalicEnabled, bool BoldEnabled);
}
