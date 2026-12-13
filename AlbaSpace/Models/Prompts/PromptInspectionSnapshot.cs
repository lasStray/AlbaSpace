using System;
using System.Collections.Generic;

namespace AlbaSpace.Models;

/// <summary>Одно конкретное сообщение из массива messages[], реально уходящего в LLM API.</summary>
public sealed class InspectedApiMessage
{
    public int OrderNumber { get; init; }
    public string Role { get; init; } = "system";
    public string SourceLabel { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
    public int TokenCount { get; init; }
    public int CharCount { get; init; }

    public string RoleUpper => Role.ToUpperInvariant();

    public string MetaLine => $"#{OrderNumber} · {SourceLabel} · ~{TokenCount:N0} ток. · {CharCount:N0} симв.";

    public string RoleAccentHex => Role.ToLowerInvariant() switch
    {
        "system" => "#7C5CFF",
        "assistant" => "#2FA38A",
        "user" => "#3E8ED0",
        _ => "#6E7B8B"
    };
}

/// <summary>Строка разбивки источников промпта (откуда именно пришли токены и что активно/отключено).</summary>
public sealed class PromptLayerBreakdownItem
{
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string StatusLabel { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public int TokenCount { get; init; }
    public double SharePercent { get; init; }
    public bool IsIncluded { get; init; } = true;
    public string PreviewText { get; init; } = string.Empty;

    public string TokenBadge => TokenCount > 0 ? $"~{TokenCount:N0} ток." : "0 ток.";
    public string ShareLabel => SharePercent > 0 ? $"{SharePercent:0.0}%" : "—";
    public string TokenShareLabel => $"{TokenBadge} · {ShareLabel}";
    public bool HasPreview => !string.IsNullOrWhiteSpace(PreviewText);
}

/// <summary>Полный предпросмотр реального HTTP-запроса /chat/completions, формируемого LlmClientService.</summary>
public sealed class PreparedLlmRequestPreview
{
    public string EndpointUrl { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public double Temperature { get; init; }
    public int? MaxResponseTokens { get; init; }
    public int MaxContextTokens { get; init; }
    public double? TopP { get; init; }
    public double? FrequencyPenalty { get; init; }
    public double? PresencePenalty { get; init; }
    public long? Seed { get; init; }
    public int VariantsCount { get; init; } = 1;
    public int TotalInputTokens { get; init; }
    public int TotalInputChars { get; init; }
    public int TotalHistoryCount { get; init; }
    public int IncludedHistoryCount { get; init; }
    public int DroppedHistoryCount => Math.Max(0, TotalHistoryCount - IncludedHistoryCount);
    public string RawJson { get; init; } = string.Empty;
    public string PlainTextTranscript { get; init; } = string.Empty;
    public string Warning { get; init; } = string.Empty;
    public List<InspectedApiMessage> Messages { get; init; } = new();
}
