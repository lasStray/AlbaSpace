using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace AlbaSpace.Services;

/// <summary>Макросы SillyTavern: setvar/getvar/random/trim и комментарии. Выполняются последовательно.</summary>
public static class SillyTavernMacroProcessor
{
    private static readonly Regex Pattern = new(
        @"\{\{\s*(?:(setvar|addvar)::(?<n>[^:}]*)::(?<v>.*?)|getvar::(?<g>[^}]*?)|random::?(?<r>.*?)|(?<t>trim)|//.*?|(?<e>scenario|description|persona|summary|personality|mesExamples|lastMessage|idle_duration|input))\s*\}\}",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Random Rng = new();

    /// <summary>Значения {{description}}, {{scenario}}, {{persona}} и т. п. из текущего чата.</summary>
    public static Dictionary<string, string> Context { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static string Apply(string text, Dictionary<string, string>? vars = null)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("{{", StringComparison.Ordinal)) return text;
        vars ??= new Dictionary<string, string>(StringComparer.Ordinal);
        var result = Pattern.Replace(text, m =>
        {
            var key = m.Groups[1].Value;
            if (key.Length > 0)
            {
                var n = m.Groups["n"].Value.Trim();
                var v = m.Groups["v"].Value;
                if (key.Equals("addvar", StringComparison.OrdinalIgnoreCase))
                    vars[n] = (vars.TryGetValue(n, out var old) ? old : "") + v;
                else
                    vars[n] = v;
                return "";
            }

            if (m.Groups["g"].Success)
                return vars.TryGetValue(m.Groups["g"].Value.Trim(), out var val) ? val : "";
            if (m.Groups["r"].Success)
            {
                var options = m.Groups["r"].Value.Split(new[] { "::" }, StringSplitOptions.None);
                if (options.Length == 1) options = options[0].Split(',');
                return options.Length == 0 ? "" : options[Rng.Next(options.Length)].Trim();
            }

            return m.Groups["t"].Success ? "\u0001TRIM\u0001"
                : Context.TryGetValue(m.Groups["e"].Value, out var ctx) ? ctx : "";
        });

        // {{trim}} удаляет окружающие переводы строк
        result = Regex.Replace(result, @"\s*\u0001TRIM\u0001\s*", "");
        return Regex.Replace(result, @"\n{3,}", "\n\n");
    }
}
