using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public sealed class PromptContextState
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> Values => _values;
    public void Set(string key, string value) => _values[key] = value;
    public bool Remove(string key) => _values.Remove(key);
    public bool TryGetValue(string key, out string value) => _values.TryGetValue(key, out value!);
}

public sealed record PromptCompilationResult(string Text, PromptContextState Context, IReadOnlyList<string> Parts);

public sealed class PromptCompiler
{
    private static readonly Regex Placeholder = new(@"\{\{(context|selected):([^{}]+)\}\}", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private readonly IPromptMetadataProvider _metadataProvider;

    public PromptCompiler(IPromptMetadataProvider metadataProvider) => _metadataProvider = metadataProvider;

    public PromptCompilationResult Compile(IEnumerable<IPromptItem> source, string? basePrompt = null)
    {
        var hierarchy = PromptHierarchy.Build(source, _metadataProvider);
        var active = hierarchy.OrderedNodes
            .Where(node => node.Item.IsEnabled)
            .Select(node => new CompiledItem(node, _metadataProvider.GetMetadata(node.Item), _metadataProvider.RemoveMetadata(node.Item.Content)))
            .ToArray();
        var context = new PromptContextState();

        foreach (var item in active.Where(item => item.Metadata.Role == PromptItemRole.Switch))
        {
            foreach (var value in item.Metadata.SetValues)
                context.Set(value.Key, Render(value.Value, context, active));
            foreach (var key in item.Metadata.UnsetValues)
                context.Remove(key);
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(basePrompt))
            parts.Add(basePrompt.Trim());

        foreach (var item in active)
        {
            if (item.Metadata.Role is PromptItemRole.Container or PromptItemRole.Switch)
                continue;

            // Только модули с InjectionPosition == 0 и Role == "system" входят в базовый системный промпт
            if (item.Node.Item is PromptModule pm && (pm.InjectionPosition != 0 || !string.Equals(pm.Role, "system", StringComparison.OrdinalIgnoreCase)))
                continue;

            var text = Render(item.Content, context, active).Trim();
            if (!string.IsNullOrWhiteSpace(text))
            {
                var title = Regex.Replace(item.Node.Item.Name.Trim(), @"^\s*#{1,6}\s*", string.Empty);
                var heading = item.Node.Item.Name.TrimStart().StartsWith("#", StringComparison.Ordinal)
                    ? new string('#', item.Node.Level)
                    : "##";
                parts.Add(string.IsNullOrWhiteSpace(title) ? text : $"{heading} {title}\n{text}");
            }
        }

        return new PromptCompilationResult(string.Join(Environment.NewLine + Environment.NewLine, parts), context, parts);
    }

    public string RenderWithContext(string text, PromptContextState context, IEnumerable<IPromptItem>? source = null)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        IReadOnlyList<CompiledItem> active = Array.Empty<CompiledItem>();
        if (source is not null)
        {
            var hierarchy = PromptHierarchy.Build(source, _metadataProvider);
            active = hierarchy.OrderedNodes
                .Where(node => node.Item.IsEnabled)
                .Select(node => new CompiledItem(node, _metadataProvider.GetMetadata(node.Item), _metadataProvider.RemoveMetadata(node.Item.Content)))
                .ToArray();
        }

        return Render(text, context, active);
    }

    private static string Render(string text, PromptContextState context, IReadOnlyList<CompiledItem> active) =>
        Placeholder.Replace(text, match =>
        {
            var kind = match.Groups[1].Value;
            var key = match.Groups[2].Value.Trim();
            if (kind.Equals("context", StringComparison.OrdinalIgnoreCase))
                return context.TryGetValue(key, out var value) ? value : string.Empty;

            var selected = active.Where(item => item.Metadata.Role == PromptItemRole.Text
                && (string.Equals(item.Node.LogicalKey, key, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Metadata.ExclusiveGroup, key, StringComparison.OrdinalIgnoreCase)))
                .Select(item => item.Content.Trim())
                .Where(content => content.Length > 0);
            return string.Join(Environment.NewLine + Environment.NewLine, selected);
        });

    private sealed record CompiledItem(PromptTreeNode Node, PromptMetadata Metadata, string Content);
}
