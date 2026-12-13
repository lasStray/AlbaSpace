namespace AlbaSpace.Models;

public sealed record PromptInjection(string Role, string Content, int Position, int Depth, string Source = "");
