using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public partial class DatabaseService
{
    // --- Профили подключения ---

    public async Task<List<ConnectionProfile>> GetProfilesAsync()
    {
        await using var connection = await OpenConnectionAsync();
        var rows = await connection.QueryAsync<ConnectionProfile>(
            "SELECT Id, Name, BaseUrl, ApiKey, ModelName, IsActive FROM ConnectionProfiles ORDER BY Id ASC;");
        return rows.ToList();
    }

    public async Task<int> SaveProfileAsync(ConnectionProfile profile)
    {
        await using var connection = await OpenConnectionAsync();

        if (profile.Id == 0)
        {
            var newId = await connection.ExecuteScalarAsync<int>("""
                INSERT INTO ConnectionProfiles (Name, BaseUrl, ApiKey, ModelName, IsActive)
                VALUES (@Name, @BaseUrl, @ApiKey, @ModelName, @IsActive);
                SELECT last_insert_rowid();
                """, profile);

            profile.Id = newId;
            return newId;
        }

        await connection.ExecuteAsync("""
            UPDATE ConnectionProfiles
            SET Name = @Name,
                BaseUrl = @BaseUrl,
                ApiKey = @ApiKey,
                ModelName = @ModelName,
                IsActive = @IsActive
            WHERE Id = @Id;
            """, profile);

        return profile.Id;
    }

    public async Task SetActiveProfileAsync(int profileId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("""
            UPDATE ConnectionProfiles SET IsActive = 0;
            UPDATE ConnectionProfiles SET IsActive = 1 WHERE Id = @Id;
            """, new { Id = profileId });
    }

    public async Task DeleteProfileAsync(int profileId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("DELETE FROM ConnectionProfiles WHERE Id = @Id;", new { Id = profileId });
    }
}
