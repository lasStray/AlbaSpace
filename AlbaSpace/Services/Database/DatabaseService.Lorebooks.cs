using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AlbaSpace.Models;
using Dapper;

namespace AlbaSpace.Services;

public partial class DatabaseService
{
    private sealed class LorebookRow
    {
        public int Id { get; set; }
        public bool IsEnabled { get; set; }
        public string DataJson { get; set; } = string.Empty;
    }

    public async Task<List<Lorebook>> GetLorebooksAsync()
    {
        await using var connection = await OpenConnectionAsync();
        var rows = await connection.QueryAsync<LorebookRow>("SELECT Id, IsEnabled, DataJson FROM Lorebooks ORDER BY Name COLLATE NOCASE;");
        var books = new List<Lorebook>();
        foreach (var row in rows)
        {
            var book = LorebookService.Parse(row.DataJson);
            book.Id = row.Id;
            book.IsEnabled = row.IsEnabled;
            books.Add(book);
        }
        return books;
    }

    public async Task SaveLorebookAsync(Lorebook book)
    {
        await using var connection = await OpenConnectionAsync();
        var json = LorebookService.Serialize(book);
        if (book.Id <= 0)
        {
            book.Id = await connection.ExecuteScalarAsync<int>("INSERT INTO Lorebooks (Name, IsEnabled, DataJson, UpdatedAt) VALUES (@Name, @IsEnabled, @DataJson, @UpdatedAt); SELECT last_insert_rowid();", new
            {
                Name = book.Name.Trim(),
                book.IsEnabled,
                DataJson = json,
                UpdatedAt = DateTime.UtcNow.ToString("O")
            });
        }
        else
        {
            await connection.ExecuteAsync("UPDATE Lorebooks SET Name = @Name, IsEnabled = @IsEnabled, DataJson = @DataJson, UpdatedAt = @UpdatedAt WHERE Id = @Id;", new
            {
                book.Id,
                Name = book.Name.Trim(),
                book.IsEnabled,
                DataJson = json,
                UpdatedAt = DateTime.UtcNow.ToString("O")
            });
        }
    }

    public async Task DeleteLorebookAsync(int id)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("DELETE FROM Lorebooks WHERE Id = @Id;", new { Id = id });
    }
}
