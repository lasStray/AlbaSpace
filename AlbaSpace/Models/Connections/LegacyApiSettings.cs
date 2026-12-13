namespace AlbaSpace.Models;

/// <summary>Устаревшая запись настроек подключения, используемая только для одноразовой миграции таблицы ApiSettings.</summary>
public class LegacyApiSettings
{
    public int Id { get; set; }
    public string BaseUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string? ModelName { get; set; }
}
