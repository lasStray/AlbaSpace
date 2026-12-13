using System;
using System.Collections.Generic;

namespace AlbaSpace.Models;

/// <summary>Диагностическая запись о сработавшем элементе памяти или Data-Bank в последнем запросе.</summary>
public sealed record MemoryRecallTraceItem(
    string SourceKind,
    string Title,
    double Score,
    string Reason,
    int TokensUsed);

/// <summary>Итог сборки когнитивной памяти перед отправкой запроса в основную модель.</summary>
public sealed class MemoryContextResult
{
    public string CompiledMemoryBlock { get; init; } = string.Empty;
    public string InjectionRole { get; init; } = "system";
    public int InjectionPosition { get; init; } = 1;
    public int InjectionDepth { get; init; } = 4;

    /// <summary>Отдельная инъекция Data-Bank (если включён режим SeparateDataBankInjection в стиле VectorStorage).</summary>
    public string SeparateDataBankBlock { get; init; } = string.Empty;
    public string DataBankInjectionRole { get; init; } = "system";
    public int DataBankInjectionPosition { get; init; } = 1;
    public int DataBankInjectionDepth { get; init; } = 5;
    public int DataBankBlockTokens { get; init; }
    public bool HasSeparateDataBank => !string.IsNullOrWhiteSpace(SeparateDataBankBlock);

    public List<Message> OptimizedHistory { get; init; } = new();
    public int OriginalHistoryTokens { get; init; }
    public int OptimizedHistoryTokens { get; init; }
    public int MemoryBlockTokens { get; init; }
    public int HiddenMessagesCount { get; init; }
    public int EstimatedTokensSaved => Math.Max(0, OriginalHistoryTokens - (OptimizedHistoryTokens + MemoryBlockTokens + DataBankBlockTokens));
    public List<int> RecalledMemoryIds { get; init; } = new();
    public List<int> PopupTriggeredMemoryIds { get; init; } = new();
    public List<string> MultiQueriesUsed { get; init; } = new();
    public List<MemoryRecallTraceItem> Traces { get; init; } = new();
    public bool WasApplied => !string.IsNullOrWhiteSpace(CompiledMemoryBlock) || HasSeparateDataBank || OptimizedHistoryTokens < OriginalHistoryTokens || HiddenMessagesCount > 0;
}

/// <summary>Предпросмотр точного промпта, который будет отправлен модели автосаммаризации памяти.</summary>
public sealed record SummarizerPromptPreview(
    string ModeLabel,
    string ProfileLabel,
    string ModelName,
    double Temperature,
    int MaxTokens,
    int BatchMessageCount,
    bool IsProgrammaticOnly,
    string SystemPrompt,
    string UserPrompt,
    int EstimatedTokens);

/// <summary>Результат цикла обновления памяти (саммари + извлечение фактов + дорожная карта + промоушен/консолидация).</summary>
public sealed class MemoryConsolidationReport
{
    public bool WasExecuted { get; init; }
    public bool UsedLlmApi { get; init; }
    public string ModeUsedLabel { get; init; } = string.Empty;
    public int ProcessedMessages { get; init; }
    public int NewMemoriesAdded { get; init; }
    public int UpdatedMemoriesCount { get; init; }
    public int CorePromotedCount { get; init; }
    public int ConsolidatedCount { get; init; }
    public int NewRoadmapNodesAdded { get; init; }
    public string CurrentLocation { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string? Warning { get; init; }
}
