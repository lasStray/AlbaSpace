using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AlbaSpace.Services;

public sealed record InlineImageInstruction(
    string FullTag,
    string Prompt,
    string Style,
    string NegativePrompt,
    string AspectRatio,
    string ImageSize,
    string Quality,
    int? Steps,
    string Sampler,
    double? GuidanceScale,
    string SourceAttribute,
    int SourceValueStart,
    int SourceValueLength);

public static class InlineImageInstructionParser
{
    private const int MaxInstructionsPerMessage = 5;

    private static readonly Regex ImageTag = new(
        @"<img\b(?:""[^""]*""|'[^']*'|[^'""<>])*?>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private static readonly Regex Attribute = new(
        @"(?<name>[A-Za-z_:][A-Za-z0-9_:.-]*)\s*=\s*(?:""(?<double>[^""]*)""|'(?<single>[^']*)'|(?<unquoted>[^\s>]+))",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public static IReadOnlyList<InlineImageInstruction> FindPending(string? content)
    {
        if (string.IsNullOrEmpty(content))
            return Array.Empty<InlineImageInstruction>();

        var result = new List<InlineImageInstruction>();
        var scanPosition = 0;
        var insideFence = false;
        foreach (Match tagMatch in ImageTag.Matches(content))
        {
            for (var index = content.IndexOf("```", scanPosition, StringComparison.Ordinal);
                 index >= 0 && index < tagMatch.Index;
                 index = content.IndexOf("```", scanPosition, StringComparison.Ordinal))
            {
                insideFence = !insideFence;
                scanPosition = index + 3;
            }
            var tag = tagMatch.Value;
            if (insideFence || IsInsideInlineCode(content, tagMatch.Index))
                continue;
            var attributes = new Dictionary<string, Match>(StringComparer.OrdinalIgnoreCase);
            foreach (Match attributeMatch in Attribute.Matches(tag))
                attributes.TryAdd(attributeMatch.Groups["name"].Value, attributeMatch);

            if (!attributes.TryGetValue("data-iig-instruction", out var instructionAttribute) ||
                !attributes.TryGetValue("src", out var sourceAttribute))
                continue;

            var sourceGroup = GetValueGroup(sourceAttribute);
            var source = WebUtility.HtmlDecode(sourceGroup.Value).Trim();
            if (source != "[IMG:GEN]")
                continue;

            var instructionGroup = GetValueGroup(instructionAttribute);
            var json = WebUtility.HtmlDecode(instructionGroup.Value);
            if (!TryParseInstruction(json, out var instruction))
                continue;

            result.Add(instruction with
            {
                FullTag = tag,
                SourceAttribute = source,
                SourceValueStart = sourceGroup.Index,
                SourceValueLength = sourceGroup.Length
            });
            if (result.Count >= MaxInstructionsPerMessage)
                break;
            scanPosition = tagMatch.Index + tagMatch.Length;
        }

        return result;
    }

    private static bool IsInsideInlineCode(string content, int index)
    {
        var lineStart = content.LastIndexOf('\n', Math.Max(0, index - 1));
        var backtickCount = 0;
        for (var position = lineStart + 1; position < index; position++)
        {
            if (content[position] == '`') backtickCount++;
        }
        return backtickCount % 2 != 0;
    }

    public static string ReplaceSource(InlineImageInstruction instruction, string replacement)
    {
        var encoded = WebUtility.HtmlEncode(replacement);
        return instruction.FullTag.Remove(instruction.SourceValueStart, instruction.SourceValueLength)
            .Insert(instruction.SourceValueStart, encoded);
    }

    private static Group GetValueGroup(Match attributeMatch)
    {
        foreach (var groupName in new[] { "double", "single", "unquoted" })
        {
            var group = attributeMatch.Groups[groupName];
            if (group.Success)
                return group;
        }

        throw new FormatException("The image tag contains a malformed attribute.");
    }

    private static bool TryParseInstruction(string json, out InlineImageInstruction instruction)
    {
        instruction = new InlineImageInstruction(string.Empty, string.Empty, string.Empty, string.Empty,
            string.Empty, string.Empty, string.Empty, null, string.Empty, null, string.Empty, 0, 0);
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            var prompt = GetString(root, "prompt");
            if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 8000 || GetString(root, "style").Length > 500 ||
                GetString(root, "negative_prompt", "negativePrompt").Length > 2000)
                return false;

            instruction = instruction with
            {
                Prompt = prompt.Trim(),
                Style = GetString(root, "style").Trim(),
                NegativePrompt = GetString(root, "negative_prompt", "negativePrompt").Trim(),
                AspectRatio = GetString(root, "aspect_ratio", "aspectRatio").Trim(),
                ImageSize = GetString(root, "image_size", "imageSize").Trim(),
                Quality = GetString(root, "quality").Trim(),
                Steps = GetInt(root, "steps"),
                Sampler = GetString(root, "sampler").Trim(),
                GuidanceScale = GetDouble(root, "guidance_scale", "guidanceScale", "cfg_scale", "cfgScale")
            };
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string GetString(JsonElement root, params string[] names)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (names.Any(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase)) &&
                property.Value.ValueKind == JsonValueKind.String)
                return property.Value.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static int? GetInt(JsonElement root, string name)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase) &&
                property.Value.TryGetInt32(out var value))
                return Math.Clamp(value, 1, 150);
        }

        return null;
    }

    private static double? GetDouble(JsonElement root, params string[] names)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (names.Any(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase)) &&
                property.Value.TryGetDouble(out var value) && double.IsFinite(value))
                return Math.Clamp(value, 0, 50);
        }

        return null;
    }
}
