namespace AlbaSpace.Models;

public sealed class CharacterCardData
{
    public string Name { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Personality { get; init; } = string.Empty;
    public string Scenario { get; init; } = string.Empty;
    public string FirstMessage { get; init; } = string.Empty;
    public string ExampleDialogue { get; init; } = string.Empty;
    public string CreatorNotes { get; init; } = string.Empty;
    public string SystemPrompt { get; init; } = string.Empty;
    public string PostHistoryInstructions { get; init; } = string.Empty;
    public string AlternateGreetings { get; init; } = string.Empty;
    public string Tags { get; init; } = string.Empty;
    public string Age { get; init; } = string.Empty;
    public string Sex { get; init; } = string.Empty;
    public string Gender { get; init; } = string.Empty;
    public string Genre { get; init; } = string.Empty;
    public string AvatarPath { get; init; } = string.Empty;
    public string? CharacterBookJson { get; init; }
}
