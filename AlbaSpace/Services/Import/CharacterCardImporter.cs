using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public static class CharacterCardImporter
{
    private const int MaxMetadataBytes = 16 * 1024 * 1024;
    private static readonly byte[] PngSignature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    public static CharacterCardData Load(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
            return ParseJson(File.ReadAllText(path), path);

        if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
            return LoadPngCard(path);

        throw new NotSupportedException("Поддерживаются только PNG- и JSON-карточки.");
    }

    public static CharacterCardData ParseJson(string json, string sourcePath = "", string? avatarPathOverride = null)
    {
        using var document = JsonDocument.Parse(json);
        return ParseCard(document.RootElement, sourcePath, avatarPathOverride);
    }

    private static CharacterCardData LoadPngCard(string path)
    {
        var metadata = ReadPngTextChunks(path);
        foreach (var key in new[] { "ccv3", "chara", "ccv2", "character", "card" })
        {
            if (!metadata.TryGetValue(key, out var payload))
                continue;

            using var document = JsonDocument.Parse(DecodePayload(payload));
            return ParseCard(document.RootElement, path);
        }

        throw new InvalidDataException("В PNG не найдены метаданные карточки персонажа (ccv3 или chara).");
    }

    private static Dictionary<string, string> ReadPngTextChunks(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> signature = stackalloc byte[PngSignature.Length];
        stream.ReadExactly(signature);
        if (!signature.SequenceEqual(PngSignature))
            throw new InvalidDataException("Выбранный файл не является корректным PNG.");

        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var header = new byte[8];
        var crc = new byte[4];

        while (stream.Position < stream.Length)
        {
            if (stream.Length - stream.Position < header.Length)
                throw new InvalidDataException("PNG-файл поврежден: неполный заголовок блока.");

            stream.ReadExactly(header);
            var chunkLength = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0, 4));
            var chunkType = Encoding.ASCII.GetString(header, 4, 4);
            if (chunkLength > stream.Length - stream.Position - crc.Length)
                throw new InvalidDataException("PNG-файл содержит некорректный блок.");

            if (chunkType is "tEXt" or "iTXt" or "zTXt")
            {
                if (chunkLength > MaxMetadataBytes)
                    throw new InvalidDataException("PNG-метаданные карточки слишком велики.");

                var chunkData = new byte[(int)chunkLength];
                stream.ReadExactly(chunkData);
                var text = ReadPngText(chunkType, chunkData);
                if (text is not null)
                    metadata.TryAdd(text.Value.Key, text.Value.Value);
            }
            else
            {
                stream.Position += chunkLength;
            }

            stream.ReadExactly(crc);
            if (chunkType == "IEND")
                break;
        }

        return metadata;
    }

    private static KeyValuePair<string, string>? ReadPngText(string chunkType, byte[] chunkData)
    {
        var separator = Array.IndexOf(chunkData, (byte)0);
        if (separator <= 0)
            return null;

        var key = Encoding.Latin1.GetString(chunkData, 0, separator);
        var dataStart = separator + 1;
        string value;

        if (chunkType == "tEXt")
        {
            value = Encoding.Latin1.GetString(chunkData, dataStart, chunkData.Length - dataStart);
        }
        else if (chunkType == "zTXt")
        {
            if (chunkData.Length < dataStart + 1 || chunkData[dataStart] != 0)
                throw new InvalidDataException("PNG содержит неподдерживаемый zTXt-блок.");

            value = DecompressText(chunkData.AsSpan(dataStart + 1));
        }
        else
        {
            if (chunkData.Length < dataStart + 2)
                return null;

            var compressed = chunkData[dataStart] == 1;
            if (chunkData[dataStart] > 1 || chunkData[dataStart + 1] != 0)
                throw new InvalidDataException("PNG содержит неподдерживаемый iTXt-блок.");

            var languageEnd = Array.IndexOf(chunkData, (byte)0, dataStart + 2);
            if (languageEnd < 0)
                return null;
            var translatedKeywordEnd = Array.IndexOf(chunkData, (byte)0, languageEnd + 1);
            if (translatedKeywordEnd < 0)
                return null;

            var textBytes = chunkData.AsSpan(translatedKeywordEnd + 1);
            value = compressed
                ? DecompressText(textBytes)
                : Encoding.UTF8.GetString(textBytes);
        }

        return new KeyValuePair<string, string>(key, value);
    }

    private static string DecompressText(ReadOnlySpan<byte> compressedBytes)
    {
        using var input = new MemoryStream(compressedBytes.ToArray());
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = zlib.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > MaxMetadataBytes)
                throw new InvalidDataException("PNG-метаданные карточки слишком велики.");
            output.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static string DecodePayload(string payload)
    {
        var trimmed = payload.Trim();
        if (trimmed.StartsWith("{", StringComparison.Ordinal))
            return trimmed;

        var base64 = trimmed.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + ((4 - base64.Length % 4) % 4), '=');
        return Encoding.UTF8.GetString(Convert.FromBase64String(base64));
    }

    private static CharacterCardData ParseCard(JsonElement root, string sourcePath, string? avatarPathOverride = null)
    {
        var data = TryGetProperty(root, "data", out var nested) && nested.ValueKind == JsonValueKind.Object
            ? nested
            : root;

        var name = ReadText(data, "name", "character_name", "title", "world_name");
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("В карточке не указано имя персонажа.");

        var searchableText = string.Join(Environment.NewLine, new[]
        {
            ReadText(data, "description"),
            ReadText(data, "personality"),
            ReadText(data, "scenario"),
            ReadText(data, "creator_notes"),
            ReadText(data, "system_prompt"),
            ReadText(data, "post_history_instructions")
        }.Where(value => !string.IsNullOrWhiteSpace(value)));

        var fullName = ReadCardText(data, "full_name", "fullname", "character_full_name", "characterfullname", "real_name", "realname");
        if (string.IsNullOrWhiteSpace(fullName))
            fullName = ReadLabeledValue(searchableText, "фио", "полное имя", "имя персонажа", "full name", "fullname", "real name", "character name");

        var age = ReadCardText(data, "age");
        if (string.IsNullOrWhiteSpace(age))
            age = ReadLabeledValue(searchableText, "возраст", "age");

        var sex = ReadCardText(data, "sex", "biological_sex", "biologicalsex", "biological sex");
        if (string.IsNullOrWhiteSpace(sex))
            sex = ReadLabeledValue(searchableText, "пол", "биологический пол", "sex");

        var gender = ReadCardText(data, "gender");
        if (string.IsNullOrWhiteSpace(gender))
            gender = ReadLabeledValue(searchableText, "гендер", "gender");

        var genre = ReadCardText(data, "main_genre", "maingenre", "genre");
        if (string.IsNullOrWhiteSpace(genre))
            genre = ReadLabeledValue(searchableText, "жанр", "основной жанр", "genre");

        var avatarReference = ReadText(data, "avatar");
        var avatarPath = string.Empty;
        if (!string.IsNullOrWhiteSpace(avatarReference) && !Uri.TryCreate(avatarReference, UriKind.Absolute, out _))
        {
            var baseDirectory = string.IsNullOrWhiteSpace(sourcePath) ? null : Path.GetDirectoryName(sourcePath);
            if (baseDirectory is not null)
            {
                var candidatePath = Path.GetFullPath(avatarReference, baseDirectory);
                if (File.Exists(candidatePath))
                    avatarPath = candidatePath;
            }
        }

        return new CharacterCardData
        {
            Name = name.Trim(),
            FullName = fullName.Trim(),
            Description = ReadText(data, "description"),
            Personality = ReadText(data, "personality"),
            Scenario = ReadText(data, "scenario"),
            FirstMessage = ReadText(data, "first_mes", "first_message"),
            ExampleDialogue = ReadText(data, "mes_example", "example_dialogue"),
            CreatorNotes = ReadText(data, "creator_notes"),
            SystemPrompt = ReadText(data, "system_prompt"),
            PostHistoryInstructions = ReadText(data, "post_history_instructions"),
            AlternateGreetings = ReadStringArrayJson(data, "alternate_greetings", "alternateGreetings"),
            CharacterBookJson = TryGetProperty(data, "character_book", out var characterBook) && characterBook.ValueKind == JsonValueKind.Object
                ? characterBook.GetRawText()
                : null,
            Tags = ReadText(data, "tags"),
            Age = age.Trim(),
            Sex = sex.Trim(),
            Gender = gender.Trim(),
            Genre = genre.Trim(),
            AvatarPath = !string.IsNullOrWhiteSpace(avatarPathOverride) && File.Exists(avatarPathOverride)
                ? avatarPathOverride
                : avatarPath
        };
    }

    // Собирает alternate_greetings в JSON-массив строк (или пустую строку),
    // чтобы приветствия можно было надёжно разложить на плитки.
    private static string ReadStringArrayJson(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetProperty(element, name, out var value))
                continue;

            List<string>? items = null;
            if (value.ValueKind == JsonValueKind.Array)
            {
                items = value.EnumerateArray()
                    .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : item.ToString())
                    .Where(item => !string.IsNullOrWhiteSpace(item))
                    .ToList();
            }
            else if (value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                    items = new List<string> { text };
            }

            if (items is { Count: > 0 })
                return JsonSerializer.Serialize(items);
        }

        return string.Empty;
    }

    private static string ReadCardText(JsonElement element, params string[] names)
    {
        var value = ReadText(element, names);
        if (!string.IsNullOrWhiteSpace(value))
            return value;

        if (TryGetProperty(element, "extensions", out var extensions))
            return ReadNestedText(extensions, names);

        return string.Empty;
    }

    private static string ReadNestedText(JsonElement element, string[] names)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (names.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var value = ReadText(element, property.Name);
                    if (!string.IsNullOrWhiteSpace(value))
                        return value;
                }

                var nestedValue = ReadNestedText(property.Value, names);
                if (!string.IsNullOrWhiteSpace(nestedValue))
                    return nestedValue;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var nestedValue = ReadNestedText(item, names);
                if (!string.IsNullOrWhiteSpace(nestedValue))
                    return nestedValue;
            }
        }

        return string.Empty;
    }

    private static string ReadLabeledValue(string source, params string[] labels)
    {
        if (string.IsNullOrWhiteSpace(source))
            return string.Empty;

        var labelPattern = string.Join("|", labels.Select(Regex.Escape));
        var match = Regex.Match(
            source,
            $"(?im)^\\s*(?:[-*]\\s*)?(?:\\*\\*)?(?:{labelPattern})(?:\\*\\*)?\\s*[:：–—-]\\s*(.+?)\\s*$");
        return match.Success ? match.Groups[1].Value.Trim().Trim('*', '_', '`') : string.Empty;
    }

    private static string ReadText(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetProperty(element, name, out var value))
                continue;

            if (value.ValueKind == JsonValueKind.String)
                return value.GetString() ?? string.Empty;
            if (value.ValueKind == JsonValueKind.Array)
                return string.Join(", ", value.EnumerateArray()
                    .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : item.ToString())
                    .Where(item => !string.IsNullOrWhiteSpace(item)));
            if (value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                return value.ToString();
        }

        return string.Empty;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
