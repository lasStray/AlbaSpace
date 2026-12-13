namespace AlbaSpace.Models;

public sealed class ChatMessageSummary
{
    public int ChatId { get; set; }
    public int MessageCount { get; set; }
    public string LastMessagePreview { get; set; } = string.Empty;
}
