using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.Models;

public sealed partial class DataBankGenerationDraft : ObservableObject
{
    [ObservableProperty] private bool _isIncluded = true;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _content = string.Empty;
    [ObservableProperty] private string _keywords = string.Empty;

    public string SourceSummary { get; init; } = string.Empty;
}
