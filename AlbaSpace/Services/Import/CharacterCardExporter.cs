using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlbaSpace.Services;

public sealed record CharacterCardLorebookEntryDraft(
    string Keys,
    string Content,
    string Comment,
    bool Enabled);

public sealed record CharacterCardDraft(
    string Name,
    string Description,
    string FirstMessage,
    IReadOnlyList<string> AlternateGreetings,
    string Scenario,
    string SystemPrompt,
    string PostHistoryInstructions,
    string ExampleDialogue,
    string LorebookName,
    string? LorebookRawJson,
    IReadOnlyList<CharacterCardLorebookEntryDraft> LorebookEntries,
    string Personality = "",
    string CreatorNotes = "");

public sealed record SavedCharacterCardResult(string FilePath, string Json);

/// <summary>Сериализация и сохранение валидных карточек персонажей в формате SillyTavern CharaCard V2 (JSON).</summary>
public static class CharacterCardExporter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string GetCardsDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AlbaSpace",
        "cards");

    public static string BuildSafeFileName(string? name)
    {
        var raw = string.IsNullOrWhiteSpace(name) ? "character-card" : name.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(raw.Length);

        foreach (var ch in raw)
        {
            builder.Append(Array.IndexOf(invalid, ch) >= 0 || char.IsControl(ch) ? '_' : ch);
        }

        var sanitized = builder.ToString().Trim(' ', '.');
        return string.IsNullOrWhiteSpace(sanitized) ? "character-card" : sanitized;
    }

    /// <summary>Формирует и валидирует JSON-строку карточки персонажа по спецификации chara_card_v2.</summary>
    public static string SerializeToV2Json(CharacterCardDraft draft, string? avatarReference = null)
    {
        var name = draft.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("Введите название карточки персонажа.");

        var description = (draft.Description ?? string.Empty).Trim();
        var firstMessage = (draft.FirstMessage ?? string.Empty).Trim();
        var scenario = (draft.Scenario ?? string.Empty).Trim();
        var systemPrompt = (draft.SystemPrompt ?? string.Empty).Trim();
        var postHistory = (draft.PostHistoryInstructions ?? string.Empty).Trim();
        var exampleDialogue = (draft.ExampleDialogue ?? string.Empty).Trim();
        var avatar = string.IsNullOrWhiteSpace(avatarReference) ? "none" : avatarReference.Trim();

        var alternateGreetings = new JsonArray();
        foreach (var greeting in draft.AlternateGreetings)
        {
            var trimmed = greeting?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
                alternateGreetings.Add(trimmed);
        }

        var personality = (draft.Personality ?? string.Empty).Trim();
        var creatorNotes = (draft.CreatorNotes ?? string.Empty).Trim();

        var dataNode = new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["personality"] = personality,
            ["scenario"] = scenario,
            ["first_mes"] = firstMessage,
            ["mes_example"] = exampleDialogue,
            ["creator_notes"] = creatorNotes,
            ["system_prompt"] = systemPrompt,
            ["post_history_instructions"] = postHistory,
            ["alternate_greetings"] = alternateGreetings,
            ["tags"] = new JsonArray(),
            ["creator"] = string.Empty,
            ["character_version"] = "1.0",
            ["avatar"] = avatar,
            ["extensions"] = new JsonObject()
        };

        var characterBook = BuildCharacterBookNode(draft);
        if (characterBook is not null)
            dataNode["character_book"] = characterBook;

        var root = new JsonObject
        {
            ["spec"] = "chara_card_v2",
            ["spec_version"] = "2.0",
            ["name"] = name,
            ["description"] = description,
            ["personality"] = personality,
            ["scenario"] = scenario,
            ["first_mes"] = firstMessage,
            ["mes_example"] = exampleDialogue,
            ["data"] = dataNode
        };

        var json = root.ToJsonString(SerializerOptions);

        // Контрольная проверка валидности итогового JSON перед возвратом и записью.
        using var _ = JsonDocument.Parse(json);
        return json;
    }

    public static SavedCharacterCardResult SaveCardToLibrary(
        CharacterCardDraft draft,
        string? storedAvatarPath,
        string? overwritePath = null)
    {
        var json = SerializeToV2Json(draft, storedAvatarPath);
        var directory = GetCardsDirectory();
        Directory.CreateDirectory(directory);

        string path;
        if (!string.IsNullOrWhiteSpace(overwritePath) && IsInsideDirectory(overwritePath, directory))
        {
            path = Path.GetFullPath(overwritePath);
        }
        else
        {
            var baseName = BuildSafeFileName(draft.Name);
            path = Path.Combine(directory, $"{baseName}.json");
            var suffix = 2;
            while (File.Exists(path))
            {
                path = Path.Combine(directory, $"{baseName}-{suffix}.json");
                suffix++;
            }
        }

        File.WriteAllText(path, json, Utf8NoBom);
        return new SavedCharacterCardResult(path, json);
    }

    public static string? FindLatestCardPathByName(string? characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName))
            return null;

        var directory = GetCardsDirectory();
        if (!Directory.Exists(directory))
            return null;

        var target = characterName.Trim();
        try
        {
            var files = new DirectoryInfo(directory)
                .EnumerateFiles("*.json")
                .OrderByDescending(file => file.LastWriteTimeUtc);

            foreach (var file in files)
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file.FullName));
                    var root = doc.RootElement;
                    var scope = root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
                        ? data
                        : root;
                    if (scope.TryGetProperty("name", out var nameProp) &&
                        nameProp.ValueKind == JsonValueKind.String &&
                        string.Equals(nameProp.GetString()?.Trim(), target, StringComparison.OrdinalIgnoreCase))
                    {
                        return file.FullName;
                    }
                }
                catch
                {
                    // Пропускаем повреждённые или сторонние JSON-файлы в каталоге.
                }
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    public static (string NormalizedJson, string DetectedName, int EntryCount)? TryExtractCharacterBook(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        try
        {
            var node = JsonNode.Parse(File.ReadAllText(filePath)) as JsonObject;
            var book = node is null ? null : ExtractExplicitBookObject(node);
            if (book is null || book["entries"] is not (JsonArray or JsonObject))
                return null;

            var detectedName = book["name"]?.GetValueKind() == JsonValueKind.String
                ? book["name"]!.GetValue<string>().Trim()
                : Path.GetFileNameWithoutExtension(filePath);

            var count = book["entries"] switch
            {
                JsonArray arr => arr.Count,
                JsonObject obj => obj.Count,
                _ => 0
            };

            return (book.ToJsonString(SerializerOptions), detectedName, count);
        }
        catch
        {
            return null;
        }
    }

    public static Dictionary<string, string> ParseStructuredDescription(string? rawDescription)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(rawDescription))
            return result;

        string[] headings =
        [
            "Описание",
            "Характер",
            "Сценарий",
            "Примеры диалога",
            "Заметки автора",
            "Инструкция персонажа",
            "Инструкции после истории"
        ];

        var normalized = rawDescription.Replace("\r\n", "\n");
        var lines = normalized.Split('\n');
        string? currentKey = null;
        var buffer = new List<string>();
        var foundHeading = false;

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            var matchedHeading = trimmed.EndsWith(':')
                ? headings.FirstOrDefault(h => string.Equals(h, trimmed[..^1], StringComparison.OrdinalIgnoreCase))
                : null;

            if (matchedHeading is not null)
            {
                if (currentKey is not null)
                    result[currentKey] = string.Join(Environment.NewLine, buffer).Trim();
                else if (buffer.Any(l => !string.IsNullOrWhiteSpace(l)))
                    result["Описание"] = string.Join(Environment.NewLine, buffer).Trim();

                currentKey = matchedHeading;
                buffer.Clear();
                foundHeading = true;
            }
            else
            {
                buffer.Add(line);
            }
        }

        if (!foundHeading)
        {
            result["Описание"] = rawDescription.Trim();
            return result;
        }

        if (currentKey is not null)
            result[currentKey] = string.Join(Environment.NewLine, buffer).Trim();

        return result;
    }

    private static bool IsInsideDirectory(string path, string directory)
    {
        var fullDir = Path.GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return fullPath.StartsWith(fullDir, comparison);
    }

    private static JsonObject? ExtractExplicitBookObject(JsonObject root)
    {
        if (root["data"] is JsonObject dataObj && dataObj["character_book"] is JsonObject nestedBook)
            return nestedBook;

        if (root["character_book"] is JsonObject directBook)
            return directBook;

        return null;
    }

    public static void WriteJsonToFile(string filePath, string json)
    {
        using var _ = JsonDocument.Parse(json);
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(filePath, json, Utf8NoBom);
    }

    /// <summary>Проверяет JSON-файл лорбука (формат World Info или CharaCard V2 character_book) и извлекает нормализованный узел.</summary>
    public static (string NormalizedJson, string DetectedName, int EntryCount) ParseLorebookFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new FileNotFoundException("Файл лорбука не найден.", filePath);

        var raw = File.ReadAllText(filePath);
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(raw);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Файл не является корректным JSON: {ex.Message}");
        }

        if (parsed is not JsonObject rootObj)
            throw new InvalidDataException("Ожидался JSON-объект лорбука.");

        var bookObj = ExtractBookObject(rootObj);
        if (bookObj["entries"] is not (JsonArray or JsonObject))
            throw new InvalidDataException("В JSON лорбука отсутствует раздел \"entries\".");

        var detectedName = bookObj["name"]?.GetValueKind() == JsonValueKind.String
            ? bookObj["name"]!.GetValue<string>().Trim()
            : Path.GetFileNameWithoutExtension(filePath);

        var entryCount = bookObj["entries"] switch
        {
            JsonArray arr => arr.Count,
            JsonObject obj => obj.Count,
            _ => 0
        };

        return (bookObj.ToJsonString(SerializerOptions), detectedName, entryCount);
    }

    private static JsonObject ExtractBookObject(JsonObject root)
    {
        if (root["data"] is JsonObject dataObj && dataObj["character_book"] is JsonObject nestedBook)
            return nestedBook;

        if (root["character_book"] is JsonObject directBook)
            return directBook;

        return root;
    }

    private static JsonObject? BuildCharacterBookNode(CharacterCardDraft draft)
    {
        var lorebookName = (draft.LorebookName ?? string.Empty).Trim();
        var manualEntries = draft.LorebookEntries
            .Where(e => !string.IsNullOrWhiteSpace(e.Keys) || !string.IsNullOrWhiteSpace(e.Content) || !string.IsNullOrWhiteSpace(e.Comment))
            .ToList();

        JsonObject? book = null;
        if (!string.IsNullOrWhiteSpace(draft.LorebookRawJson))
        {
            book = JsonNode.Parse(draft.LorebookRawJson)?.AsObject();
        }

        if (book is null && string.IsNullOrWhiteSpace(lorebookName) && manualEntries.Count == 0)
            return null;

        book ??= new JsonObject
        {
            ["name"] = string.IsNullOrWhiteSpace(lorebookName) ? $"{draft.Name.Trim()} Lorebook" : lorebookName,
            ["description"] = string.Empty,
            ["scan_depth"] = 4,
            ["token_budget"] = 512,
            ["recursive_scanning"] = false,
            ["extensions"] = new JsonObject(),
            ["entries"] = new JsonArray()
        };

        if (!string.IsNullOrWhiteSpace(lorebookName))
            book["name"] = lorebookName;

        if (manualEntries.Count > 0)
        {
            var entriesArray = NormalizeEntriesToArray(book["entries"]);
            var nextId = entriesArray.Count;

            foreach (var entry in manualEntries)
            {
                var keys = new JsonArray();
                foreach (var key in (entry.Keys ?? string.Empty)
                    .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    keys.Add(key);
                }

                entriesArray.Add(new JsonObject
                {
                    ["id"] = nextId,
                    ["keys"] = keys,
                    ["secondary_keys"] = new JsonArray(),
                    ["comment"] = (entry.Comment ?? string.Empty).Trim(),
                    ["content"] = (entry.Content ?? string.Empty).Trim(),
                    ["constant"] = keys.Count == 0,
                    ["selective"] = false,
                    ["insertion_order"] = 100 + nextId,
                    ["enabled"] = entry.Enabled,
                    ["position"] = "before_char",
                    ["extensions"] = new JsonObject()
                });
                nextId++;
            }

            book["entries"] = entriesArray;
        }

        return book;
    }

    private static JsonArray NormalizeEntriesToArray(JsonNode? existing)
    {
        if (existing is JsonArray array)
            return array.DeepClone().AsArray();

        var normalized = new JsonArray();
        if (existing is JsonObject dict)
        {
            foreach (var pair in dict)
            {
                if (pair.Value is not null)
                    normalized.Add(pair.Value.DeepClone());
            }
        }

        return normalized;
    }
}
