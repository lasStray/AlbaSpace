using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.Models;

public partial class Message : ObservableObject
{
    public int Id { get; set; }
    public int ChatId { get; set; }
    public MessageRole Role { get; set; }

    [ObservableProperty]
    private string _content = string.Empty;

    [ObservableProperty]
    private bool _isSwipeTarget;

    // Первое сообщение-приветствие: всегда показывает заполненный счётчик реролла.
    [ObservableProperty]
    private bool _isGreeting;

    [ObservableProperty]
    private int _greetingPosition;

    private int _greetingTotal;

    public int GreetingTotal
    {
        get => _greetingTotal;
        set
        {
            if (SetProperty(ref _greetingTotal, value))
                OnPropertyChanged(nameof(GreetingCounter));
        }
    }

    public string GreetingCounter => GreetingTotal > 0 ? $"{GreetingPosition + 1} / {GreetingTotal}" : string.Empty;

    partial void OnGreetingPositionChanged(int value) => OnPropertyChanged(nameof(GreetingCounter));

    [ObservableProperty]
    private bool _isPinned;

    [ObservableProperty]
    private string _microSummary = string.Empty;

    [ObservableProperty]
    private bool _isMemoryPinned;

    [ObservableProperty]
    private bool _isExcludedFromMemory;

    [ObservableProperty]
    private bool _isHiddenFromContext;

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private string _editBuffer = string.Empty;

    [ObservableProperty]
    private double _generationSeconds;

    public int SequenceNumber { get; set; }
    public DateTime CreatedAt { get; set; }

    public string GroupId { get; set; } = string.Empty;
    public int VariantIndex { get; set; }

    public bool IsUser => Role == MessageRole.User;
    public bool IsAssistant => !IsUser;

    public bool HasMicroSummary => !string.IsNullOrWhiteSpace(MicroSummary);
    public double MessageOpacity => IsHiddenFromContext ? 0.52 : 1.0;

    public string RoleLabel => Role switch
    {
        MessageRole.User => "Вы",
        MessageRole.Assistant => "Ассистент",
        _ => "Система"
    };

    public int EstimatedTokenCount => string.IsNullOrEmpty(Content)
        ? 0
        : Math.Max(1, (int)Math.Ceiling(Content.Length / 3.5));

    public string TokenEstimateLabel => $"~{EstimatedTokenCount} ток.";
    public string CompactTokensLabel => $"{EstimatedTokenCount} ток.";

    public string DurationLabel => GenerationSeconds > 0
        ? $"{GenerationSeconds:0.#} сек"
        : FormattedTime;

    public string MetaLine => GenerationSeconds > 0
        ? $"#{SequenceNumber} · {FormattedTime} · {CompactTokensLabel} · {GenerationSeconds:0.#} сек"
        : $"#{SequenceNumber} · {FormattedTime} · {CompactTokensLabel}";

    public string FormattedTime => CreatedAt.ToLocalTime().ToString("HH:mm");

    partial void OnContentChanged(string value)
    {
        OnPropertyChanged(nameof(EstimatedTokenCount));
        OnPropertyChanged(nameof(TokenEstimateLabel));
        OnPropertyChanged(nameof(CompactTokensLabel));
        OnPropertyChanged(nameof(MetaLine));
    }

    partial void OnMicroSummaryChanged(string value) => OnPropertyChanged(nameof(HasMicroSummary));
    partial void OnIsHiddenFromContextChanged(bool value) => OnPropertyChanged(nameof(MessageOpacity));

    partial void OnGenerationSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(DurationLabel));
        OnPropertyChanged(nameof(MetaLine));
    }
}
