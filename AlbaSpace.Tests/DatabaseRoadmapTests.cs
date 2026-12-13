using Microsoft.Data.Sqlite;
using AlbaSpace.Services;

namespace AlbaSpace.Tests;

public sealed class DatabaseRoadmapTests
{
    [Fact]
    public async Task InitializeAsyncCreatesRequiredTablesAndMessageMigrationColumns()
    {
        var originalLocalAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        var tempRoot = Path.Combine(Path.GetTempPath(), $"AlbaSpace.Tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        Environment.SetEnvironmentVariable("LOCALAPPDATA", tempRoot);

        try
        {
            var database = new DatabaseService();
            await database.InitializeAsync();

            await using var connection = new SqliteConnection($"Data Source={database.GetDbPath()}");
            await connection.OpenAsync();

            var tables = await connection.QueryStringListAsync(
                "SELECT name FROM sqlite_master WHERE type='table' AND name IN ('Chats','GenerationPresets','PromptModules','Messages','ConnectionProfiles') ORDER BY name;");

            Assert.Equal(5, tables.Count);
            Assert.True(await connection.ColumnExistsAsync("Messages", "VariantIndex"));
            Assert.True(await connection.ColumnExistsAsync("PromptModules", "InjectionPosition"));
            Assert.True(await connection.ColumnExistsAsync("GenerationPresets", "StreamResponse"));
            Assert.True(await connection.ColumnExistsAsync("Chats", "UpdatedAt"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", originalLocalAppData);
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}

internal static class SqliteTestExtensions
{
    public static async Task<List<string>> QueryStringListAsync(this SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync())
            values.Add(reader.GetString(0));
        return values;
    }

    public static async Task<bool> ColumnExistsAsync(this SqliteConnection connection, string tableName, string columnName)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{tableName}') WHERE name = '{columnName}';";
        return Convert.ToInt32(await command.ExecuteScalarAsync()) == 1;
    }
}
