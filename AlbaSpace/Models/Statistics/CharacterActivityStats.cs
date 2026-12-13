namespace AlbaSpace.Models;

public sealed class CharacterActivityStats
{
    public string CharacterName { get; set; } = string.Empty;
    public int ChatCount { get; set; }
    public int MessageCount { get; set; }
}
