using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public interface IPromptMetadataProvider
{
    PromptMetadata GetMetadata(IPromptItem item);
    string RemoveMetadata(string content);
    string UpdateMetadata(string content, PromptMetadata metadata, string promptText);
}

public sealed class PromptMetadataCommentProvider : IPromptMetadataProvider
{
    private static readonly Regex MetadataComment = new(
        @"<!--\s*prompt:(.*?)-->", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public PromptMetadata GetMetadata(IPromptItem item)
    {
        var values = ReadValues(item.Content, item.Name)
            .ToDictionary(pair => pair.Key, pair => Uri.UnescapeDataString(pair.Value), StringComparer.OrdinalIgnoreCase);

        var setValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in values.Where(pair => pair.Key.StartsWith("set.", StringComparison.OrdinalIgnoreCase)))
        {
            var key = pair.Key[4..].Trim();
            if (key.Length == 0)
                throw new FormatException($"Не задан ключ переменной в блоке «{item.Name}».");
            setValues[key] = pair.Value;
        }

        var role = ParseEnum(values, "role", PromptItemRole.Text);
        var groupMode = ParseEnum(values, "groupMode", PromptGroupMode.None);
        var hierarchyLevel = values.TryGetValue("level", out var levelText)
            ? int.Parse(levelText, System.Globalization.CultureInfo.InvariantCulture)
            : (int?)null;
        if (hierarchyLevel is < 1 or > 6)
            throw new FormatException($"Уровень вложенности блока «{item.Name}» должен быть от 1 до 6.");

        return new PromptMetadata
        {
            LogicalKey = values.GetValueOrDefault("key"),
            Category = values.GetValueOrDefault("category"),
            Icon = values.GetValueOrDefault("icon"),
            AccentColor = values.GetValueOrDefault("color"),
            Description = values.GetValueOrDefault("description"),
            Tags = SplitKeys(values.GetValueOrDefault("tags")),
            Role = role,
            ExclusiveGroup = values.GetValueOrDefault("group"),
            GroupMode = groupMode,
            Requires = SplitKeys(values.GetValueOrDefault("requires")),
            ConflictsWith = SplitKeys(values.GetValueOrDefault("conflicts")),
            SetValues = setValues,
            UnsetValues = SplitKeys(values.GetValueOrDefault("unset")),
            HierarchyLevel = hierarchyLevel
        };
    }

    public string RemoveMetadata(string content) => MetadataComment.Replace(content, string.Empty).Trim();

    public string UpdateMetadata(string content, PromptMetadata metadata, string promptText)
    {
        var values = ReadValues(content, "редактор");
        SetValue(values, "role", metadata.Role.ToString());
        SetValue(values, "groupMode", metadata.GroupMode == PromptGroupMode.PickOne ? PromptGroupMode.PickOne.ToString() : null);
        SetValue(values, "group", metadata.GroupMode == PromptGroupMode.PickOne ? metadata.ExclusiveGroup : null);
        SetValue(values, "requires", metadata.Requires.Count > 0 ? string.Join(',', metadata.Requires) : null);
        SetValue(values, "conflicts", metadata.ConflictsWith.Count > 0 ? string.Join(',', metadata.ConflictsWith) : null);
        SetValue(values, "tags", metadata.Tags.Count > 0 ? string.Join(',', metadata.Tags) : null);
        SetValue(values, "description", metadata.Description);

        foreach (var key in values.Keys.Where(key => key.StartsWith("set.", StringComparison.OrdinalIgnoreCase)).ToArray())
            values.Remove(key);
        foreach (var value in metadata.SetValues)
            SetValue(values, $"set.{value.Key}", value.Value);
        SetValue(values, "unset", metadata.UnsetValues.Count > 0 ? string.Join(',', metadata.UnsetValues) : null);

        var cleanedPrompt = RemoveMetadata(promptText);
        if (values.Count == 0)
            return cleanedPrompt;

        var directive = "<!-- prompt:" + string.Join("; ", values.Select(pair => $"{pair.Key}={pair.Value}")) + " -->";
        return string.IsNullOrWhiteSpace(cleanedPrompt)
            ? directive
            : directive + Environment.NewLine + Environment.NewLine + cleanedPrompt;
    }

    private static Dictionary<string, string> ReadValues(string content, string itemName)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in MetadataComment.Matches(content))
        {
            foreach (var part in match.Groups[1].Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var separator = part.IndexOf('=');
                if (separator <= 0)
                    throw new FormatException($"Некорректное правило промпта в блоке «{itemName}»: {part}");
                values[part[..separator].Trim()] = part[(separator + 1)..].Trim();
            }
        }
        return values;
    }

    private static void SetValue(IDictionary<string, string> values, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            values.Remove(key);
        else
            values[key] = Uri.EscapeDataString(value.Trim());
    }

    private static T ParseEnum<T>(IReadOnlyDictionary<string, string> values, string key, T fallback) where T : struct, Enum
    {
        if (!values.TryGetValue(key, out var value))
            return fallback;
        if (Enum.TryParse<T>(value, true, out var parsed) && Enum.IsDefined(typeof(T), parsed))
            return parsed;
        throw new FormatException($"Неизвестное значение «{value}» для правила {key}.");
    }

    private static IReadOnlyList<string> SplitKeys(string? value) => string.IsNullOrWhiteSpace(value)
        ? []
        : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
