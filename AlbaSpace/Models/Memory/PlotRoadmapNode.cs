using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.Models;

/// <summary>Хронологический узел дорожной карты сюжета: события, перемещения, участники и последствия.</summary>
public partial class PlotRoadmapNode : ObservableObject
{
    public int Id { get; set; }
    public int ChatId { get; set; }

    [ObservableProperty] private int _orderIndex;
    [ObservableProperty] private string _chapterLabel = string.Empty;
    [ObservableProperty] private string _inWorldTime = string.Empty;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _summary = string.Empty;
    [ObservableProperty] private RoadmapEventType _eventType = RoadmapEventType.Event;
    [ObservableProperty] private string _locationFrom = string.Empty;
    [ObservableProperty] private string _locationTo = string.Empty;
    [ObservableProperty] private string _participants = string.Empty;
    [ObservableProperty] private string _consequences = string.Empty;
    [ObservableProperty] private int _significance = 3;
    [ObservableProperty] private bool _isKeyMilestone;

    public int SourceStartSeq { get; set; }
    public int SourceEndSeq { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string EventTypeLabel => EventType switch
    {
        RoadmapEventType.Movement => "Перемещение",
        RoadmapEventType.Dialogue => "Диалог",
        RoadmapEventType.Conflict => "Конфликт",
        RoadmapEventType.Discovery => "Открытие",
        RoadmapEventType.Promise => "Обещание",
        _ => "Событие"
    };

    public bool HasMovement => !string.IsNullOrWhiteSpace(LocationFrom) || !string.IsNullOrWhiteSpace(LocationTo);

    public string MovementLabel
    {
        get
        {
            var from = LocationFrom.Trim();
            var to = LocationTo.Trim();
            if (from.Length > 0 && to.Length > 0 && !string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
                return $"{from} → {to}";
            return to.Length > 0 ? to : from;
        }
    }

    public bool HasParticipants => !string.IsNullOrWhiteSpace(Participants);
    public bool HasConsequences => !string.IsNullOrWhiteSpace(Consequences);
    public bool HasInWorldTime => !string.IsNullOrWhiteSpace(InWorldTime);
    public string StepBadge => $"#{OrderIndex}";

    partial void OnOrderIndexChanged(int value) => OnPropertyChanged(nameof(StepBadge));
    partial void OnEventTypeChanged(RoadmapEventType value) => OnPropertyChanged(nameof(EventTypeLabel));
    partial void OnLocationFromChanged(string value)
    {
        OnPropertyChanged(nameof(HasMovement));
        OnPropertyChanged(nameof(MovementLabel));
    }

    partial void OnLocationToChanged(string value)
    {
        OnPropertyChanged(nameof(HasMovement));
        OnPropertyChanged(nameof(MovementLabel));
    }

    partial void OnParticipantsChanged(string value) => OnPropertyChanged(nameof(HasParticipants));
    partial void OnConsequencesChanged(string value) => OnPropertyChanged(nameof(HasConsequences));
    partial void OnInWorldTimeChanged(string value) => OnPropertyChanged(nameof(HasInWorldTime));
}
