using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace AlbaSpace.Services;

public sealed record KeywordMatchResult(
    bool Matched,
    bool IsSticky,
    double Weight,
    string MatchedClause);

/// <summary>
/// Ультра-гибкий движок правил ключевых слов для Блока Памяти и Data-Bank.
/// Поддерживает:
/// - ИЛИ: запятая «,» или «|» (таверна, трактир | кабак)
/// - И: «&» или «+» (ключ & сундук)
/// - ИСКЛЮЧЕНИЕ (НЕ): «!» или «-» (дракон & !игрушечный)
/// - Подстановки (wildcards): «*» (меч*, север*башн*)
/// - Точное слово: "сон" (не сработает на «персонаж»)
/// - Регулярные выражения: /шаблон/i
/// - Модификаторы прямо в строке: @60% (вероятность), ^1.8 (вес приоритета), ~10 (глубина сканирования сообщений)
/// - Cooldown (пауза повтора) и Sticky (удержание активности N ходов после срабатывания).
/// </summary>
public static class KeywordRuleEngine
{
    private static readonly Regex ProbabilityModifierRegex = new(@"@(\d{1,3})%", RegexOptions.Compiled);
    private static readonly Regex WeightModifierRegex = new(@"\^(\d+(?:[.,]\d+)?)", RegexOptions.Compiled);
    private static readonly Regex DepthModifierRegex = new(@"~(\d{1,3})", RegexOptions.Compiled);
    private static readonly Regex RegexLiteralRegex = new(@"^/(.+)/([a-zA-Z]*)$", RegexOptions.Compiled);
    private static readonly Regex WordExtractorRegex = new(@"[\p{L}\p{N}-]{3,}", RegexOptions.Compiled);

