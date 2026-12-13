using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

/// <summary>
/// Локальный движок программного сжатия текста и офлайн-экстрактивной суммаризации (0 затрат на API).
/// Снижает объём старых сообщений и воспоминаний на 35–65%, сохраняя факты, диалоги, имена и перемещения.
/// </summary>
public static class ProgrammaticTextCompressor
{
    private static readonly Regex MultiWhitespaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex MarkdownOrnamentRegex = new(@"[\*_~`#>]+", RegexOptions.Compiled);
    private static readonly Regex FillerRegex = new(
        @"(?i)(?<![\p{L}])(хм+|эм+|мм+|нуу+|ага+|угу+|кхм+|ох+|ах+|в общем|как бы|типа|знаешь ли|well,|um+|uh+|hmm+)(?![\p{L}])",
        RegexOptions.Compiled);
    private static readonly Regex SentenceSplitRegex = new(@"(?<=[\.\!\?\n])\s+", RegexOptions.Compiled);

    private static readonly Regex LocationTransitionRegex = new(
        @"(?i)(?:вош[её]л|вошла|вошли|вышел|вышла|вышли|приш[её]л|пришла|пришли|отправил(?:ся|ась|ись)|добрал(?:ся|ась|ись)|переш[её]л|перешла|перешли|оказал(?:ся|ась|ись)|вернул(?:ся|ась|ись)|прибыл(?:а|и)?|заш[её]л|зашла|зашли|moved to|entered|arrived at|went to|returned to|reached)\s+(?:в|во|на|к|ко|через|into|to|at)?\s*([«""]?[\p{L}\d\s\-]{3,42}[»""]?)",
        RegexOptions.Compiled);

    private static readonly string[] HighSignalMarkers =
    {
        "обеща", "клян", "секрет", "тайна", "ключ", "артефакт", "убил", "ранил", "нашёл", "нашла", "нашли",
        "узнал", "узнала", "договорил", "решил", "решила", "передал", "отдал", "украл", "покинул", "прибыл",
        "promise", "secret", "discovered", "found", "decided", "agreed", "killed", "wounded", "arrived", "left"
    };

    public static string Compress(string? text, CompressionLevel level, int? targetMaxChars = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        if (level == CompressionLevel.Off && (!targetMaxChars.HasValue || text.Length <= targetMaxChars.Value))
            return text.Trim();

        var cleaned = MarkdownOrnamentRegex.Replace(text, " ");
        cleaned = FillerRegex.Replace(cleaned, string.Empty);
        cleaned = MultiWhitespaceRegex.Replace(cleaned, " ").Trim();

        var keepRatio = level switch
        {
            CompressionLevel.Light => 0.78,
            CompressionLevel.Balanced => 0.56,
            CompressionLevel.Aggressive => 0.36,
            _ => 1.0
        };

        var budget = targetMaxChars ?? (int)Math.Max(140, Math.Round(cleaned.Length * keepRatio));
        if (cleaned.Length <= budget)
            return cleaned;

        var sentences = SentenceSplitRegex
            .Split(cleaned)
            .Select(s => s.Trim())
            .Where(s => s.Length >= 8)
            .ToList();

        if (sentences.Count <= 1)
            return TruncateCleanly(cleaned, budget);

        // Частотный словарь стеммов внутри блока для TF-оценки информативности
        var allStems = MemoryEmbeddingService.TokenizeAndStem(cleaned);
        var freq = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in allStems)
            freq[s] = freq.TryGetValue(s, out var c) ? c + 1 : 1;

        var scored = new List<(int Index, string Sentence, double Score)>(sentences.Count);
        for (var i = 0; i < sentences.Count; i++)
        {
            var sent = sentences[i];
            var stems = MemoryEmbeddingService.TokenizeAndStem(sent);
            double score = 0;

            if (stems.Count > 0)
            {
                // Редкие информативные слова весят больше шаблонных повторов
                score += stems.Distinct().Sum(st => 1.0 / Math.Sqrt(freq.GetValueOrDefault(st, 1))) / Math.Sqrt(stems.Count);
            }

            // Бонус за первую и последнюю фразы (завязка и итог реплики)
            if (i == 0) score += 0.9;
            if (i == sentences.Count - 1) score += 0.7;

            // Бонус за диалог, имена собственные, цифры и маркеры сюжетных действий
            if (sent.Contains('«') || sent.Contains('"') || sent.Contains('—')) score += 0.55;
            if (sent.Any(char.IsDigit)) score += 0.35;
            if (LocationTransitionRegex.IsMatch(sent)) score += 1.25;

            var lower = sent.ToLowerInvariant();
            if (HighSignalMarkers.Any(marker => lower.Contains(marker, StringComparison.Ordinal)))
                score += 1.1;

            scored.Add((i, sent, score));
        }

        // Отбираем самые информативные предложения в пределах бюджета и восстанавливаем хронологию
        var picked = new List<(int Index, string Sentence)>();
        var usedChars = 0;
        foreach (var item in scored.OrderByDescending(x => x.Score))
        {
            var needed = item.Sentence.Length + (picked.Count > 0 ? 1 : 0);
            if (usedChars + needed > budget && picked.Count > 0)
                continue;

            picked.Add((item.Index, item.Sentence));
            usedChars += needed;
            if (usedChars >= budget)
                break;
        }

