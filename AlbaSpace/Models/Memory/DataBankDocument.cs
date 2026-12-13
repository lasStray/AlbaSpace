using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.Models;

/// <summary>Документ в Data-Bank (лор, заметки, файлы, правила мира), автоматически индексируемый в векторное хранилище.</summary>
public partial class DataBankDocument : ObservableObject
{
    public int Id { get; set; }
    public int? ChatId { get; set; }
    public string CharacterName { get; set; } = string.Empty;

    [ObservableProperty] private MemoryScope _scope = MemoryScope.Chat;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _sourceFileName = string.Empty;
    [ObservableProperty] private string _content = string.Empty;
    [ObservableProperty] private string _keywords = string.Empty;
    [ObservableProperty] private bool _isEnabled = true;
    [ObservableProperty] private int _chunkCount;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public string ScopeLabel => Scope switch
    {
        MemoryScope.Global => "Глобальный",
        MemoryScope.Character => "Персонаж",
        _ => "Этот чат"
    };

    public string MetaSummary => $"{ScopeLabel} · Чанков: {ChunkCount} · ~{(int)Math.Ceiling(Content.Length / 3.5)} ток.";
    public bool HasKeywords => !string.IsNullOrWhiteSpace(Keywords);

    partial void OnScopeChanged(MemoryScope value)
    {
        OnPropertyChanged(nameof(ScopeLabel));
        OnPropertyChanged(nameof(MetaSummary));
    }

    partial void OnChunkCountChanged(int value) => OnPropertyChanged(nameof(MetaSummary));
    partial void OnContentChanged(string value) => OnPropertyChanged(nameof(MetaSummary));
    partial void OnKeywordsChanged(string value) => OnPropertyChanged(nameof(HasKeywords));
}

/// <summary>Проиндексированный фрагмент документа Data-Bank с вектором и ключевыми словами.</summary>
public sealed class DataBankChunk
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = string.Empty;
    public string CompressedContent { get; set; } = string.Empty;
    public string Keywords { get; set; } = string.Empty;
    public string EmbeddingModel { get; set; } = string.Empty;
    public byte[]? EmbeddingBlob { get; set; }
}
