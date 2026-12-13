using System;
using System.Text.RegularExpressions;

namespace AlbaSpace.Services;

/// <summary>Подстановка {{user}} и {{char}} при отображении сообщений.</summary>
public static class ChatMacroProcessor
{
    private static readonly Regex Pattern = new(@"\{\{\s*(user|char)\s*\}\}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static string _userName = "";
    private static string _charName = "";

    public static event Action? Changed;

    public static string UserName { get => _userName; set => Set(ref _userName, value); }
    public static string CharName { get => _charName; set => Set(ref _charName, value); }

    private static void Set(ref string field, string? value)
    {
        value ??= "";
        if (field == value) return;
        field = value;
        Changed?.Invoke();
    }

    public static string Apply(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        return Pattern.Replace(text, m =>
        {
            var name = m.Groups[1].Value.Equals("user", StringComparison.OrdinalIgnoreCase) ? _userName : _charName;
            return string.IsNullOrWhiteSpace(name) ? m.Value : name;
        });
    }
}
