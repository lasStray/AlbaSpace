namespace AlbaSpace.Models;

public class ConnectionProfile
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string? ModelName { get; set; }
    public bool IsActive { get; set; }
}
