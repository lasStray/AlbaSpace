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
    // --- Чаты ---

    public async Task<List<Chat>> GetChatsAsync()
    {
        await using var connection = await OpenConnectionAsync();
        var rows = await connection.QueryAsync<Chat>("""
            SELECT Id, Title, CreatedAt, UpdatedAt, IsFavorite, CharacterName,
                   Bio, CharacterDescription, Age, Sex, Gender, MainGenre, Tags, FirstMessage, AlternateGreetings, AvatarPath
            FROM Chats
            ORDER BY UpdatedAt DESC;
            """);
        return rows.ToList();
    }

    public async Task<Dictionary<int, int>> GetChatTokenCountsAsync()
    {
        await using var connection = await OpenConnectionAsync();
        var rows = await connection.QueryAsync<ChatTokenCountRow>("""
            SELECT ChatId,
                   COALESCE(SUM(CAST((LENGTH(Content) + 2.5) / 3.5 AS INTEGER)), 0) AS TokenCount
            FROM Messages
            WHERE IsSelected = 1
            GROUP BY ChatId;
            """);
        return rows.ToDictionary(row => row.ChatId, row => row.TokenCount);
    }

    public async Task<Dictionary<int, ChatMessageSummary>> GetChatMessageSummariesAsync()
    {
        await using var connection = await OpenConnectionAsync();
        var rows = await connection.QueryAsync<ChatMessageSummary>("""
            SELECT c.Id AS ChatId,
                   COUNT(m.Id) AS MessageCount,
                   COALESCE((
                       SELECT lastMessage.Content
                       FROM Messages lastMessage
                       WHERE lastMessage.ChatId = c.Id
                         AND lastMessage.IsSelected = 1
                         AND lastMessage.Role IN (1, 2)
                       ORDER BY lastMessage.SequenceNumber DESC, lastMessage.Id DESC
                       LIMIT 1
                   ), '') AS LastMessagePreview
            FROM Chats c
            LEFT JOIN Messages m
                ON m.ChatId = c.Id AND m.IsSelected = 1 AND m.Role IN (1, 2)
            GROUP BY c.Id;
            """);
        return rows.ToDictionary(row => row.ChatId);
    }

    public async Task<List<CharacterActivityStats>> GetCharacterActivityStatsAsync()
    {
        await using var connection = await OpenConnectionAsync();
        var rows = await connection.QueryAsync<CharacterActivityStats>("""
            SELECT COALESCE(NULLIF(TRIM(c.CharacterName), ''), 'Ассистент') AS CharacterName,
                   COUNT(DISTINCT c.Id) AS ChatCount,
                   COUNT(m.Id) AS MessageCount
            FROM Chats c
            LEFT JOIN Messages m ON m.ChatId = c.Id AND m.IsSelected = 1
            GROUP BY COALESCE(NULLIF(TRIM(c.CharacterName), ''), 'Ассистент');
            """);
        return rows.ToList();
    }

    public async Task<int> CreateChatAsync(string title, string characterName = "Ассистент")
    {
        await using var connection = await OpenConnectionAsync();

        var now = DateTime.UtcNow.ToString("O");
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO Chats (Title, CreatedAt, UpdatedAt, IsFavorite, CharacterName)
            VALUES (@Title, @Now, @Now, 0, @CharacterName);
            SELECT last_insert_rowid();
            """, new { Title = title, Now = now, CharacterName = characterName });
    }

    public async Task UpdateChatDetailsAsync(Chat chat)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("""
            UPDATE Chats
            SET Title = @Title,
                CharacterName = @CharacterName,
                Bio = @Bio,
                CharacterDescription = @CharacterDescription,
                Age = @Age,
                Sex = @Sex,
                Gender = @Gender,
                MainGenre = @MainGenre,
                Tags = @Tags,
                FirstMessage = @FirstMessage,
                AlternateGreetings = @AlternateGreetings,
                AvatarPath = @AvatarPath
            WHERE Id = @Id;
            """, chat);
    }

    public async Task SetChatFavoriteAsync(int chatId, bool isFavorite)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync(
            "UPDATE Chats SET IsFavorite = @IsFavorite WHERE Id = @Id;",
            new { Id = chatId, IsFavorite = isFavorite ? 1 : 0 });
    }

    public async Task<string> TouchChatAsync(int chatId)
    {
        await using var connection = await OpenConnectionAsync();
        var now = DateTime.UtcNow.ToString("O");
        await connection.ExecuteAsync(
            "UPDATE Chats SET UpdatedAt = @Now WHERE Id = @Id;",
            new { Id = chatId, Now = now });
        return now;
    }

    public async Task DeleteChatAsync(int chatId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("DELETE FROM Chats WHERE Id = @Id;", new { Id = chatId });
    }
}