        if (picked.Count == 0)
            return TruncateCleanly(cleaned, budget);

        var ordered = picked.OrderBy(x => x.Index).Select(x => x.Sentence);
        return TruncateCleanly(string.Join(" ", ordered), budget + 32);
    }

    public static string ExtractLikelyLocation(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var matches = LocationTransitionRegex.Matches(text);
        if (matches.Count == 0)
            return string.Empty;

        var raw = matches[^1].Groups[1].Value.Trim(' ', '.', ',', ';', ':', '!', '?', '«', '»', '"');
        if (raw.Length < 3)
            return string.Empty;

        // Обрезаем хвост после запятой или союза
        var cutIdx = raw.IndexOfAny(new[] { ',', '.', ';', '!', '?', '\n' });
        if (cutIdx >= 3)
            raw = raw[..cutIdx].Trim();

        return raw.Length > 48 ? raw[..48].Trim() : raw;
    }

    /// <summary>
    /// Автономное локальное извлечение краткого саммари, фактов и узла дорожной карты
    /// без обращения к внешнему LLM API.
    /// </summary>
    public static OfflineConsolidationDraft BuildOfflineConsolidation(
        IReadOnlyList<Message> batch,
        string characterName,
        string userName,
        string previousLocation)
    {
        var charLabel = string.IsNullOrWhiteSpace(characterName) ? "Персонаж" : characterName.Trim();
        var userLabel = string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim();

        var sb = new StringBuilder();
        foreach (var msg in batch)
        {
            var speaker = msg.IsUser ? userLabel : charLabel;
            var compact = Compress(msg.Content, CompressionLevel.Aggressive, 180);
            if (!string.IsNullOrWhiteSpace(compact))
                sb.AppendLine($"{speaker}: {compact}");
        }

        var combinedRaw = string.Join("\n", batch.Select(m => m.Content));
        var shortSummary = Compress(sb.ToString(), CompressionLevel.Balanced, 420);
        var detectedLocation = ExtractLikelyLocation(combinedRaw);
        var effectiveLocation = string.IsNullOrWhiteSpace(detectedLocation) ? previousLocation : detectedLocation;

        var facts = new List<(string Title, string Content, MemoryTier Tier, double Importance, string Keywords)>();
        var sentences = SentenceSplitRegex.Split(combinedRaw)
            .Select(s => MultiWhitespaceRegex.Replace(MarkdownOrnamentRegex.Replace(s, " "), " ").Trim())
            .Where(s => s.Length is >= 24 and <= 260)
            .ToList();

        foreach (var sent in sentences)
        {
            var lower = sent.ToLowerInvariant();
            if (HighSignalMarkers.Any(m => lower.Contains(m, StringComparison.Ordinal)))
            {
                var tier = lower.Contains("обеща") || lower.Contains("клян") || lower.Contains("договорил")
                    ? MemoryTier.Relationship
                    : MemoryTier.LongTerm;
                var title = TruncateCleanly(sent, 54);
                var kw = KeywordRuleEngine.ExtractAutoKeywords(sent, 5);
                facts.Add((title, sent, tier, 0.76, kw));
                if (facts.Count >= 3)
                    break;
            }
        }

        var hasMove = !string.IsNullOrWhiteSpace(detectedLocation) &&
                      !string.Equals(detectedLocation, previousLocation, StringComparison.OrdinalIgnoreCase);

        var roadmapTitle = hasMove
            ? $"Переход: {detectedLocation}"
            : $"События #{batch[0].SequenceNumber}–#{batch[^1].SequenceNumber}";

        var roadmapEventType = hasMove
            ? RoadmapEventType.Movement
            : (facts.Any(f => f.Tier == MemoryTier.Relationship) ? RoadmapEventType.Promise : RoadmapEventType.Event);

        return new OfflineConsolidationDraft(
            ShortSummary: shortSummary,
            LocationFrom: hasMove ? previousLocation : string.Empty,
            LocationTo: effectiveLocation,
            Participants: $"{userLabel}, {charLabel}",
            RoadmapTitle: roadmapTitle,
            RoadmapSummary: Compress(shortSummary, CompressionLevel.Balanced, 220),
            RoadmapEventType: roadmapEventType,
            Keywords: KeywordRuleEngine.ExtractAutoKeywords(combinedRaw, 7),
            Facts: facts);
    }

    private static string TruncateCleanly(string text, int maxChars)
    {
        if (text.Length <= maxChars)
            return text;

        var cut = text.LastIndexOf(' ', Math.Min(maxChars, text.Length - 1));
        if (cut < maxChars / 2)
            cut = maxChars;
        return text[..cut].TrimEnd(' ', ',', ';', ':') + "…";
    }
}

public sealed record OfflineConsolidationDraft(
    string ShortSummary,
    string LocationFrom,
    string LocationTo,
    string Participants,
    string RoadmapTitle,
    string RoadmapSummary,
    RoadmapEventType RoadmapEventType,
    string Keywords,
    List<(string Title, string Content, MemoryTier Tier, double Importance, string Keywords)> Facts);
