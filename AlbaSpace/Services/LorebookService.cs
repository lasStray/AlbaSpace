using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public static class LorebookService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Lorebook Parse(string json)
    {
        JsonNode root;
        try
        {
            root = JsonNode.Parse(json) ?? throw new InvalidDataException("Пустой JSON лорбука.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Некорректный JSON лорбука: {ex.Message}", ex);
        }

        var bookNode = root is JsonObject rootObject && rootObject["data"] is JsonObject data && data["character_book"] is JsonObject embedded
            ? embedded
            : root is JsonObject direct && direct["character_book"] is JsonObject characterBook
                ? characterBook
                : root;
        if (bookNode is not JsonObject book || book["entries"] is not (JsonArray or JsonObject))
            throw new InvalidDataException("Файл не содержит раздел entries лорбука.");

        var result = new Lorebook
        {
            Name = GetString(book, "name", "name", "Импортированный лорбук"),
            Description = GetString(book, "description", "description", string.Empty),
            IsEnabled = true,
            ScanDepth = Math.Clamp(GetInt(book, "scan_depth", "scanDepth", 4), 1, 200),
            TokenBudget = Math.Clamp(GetInt(book, "token_budget", "tokenBudget", 512), 1, 100000),
            RecursiveScanning = GetBool(book, "recursive_scanning", "recursiveScanning", false),
            IsGlobal = GetBool(book["extensions"] as JsonObject ?? new JsonObject(), "albaspace_global", "albaSpaceGlobal", true),
            MaxRecursionSteps = Math.Clamp(GetInt(book["extensions"] as JsonObject ?? new JsonObject(), "max_recursion_steps", "maxRecursionSteps", 2), 0, 20)
        };
        var bookExtensions = book["extensions"] as JsonObject ?? new JsonObject();
        var type = GetString(bookExtensions, "albaspace_type", "albaSpaceType", result.IsGlobal ? LorebookTypes.World : LorebookTypes.Character);
        result.Type = LorebookTypes.All.Contains(type, StringComparer.Ordinal) ? type : LorebookTypes.World;
        var boundCharactersNode = bookExtensions["albaspace_characters"] ?? bookExtensions["albaSpaceCharacters"];
        if (boundCharactersNode is JsonArray characterArray)
            result.SetBoundCharacterNames(characterArray.OfType<JsonValue>()
                .Where(node => node.TryGetValue<string>(out _))
                .Select(node => node.GetValue<string>()));
        else
        {
            var legacyCharacter = GetString(bookExtensions, "albaspace_character", "albaSpaceCharacter", string.Empty);
            if (!string.IsNullOrWhiteSpace(legacyCharacter))
                result.SetBoundCharacterNames([legacyCharacter]);
        }

        var entries = book["entries"];
        var indexedEntries = entries is JsonArray array
            ? array.Select((node, index) => (Key: index.ToString(), Node: node))
            : ((JsonObject)entries!).Select(pair => (Key: pair.Key, Node: pair.Value));
        foreach (var (key, node) in indexedEntries)
        {
            if (node is not JsonObject item)
                continue;
            var extensions = item["extensions"] as JsonObject ?? new JsonObject();
            var entry = new LorebookEntry
            {
                Id = GetInt(item, "uid", "id", ParseInt(key)),
                Comment = GetString(item, "comment", "comment", string.Empty),
                Keys = ReadStringList(item["key"] ?? item["keys"]),
                SecondaryKeys = ReadStringList(item["keysecondary"] ?? item["secondary_keys"] ?? item["secondaryKeys"]),
                Content = GetString(item, "content", "content", string.Empty),
                Enabled = GetBool(item, "enabled", "enabled", !GetBool(item, "disable", "disable", false)),
                Constant = GetBool(item, "constant", "constant", false),
                Selective = GetBool(item, "selective", "selective", true),
                SelectiveLogic = Math.Clamp(GetInt(item, "selectiveLogic", "selective_logic", 0), 0, 3),
                CaseSensitive = GetBool(item, "case_sensitive", "caseSensitive", GetBool(extensions, "case_sensitive", "caseSensitive", false)),
                WholeWords = GetBool(item, "match_whole_words", "matchWholeWords", GetBool(extensions, "match_whole_words", "matchWholeWords", false)),
                UseProbability = GetBool(item, "useProbability", "use_probability", GetBool(extensions, "use_probability", "useProbability", true)),
                InsertionOrder = GetInt(item, "order", "insertion_order", 100),
                Probability = Math.Clamp(GetInt(item, "probability", "probability", GetInt(extensions, "probability", "probability", 100)), 0, 100),
                Position = ReadPosition(item["position"] ?? extensions["position"]),
                Depth = Math.Clamp(GetInt(item, "depth", "depth", GetInt(extensions, "depth", "depth", 4)), 0, 50)
            };
            if (string.IsNullOrWhiteSpace(entry.Content) && string.IsNullOrWhiteSpace(entry.Keys))
                continue;
            result.Entries.Add(entry);
        }
        return result;
    }

    public static string Serialize(Lorebook book)
    {
        var entries = new JsonArray();
        foreach (var entry in book.Entries)
        {
            var keys = ToJsonArray(entry.Keys);
            var secondaryKeys = ToJsonArray(entry.SecondaryKeys);
            entries.Add(new JsonObject
            {
                ["uid"] = entry.Id,
                ["key"] = keys.DeepClone(),
                ["keysecondary"] = secondaryKeys.DeepClone(),
                ["comment"] = entry.Comment,
                ["content"] = entry.Content,
                ["constant"] = entry.Constant,
                ["selective"] = entry.Selective,
                ["selectiveLogic"] = Math.Clamp(entry.SelectiveLogic, 0, 3),
                ["order"] = entry.InsertionOrder,
                ["disable"] = !entry.Enabled,
                ["position"] = SerializePosition(entry.Position),
                ["extensions"] = new JsonObject
                {
                    ["depth"] = entry.Depth,
                    ["probability"] = entry.Probability,
                    ["use_probability"] = entry.UseProbability,
                    ["case_sensitive"] = entry.CaseSensitive,
                    ["match_whole_words"] = entry.WholeWords
                }
            });
        }

        var bookJson = new JsonObject
        {
            ["name"] = book.Name,
            ["description"] = book.Description,
            ["scan_depth"] = book.ScanDepth,
            ["token_budget"] = book.TokenBudget,
            ["recursive_scanning"] = book.RecursiveScanning,
            ["extensions"] = new JsonObject
            {
                ["max_recursion_steps"] = book.MaxRecursionSteps,
                ["albaspace_global"] = book.IsGlobal,
                ["albaspace_type"] = book.Type,
                ["albaspace_character"] = book.BoundCharacterName,
                ["albaspace_characters"] = new JsonArray(book.BoundCharacterNames.Select(name => (JsonNode?)JsonValue.Create(name)).ToArray())
            },
            ["entries"] = entries
        };
        return bookJson.ToJsonString(JsonOptions);
    }

    public static IReadOnlyList<PromptInjection> Activate(
        IEnumerable<Lorebook> books,
        IReadOnlyList<Message> history,
        string? characterName = null,
        ChatMacroContext macroContext = default)
    {
        var injections = new List<PromptInjection>();
        foreach (var book in books.Where(item => item.IsEnabled &&
                     (item.Type != LorebookTypes.Character || (!string.IsNullOrWhiteSpace(characterName) &&
                      item.BoundCharacterNames.Contains(characterName.Trim(), StringComparer.OrdinalIgnoreCase)))))
        {
            var context = string.Join("\n", history
                .Where(message => !message.IsHiddenFromContext && !string.IsNullOrWhiteSpace(message.Content))
                .TakeLast(Math.Clamp(book.ScanDepth, 1, 200))
                .Select(message => NormalizeScanText(ChatMacroProcessor.Apply(message.Content, macroContext))));
            var activated = new HashSet<LorebookEntry>();
            var accepted = new List<LorebookEntry>();
            var recursionBuffer = new List<string>();
            var usedTokens = 0;
            var budget = Math.Max(0, book.TokenBudget);
            var steps = book.RecursiveScanning ? Math.Clamp(book.MaxRecursionSteps, 0, 20) : 0;

            for (var depth = 0; depth <= steps; depth++)
            {
                var scanText = depth == 0 ? context : string.Join("\n", recursionBuffer);
                if (depth > 0 && string.IsNullOrWhiteSpace(scanText))
                    break;

                var candidates = book.Entries
                    .Where(entry => entry.Enabled && !activated.Contains(entry))
                    .Where(entry => entry.Constant || Matches(entry, scanText, macroContext))
                    .OrderByDescending(entry => entry.InsertionOrder)
                    .ThenBy(entry => entry.Id)
                    .ToList();

                var addedAtThisDepth = false;
                foreach (var entry in candidates)
                {
                    if (entry.UseProbability && entry.Probability < 100 && Random.Shared.Next(100) >= entry.Probability)
                        continue;

                    var content = NormalizeScanText(ChatMacroProcessor.Apply(entry.Content, macroContext)).Trim();
                    var entryTokens = (int)Math.Ceiling(content.Length / 3.5);
                    if (entryTokens == 0 || usedTokens + entryTokens > budget)
                        break;

                    usedTokens += entryTokens;
                    activated.Add(entry);
                    accepted.Add(entry);
                    recursionBuffer.Add(content);
                    addedAtThisDepth = true;
                }

                if (!addedAtThisDepth)
                    break;
            }

            foreach (var group in accepted.GroupBy(item => (item.Position, item.Depth)))
            {
                var content = string.Join("\n\n", group.Select(item => item.Content.Trim()).Where(text => text.Length > 0));
                if (content.Length == 0)
                    continue;
                var position = group.Key.Position switch
                {
                    "at_depth" => 1,
                    "after_char" or "after_desc" => 3,
                    _ => 2
                };
                injections.Add(new PromptInjection("system", content, position, Math.Clamp(group.Key.Depth, 0, 50), $"Лорбук: {book.Name}"));
            }
        }
        return injections;
    }

    public static IReadOnlyList<LorebookEntry> PreviewMatches(Lorebook book, string scanText, ChatMacroContext macroContext = default) =>
        book.Entries.Where(entry => entry.Enabled && (entry.Constant || Matches(entry, NormalizeScanText(scanText), macroContext)))
            .OrderByDescending(entry => entry.InsertionOrder)
            .ThenBy(entry => entry.Id)
            .ToList();

    private static bool Matches(LorebookEntry entry, string text, ChatMacroContext macroContext)
    {
        var primaryKeys = SplitKeys(entry.Keys).ToList();
        if (primaryKeys.Count == 0 || !primaryKeys.Any(key => Contains(text, ChatMacroProcessor.Apply(key, macroContext), entry)))
            return false;
        if (!entry.Selective)
            return true;

        var secondaryKeys = SplitKeys(entry.SecondaryKeys).ToList();
        if (secondaryKeys.Count == 0)
            return true;

        var matches = secondaryKeys.Select(key => Contains(text, ChatMacroProcessor.Apply(key, macroContext), entry)).ToList();
        return Math.Clamp(entry.SelectiveLogic, 0, 3) switch
        {
            0 => matches.Any(match => match),
            1 => matches.Any(match => !match),
            2 => matches.All(match => !match),
            3 => matches.All(match => match),
            _ => false
        };
    }

    private static bool Contains(string text, string key, LorebookEntry entry)
    {
        key = NormalizeScanText(key).Trim();
        if (key.Length == 0 || text.Length == 0)
            return false;

        if (TryParseRegex(key, out var regex))
        {
            try { return regex.IsMatch(text); }
            catch (RegexMatchTimeoutException) { return false; }
        }

        var comparison = entry.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (!entry.WholeWords || key.Any(char.IsWhiteSpace))
            return text.Contains(key, comparison);

        var start = 0;
        while ((start = text.IndexOf(key, start, comparison)) >= 0)
        {
            var end = start + key.Length;
            if (IsBoundary(text, start - 1) && IsBoundary(text, end))
                return true;
            start = end;
        }
        return false;
    }

    private static bool TryParseRegex(string key, out Regex regex)
    {
        regex = null!;
        if (key.Length < 2 || key[0] != '/')
            return false;
        var closingSlash = key.LastIndexOf('/');
        if (closingSlash <= 0)
            return false;

        var flags = key[(closingSlash + 1)..];
        if (flags.Any(flag => flag is not ('i' or 'm' or 's' or 'u')))
            return false;

        var options = RegexOptions.CultureInvariant;
        if (flags.Contains('i')) options |= RegexOptions.IgnoreCase;
        if (flags.Contains('m')) options |= RegexOptions.Multiline;
        if (flags.Contains('s')) options |= RegexOptions.Singleline;
        try
        {
            regex = new Regex(key[1..closingSlash], options, TimeSpan.FromMilliseconds(100));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string NormalizeScanText(string? text) =>
        (text ?? string.Empty).Replace('\u2800', ' ');

    private static bool IsBoundary(string text, int index) =>
        index < 0 || index >= text.Length || !char.IsLetterOrDigit(text[index]) && text[index] != '_';

    private static IEnumerable<string> SplitKeys(string value) => value
        .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(key => key.Length > 0);

    private static JsonArray ToJsonArray(string value) => new(SplitKeys(value).Select(key => (JsonNode?)JsonValue.Create(key)).ToArray());

    private static string ReadStringList(JsonNode? node)
    {
        if (node is JsonArray array)
            return string.Join(", ", array.Select(item => item?.GetValue<string>()).Where(item => !string.IsNullOrWhiteSpace(item)));
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
            return text ?? string.Empty;
        return string.Empty;
    }

    private static string GetString(JsonObject node, string key, string alternate, string fallback) =>
        ReadValue(node, key, alternate) is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;

    private static int GetInt(JsonObject node, string key, string alternate, int fallback)
    {
        var value = ReadValue(node, key, alternate);
        if (value is JsonValue jsonValue && jsonValue.TryGetValue<int>(out var number)) return number;
        return value is JsonValue stringValue && stringValue.TryGetValue<string>(out var raw) && int.TryParse(raw, out number) ? number : fallback;
    }

    private static bool GetBool(JsonObject node, string key, string alternate, bool fallback)
    {
        var value = ReadValue(node, key, alternate);
        if (value is JsonValue jsonValue && jsonValue.TryGetValue<bool>(out var boolean)) return boolean;
        return value is JsonValue stringValue && stringValue.TryGetValue<string>(out var raw) && bool.TryParse(raw, out boolean) ? boolean : fallback;
    }

    private static string ReadPosition(JsonNode? value)
    {
        if (value is JsonValue jsonValue && jsonValue.TryGetValue<int>(out var numericPosition))
        {
            return numericPosition switch
            {
                1 or 3 or 6 => "after_char",
                4 => "at_depth",
                _ => "before_char"
            };
        }

        if (value is not JsonValue stringValue || !stringValue.TryGetValue<string>(out var position))
            return "before_char";

        return position?.Trim().ToLowerInvariant() switch
        {
            "after" or "after_char" or "after_desc" or "em_bottom" or "an_bottom" => "after_char",
            "at_depth" or "depth" => "at_depth",
            _ => "before_char"
        };
    }

    private static int SerializePosition(string position) => position switch
    {
        "after_char" => 1,
        "at_depth" => 4,
        _ => 0
    };

    private static JsonNode? ReadValue(JsonObject node, string key, string alternate) => node[key] ?? node[alternate];
    private static int ParseInt(string value) => int.TryParse(value, out var result) ? result : 0;
}
