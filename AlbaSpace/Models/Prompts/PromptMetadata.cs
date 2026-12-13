using System.Collections.Generic;

namespace AlbaSpace.Models;

public enum PromptItemRole
{
    Container,
    Text,
    Switch,
    Resolver
}

public enum PromptGroupMode
{
    None,
    PickOne
}

public sealed class PromptMetadata
{
    public string? LogicalKey { get; init; }
    public string? Category { get; init; }
    public string? Icon { get; init; }
    public string? AccentColor { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    public PromptItemRole Role { get; init; } = PromptItemRole.Text;
    public string? ExclusiveGroup { get; init; }
    public PromptGroupMode GroupMode { get; init; }
    public IReadOnlyList<string> Requires { get; init; } = [];
    public IReadOnlyList<string> ConflictsWith { get; init; } = [];
    public IReadOnlyDictionary<string, string> SetValues { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<string> UnsetValues { get; init; } = [];
    public int? HierarchyLevel { get; init; }
}