    public static KeywordMatchResult Evaluate(
        string? ruleExpression,
        IReadOnlyList<string> recentMessages,
        int defaultScanDepth,
        int currentTurn,
        int lastTriggeredTurn = -1000,
        int cooldownTurns = 0,
        int stickyTurns = 0,
        Random? rng = null)
    {
        if (string.IsNullOrWhiteSpace(ruleExpression) || recentMessages.Count == 0)
            return new KeywordMatchResult(false, false, 1.0, string.Empty);

        var cleaned = ruleExpression.Trim();

        // Извлекаем модификаторы @N%, ^W, ~D
        var probability = 100;
        var weight = 1.0;
        var scanDepth = Math.Max(1, defaultScanDepth);

        cleaned = ProbabilityModifierRegex.Replace(cleaned, m =>
        {
            if (int.TryParse(m.Groups[1].Value, out var p))
                probability = Math.Clamp(p, 1, 100);
            return string.Empty;
        });

        cleaned = WeightModifierRegex.Replace(cleaned, m =>
        {
            var raw = m.Groups[1].Value.Replace(',', '.');
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var w))
                weight = Math.Clamp(w, 0.1, 5.0);
            return string.Empty;
        });

        cleaned = DepthModifierRegex.Replace(cleaned, m =>
        {
            if (int.TryParse(m.Groups[1].Value, out var d))
                scanDepth = Math.Clamp(d, 1, 64);
            return string.Empty;
        });

        // Sticky: если воспоминание недавно активировалось и ещё держится в фокусе внимания
        var turnsSinceTrigger = currentTurn - lastTriggeredTurn;
        if (stickyTurns > 0 && lastTriggeredTurn >= 0 && turnsSinceTrigger > 0 && turnsSinceTrigger <= stickyTurns)
            return new KeywordMatchResult(true, true, weight * 0.9, $"Удержание ({turnsSinceTrigger}/{stickyTurns})");

        // Cooldown: защита от назойливого повторения каждый ход
        if (cooldownTurns > 0 && lastTriggeredTurn >= 0 && turnsSinceTrigger >= 0 && turnsSinceTrigger < cooldownTurns)
            return new KeywordMatchResult(false, false, weight, string.Empty);

        var startIndex = Math.Max(0, recentMessages.Count - scanDepth);
        var scanWindow = string.Join("\n", recentMessages.Skip(startIndex));
        if (string.IsNullOrWhiteSpace(scanWindow))
            return new KeywordMatchResult(false, false, weight, string.Empty);

        var normalizedWindow = scanWindow.ToLowerInvariant().Replace('ё', 'е');

        var orBranches = SplitOutsideQuotesAndRegex(cleaned, ',', '|');
        foreach (var branch in orBranches)
        {
            var trimmedBranch = branch.Trim();
            if (trimmedBranch.Length == 0)
                continue;

            if (EvaluateAndBranch(trimmedBranch, scanWindow, normalizedWindow))
            {
                if (probability < 100)
                {
                    var roll = (rng ?? Random.Shared).Next(1, 101);
                    if (roll > probability)
                        return new KeywordMatchResult(false, false, weight, string.Empty);
                }

                return new KeywordMatchResult(true, false, weight, trimmedBranch);
            }
        }

        return new KeywordMatchResult(false, false, weight, string.Empty);
    }

    public static string ExtractAutoKeywords(string? text, int maxKeywords = 6)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var candidates = new Dictionary<string, (string Display, double Score)>(StringComparer.OrdinalIgnoreCase);

        foreach (Match m in WordExtractorRegex.Matches(text))
        {
            var word = m.Value.Trim('-');
            if (word.Length < 4)
                continue;

            var lower = word.ToLowerInvariant().Replace('ё', 'е');
            var stem = MemoryEmbeddingService.StemWord(lower);
            if (stem.Length < 3)
                continue;

            // Имена собственные (с заглавной буквы не в начале текста) получают приоритет
            var isCapitalized = char.IsUpper(word[0]) && m.Index > 0;
            var baseBoost = (isCapitalized ? 2.4 : 1.0) + Math.Min(1.2, word.Length * 0.1);

            if (candidates.TryGetValue(stem, out var existing))
                candidates[stem] = (existing.Display, existing.Score + baseBoost * 0.65);
            else
                candidates[stem] = (isCapitalized ? word : (stem.Length >= 5 ? stem + "*" : lower), baseBoost);
        }

        return string.Join(", ",
            candidates.Values
                .OrderByDescending(x => x.Score)
                .Take(Math.Max(1, maxKeywords))
                .Select(x => x.Display));
    }

    private static bool EvaluateAndBranch(string branch, string rawWindow, string normalizedWindow)
    {
        var terms = SplitOutsideQuotesAndRegex(branch, '&', '+');
        var hasPositiveTerm = false;

        foreach (var rawTerm in terms)
        {
            var term = rawTerm.Trim();
            if (term.Length == 0)
                continue;

            var negated = false;
            if (term[0] is '!' or '-')
            {
                negated = true;
                term = term[1..].Trim();
                if (term.Length == 0)
                    continue;
            }
            else
            {
                hasPositiveTerm = true;
            }

            var termMatched = MatchSingleTerm(term, rawWindow, normalizedWindow);
            if (negated && termMatched)
                return false;
            if (!negated && !termMatched)
                return false;
        }

        return hasPositiveTerm;
    }

    private static bool MatchSingleTerm(string term, string rawWindow, string normalizedWindow)
    {
        // 1. Regex /pattern/flags
        var regexMatch = RegexLiteralRegex.Match(term);
        if (regexMatch.Success)
        {
            try
            {
                var pattern = regexMatch.Groups[1].Value;
                var flags = regexMatch.Groups[2].Value;
                var options = RegexOptions.CultureInvariant;
                if (flags.Contains('i', StringComparison.OrdinalIgnoreCase) || flags.Length == 0)
                    options |= RegexOptions.IgnoreCase;
                if (flags.Contains('m', StringComparison.OrdinalIgnoreCase))
                    options |= RegexOptions.Multiline;

                return Regex.IsMatch(rawWindow, pattern, options, TimeSpan.FromMilliseconds(150));
            }
            catch
            {
                return false;
            }
        }

        // 2. Точное совпадение слова/фразы в кавычках "слово"
        if (term.Length >= 2 && term[0] == '"' && term[^1] == '"')
        {
            var exact = term[1..^1].Trim().ToLowerInvariant().Replace('ё', 'е');
            if (exact.Length == 0)
                return false;

            var pattern = $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(exact)}(?![\p{{L}}\p{{N}}])";
            return Regex.IsMatch(normalizedWindow, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }

        var normalizedTerm = term.ToLowerInvariant().Replace('ё', 'е');

        // 3. Подстановки с * (меч*, север*башн*)
        if (normalizedTerm.Contains('*'))
        {
            var escaped = Regex.Escape(normalizedTerm).Replace("\\*", @"[\p{L}\p{N}_-]*");
            var pattern = $@"(?<![\p{{L}}\p{{N}}]){escaped}";
            return Regex.IsMatch(normalizedWindow, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }

        // 4. Обычное вхождение или совпадение по русскому/английскому стемму для длинных слов
        if (normalizedWindow.Contains(normalizedTerm, StringComparison.Ordinal))
            return true;

        if (!normalizedTerm.Contains(' ') && normalizedTerm.Length >= 5)
        {
            var stem = MemoryEmbeddingService.StemWord(normalizedTerm);
            if (stem.Length >= 4 && normalizedWindow.Contains(stem, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static List<string> SplitOutsideQuotesAndRegex(string input, char sep1, char sep2)
    {
        var parts = new List<string>();
        var start = 0;
        var inQuotes = false;
        var inRegex = false;

        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (ch == '"' && !inRegex)
            {
                inQuotes = !inQuotes;
            }
            else if (ch == '/' && !inQuotes && (i == 0 || input[i - 1] != '\\'))
            {
                inRegex = !inRegex;
            }
            else if (!inQuotes && !inRegex && (ch == sep1 || ch == sep2))
            {
                parts.Add(input[start..i]);
                start = i + 1;
            }
        }

        if (start <= input.Length)
            parts.Add(input[start..]);

        return parts;
    }
}
