using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.Models;

/// <summary>Отдельная запись воспоминания в SQLite (краткосрочная, долгосрочная, факт, отношение или ядро).</summary>
public partial class MemoryEntry : ObservableObject
{
    public int Id { get; set; }
    public int ChatId { get; set; }
    public string CharacterName { get; set; } = string.Empty;
    public MemoryScope Scope { get; set; } = MemoryScope.Chat;

    [ObservableProperty] private MemoryTier _tier = MemoryTier.LongTerm;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _content = string.Empty;
    [ObservableProperty] private string _compressedContent = string.Empty;
    [ObservableProperty] private string _keywords = string.Empty;
    [ObservableProperty] private string _location = string.Empty;
    [ObservableProperty] private string _participants = string.Empty;
    [ObservableProperty] private double _importance = 0.65;
    [ObservableProperty] private double _decayStrength = 1.0;
    [ObservableProperty] private int _accessCount;
    [ObservableProperty] private int _cooldownTurns;
    [ObservableProperty] private int _stickyTurns;
    [ObservableProperty] private int _lastTriggeredTurn = -1000;
    [ObservableProperty] private bool _isPinned;
    [ObservableProperty] private bool _isEnabled = true;
    [ObservableProperty] private bool _isArchived;
    [ObservableProperty] private double _popupChancePercent;
    [ObservableProperty] private string _entityKey = string.Empty;
    [ObservableProperty] private string _sourceType = "manual";

    public int SourceStartSeq { get; set; }
    public int SourceEndSeq { get; set; }
    public string EmbeddingModel { get; set; } = string.Empty;
    public byte[]? EmbeddingBlob { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastAccessedAt { get; set; } = DateTime.UtcNow;

    public string TierLabel => Tier switch
    {
        MemoryTier.ShortTerm => "Краткосрочная",
        MemoryTier.LongTerm => "Долгосрочная",
        MemoryTier.Episodic => "Эпизод",
        MemoryTier.SemanticFact => "Факт мира",
        MemoryTier.Relationship => "Отношения",
        MemoryTier.Core => "Ядро",
        _ => "Память"
    };

    public string ScopeLabel => Scope switch
    {
        MemoryScope.Global => "Глобально",
        MemoryScope.Character => "Персонаж",
        _ => "Текущий чат"
    };

    public string ImportancePercentLabel => $"{Math.Round(Math.Clamp(Importance, 0, 1) * 100):0}%";
    public string StrengthPercentLabel => $"{Math.Round(Math.Clamp(DecayStrength, 0, 1) * 100):0}%";
    public bool HasKeywords => !string.IsNullOrWhiteSpace(Keywords);
    public bool HasLocation => !string.IsNullOrWhiteSpace(Location);
    public bool HasVector => EmbeddingBlob is { Length: >= 4 };

    partial void OnTierChanged(MemoryTier value) => OnPropertyChanged(nameof(TierLabel));
    partial void OnImportanceChanged(double value) => OnPropertyChanged(nameof(ImportancePercentLabel));
    partial void OnDecayStrengthChanged(double value) => OnPropertyChanged(nameof(StrengthPercentLabel));
    partial void OnKeywordsChanged(string value) => OnPropertyChanged(nameof(HasKeywords));
    partial void OnLocationChanged(string value) => OnPropertyChanged(nameof(HasLocation));
}

/// <summary>Оперативное состояние памяти и сцены для конкретного чата.</summary>
public sealed class ChatMemoryState
{
    public int ChatId { get; set; }
    public int LastSummarizedSeq { get; set; }
    public string ActiveSceneSummary { get; set; } = string.Empty;
    public string CurrentLocation { get; set; } = string.Empty;
    public string PresentCharacters { get; set; } = string.Empty;
    public string ActiveMood { get; set; } = string.Empty;
    public string OpenThreads { get; set; } = string.Empty;
    public long TotalTokensSaved { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
