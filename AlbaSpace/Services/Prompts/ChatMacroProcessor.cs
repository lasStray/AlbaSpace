using System.Text.RegularExpressions;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

/// <summary>Подстановка {{user}} и {{char}} из контекста конкретного чата.</summary>
public static class ChatMacroProcessor
{
    private static readonly Regex Pattern = new(@"\{\{\s*(user|char)\s*\}\}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Apply(string? text, ChatMacroContext context)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        return Pattern.Replace(text, m =>
        {
            var name = m.Groups[1].Value.Equals("user", System.StringComparison.OrdinalIgnoreCase)
                ? context.UserName
                : context.CharacterName;
            return string.IsNullOrWhiteSpace(name) ? m.Value : name;
        });
    }
}
