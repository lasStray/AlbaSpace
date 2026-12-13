using System;
using System.Collections.Generic;
using System.Text.Json;

namespace AlbaSpace.Services;

public sealed class PromptConfigurationSnapshot
{
    public Dictionary<string, bool> States { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    public static PromptConfigurationSnapshot FromJson(string json) =>
        JsonSerializer.Deserialize<PromptConfigurationSnapshot>(json)
        ?? throw new FormatException("Слепок конфигурации промпта пуст или имеет неверный формат.");
}

public sealed record PromptSnapshotApplyReport(
    IReadOnlyList<string> MatchedKeys,
    IReadOnlyList<string> NewKeys,
    IReadOnlyList<string> StaleKeys,
    PromptStateChangeReport StateChanges);
