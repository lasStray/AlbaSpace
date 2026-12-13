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
    // --- Сообщения ---

    public async Task<List<Message>> GetMessagesAsync(int chatId)
    {
        await using var connection = await OpenConnectionAsync();
        var rows = await connection.QueryAsync<Message>("""
            SELECT Id, ChatId, Role, Content, SequenceNumber, CreatedAt, GroupId, VariantIndex, IsPinned, GenerationSeconds,
                   MicroSummary, IsMemoryPinned, IsExcludedFromMemory, IsHiddenFromContext
            FROM Messages
            WHERE ChatId = @ChatId AND IsSelected = 1
            ORDER BY SequenceNumber ASC, Id ASC;
            """, new { ChatId = chatId });

        return rows.ToList();
    }

    public async Task<int> AddMessageAsync(Message message)
    {
        await using var connection = await OpenConnectionAsync();

        var newId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO Messages (
                ChatId, Role, Content, SequenceNumber, CreatedAt, GroupId, VariantIndex, IsSelected, IsPinned, GenerationSeconds,
                MicroSummary, IsMemoryPinned, IsExcludedFromMemory, IsHiddenFromContext
            )
            VALUES (
                @ChatId, @Role, @Content, @SequenceNumber, @CreatedAt, @GroupId, @VariantIndex, 1, @IsPinned, @GenerationSeconds,
                @MicroSummary, @IsMemoryPinned, @IsExcludedFromMemory, @IsHiddenFromContext
            );
            SELECT last_insert_rowid();
            """, message);

        message.Id = newId;
        return newId;
    }

    public async Task UpdateMessageContentAsync(int messageId, string content, double? generationSeconds = null)
    {
        await using var connection = await OpenConnectionAsync();
        if (generationSeconds.HasValue)
        {
            await connection.ExecuteAsync(
                "UPDATE Messages SET Content = @Content, GenerationSeconds = @GenerationSeconds WHERE Id = @Id;",
                new { Id = messageId, Content = content, GenerationSeconds = generationSeconds.Value });
        }
        else
        {
            await connection.ExecuteAsync(
                "UPDATE Messages SET Content = @Content WHERE Id = @Id;",
                new { Id = messageId, Content = content });
        }
    }

    public async Task SetMessagePinnedAsync(int messageId, bool isPinned)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync(
            "UPDATE Messages SET IsPinned = @IsPinned WHERE Id = @Id;",
            new { Id = messageId, IsPinned = isPinned ? 1 : 0 });
    }

    public async Task UpdateMessageMemoryFlagsAsync(
        int messageId,
        string? microSummary = null,
        bool? isMemoryPinned = null,
        bool? isExcludedFromMemory = null,
        bool? isHiddenFromContext = null)
    {
        await using var connection = await OpenConnectionAsync();
        var sets = new List<string>();
        var p = new DynamicParameters();
        p.Add("Id", messageId);
        if (microSummary is not null)
        {
            sets.Add("MicroSummary = @MicroSummary");
            p.Add("MicroSummary", microSummary);
        }
        if (isMemoryPinned.HasValue)
        {
            sets.Add("IsMemoryPinned = @IsMemoryPinned");
            p.Add("IsMemoryPinned", isMemoryPinned.Value ? 1 : 0);
        }
        if (isExcludedFromMemory.HasValue)
        {
            sets.Add("IsExcludedFromMemory = @IsExcludedFromMemory");
            p.Add("IsExcludedFromMemory", isExcludedFromMemory.Value ? 1 : 0);
        }
        if (isHiddenFromContext.HasValue)
        {
            sets.Add("IsHiddenFromContext = @IsHiddenFromContext");
            p.Add("IsHiddenFromContext", isHiddenFromContext.Value ? 1 : 0);
        }
        if (sets.Count == 0) return;

        await connection.ExecuteAsync($"UPDATE Messages SET {string.Join(", ", sets)} WHERE Id = @Id;", p);
    }

    public async Task HideMessagesUpToSeqAsync(int chatId, int maxSequenceNumber)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync(
            "UPDATE Messages SET IsHiddenFromContext = 1 WHERE ChatId = @ChatId AND SequenceNumber <= @MaxSeq;",
            new { ChatId = chatId, MaxSeq = maxSequenceNumber });
    }

    public async Task UnhideAllMessagesAsync(int chatId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync(
            "UPDATE Messages SET IsHiddenFromContext = 0 WHERE ChatId = @ChatId;",
            new { ChatId = chatId });
    }

    public async Task DeleteMessageAsync(int messageId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync(
            "DELETE FROM Messages WHERE Id = @Id;",
            new { Id = messageId });
    }

    public async Task ClearMessagesAsync(int chatId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync(
            "DELETE FROM Messages WHERE ChatId = @ChatId;",
            new { ChatId = chatId });
    }

    public async Task<HashSet<int>> SearchChatIdsByMessageAsync(string query)
    {
        await using var connection = await OpenConnectionAsync();
        var ids = await connection.QueryAsync<int>("""
            SELECT DISTINCT ChatId
            FROM Messages
            WHERE IsSelected = 1 AND Content LIKE @Pattern;
            """, new { Pattern = $"%{query}%" });
        return ids.ToHashSet();
    }

    // --- Свайпы ---

    public async Task AddVariantAsync(Message message)
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var nextIndex = await connection.ExecuteScalarAsync<int>(
            "SELECT COALESCE(MAX(VariantIndex) + 1, 0) FROM Messages WHERE GroupId = @GroupId;",
            new { message.GroupId }, transaction);

        message.VariantIndex = nextIndex;

        await connection.ExecuteAsync(
            "UPDATE Messages SET IsSelected = 0 WHERE GroupId = @GroupId;",
            new { message.GroupId }, transaction);

        var newId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO Messages (ChatId, Role, Content, SequenceNumber, CreatedAt, GroupId, VariantIndex, IsSelected, IsPinned, GenerationSeconds)
            VALUES (@ChatId, @Role, @Content, @SequenceNumber, @CreatedAt, @GroupId, @VariantIndex, 1, @IsPinned, @GenerationSeconds);
            SELECT last_insert_rowid();
            """, message, transaction);

        await transaction.CommitAsync();
        message.Id = newId;
    }

    public async Task AddVariantsBatchAsync(IReadOnlyList<Message> variants, int activeRelativeIndex = 0)
    {
        if (variants is null || variants.Count == 0)
            return;

        var groupId = variants[0].GroupId;
        var activeIdx = Math.Clamp(activeRelativeIndex, 0, variants.Count - 1);

        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var startIndex = await connection.ExecuteScalarAsync<int>(
            "SELECT COALESCE(MAX(VariantIndex) + 1, 0) FROM Messages WHERE GroupId = @GroupId;",
            new { GroupId = groupId }, transaction);

        await connection.ExecuteAsync(
            "UPDATE Messages SET IsSelected = 0 WHERE GroupId = @GroupId;",
            new { GroupId = groupId }, transaction);

        for (var i = 0; i < variants.Count; i++)
        {
            var variant = variants[i];
            variant.VariantIndex = startIndex + i;
            var newId = await connection.ExecuteScalarAsync<int>("""
                INSERT INTO Messages (ChatId, Role, Content, SequenceNumber, CreatedAt, GroupId, VariantIndex, IsSelected, IsPinned, GenerationSeconds)
                VALUES (@ChatId, @Role, @Content, @SequenceNumber, @CreatedAt, @GroupId, @VariantIndex, @IsSelected, @IsPinned, @GenerationSeconds);
                SELECT last_insert_rowid();
                """, new
            {
                variant.ChatId,
                variant.Role,
                variant.Content,
                variant.SequenceNumber,
                variant.CreatedAt,
                variant.GroupId,
                variant.VariantIndex,
                IsSelected = i == activeIdx ? 1 : 0,
                variant.IsPinned,
                variant.GenerationSeconds
            }, transaction);
            variant.Id = newId;
        }

        await transaction.CommitAsync();
    }

    public async Task SetActiveVariantAsync(string groupId, int variantIndex)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("""
            UPDATE Messages
            SET IsSelected = CASE WHEN VariantIndex = @VariantIndex THEN 1 ELSE 0 END
            WHERE GroupId = @GroupId;
            """, new { GroupId = groupId, VariantIndex = variantIndex });
    }

    // Вставляет набор вариантов приветствия одним сообщением-группой.
    // Активным (IsSelected) становится вариант с указанным activeIndex.
    public async Task SeedGreetingVariantsAsync(int chatId, string groupId, int sequenceNumber, IReadOnlyList<string> contents, int activeIndex)
    {
        if (contents is null || contents.Count == 0)
            return;

        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var now = DateTime.UtcNow.ToString("O");

        for (var i = 0; i < contents.Count; i++)
        {
            await connection.ExecuteAsync("""
                INSERT INTO Messages (ChatId, Role, Content, SequenceNumber, CreatedAt, GroupId, VariantIndex, IsSelected, IsPinned, GenerationSeconds)
                VALUES (@ChatId, 2, @Content, @SequenceNumber, @CreatedAt, @GroupId, @VariantIndex, @IsSelected, 0, 0);
                """, new
            {
                ChatId = chatId,
                Content = contents[i],
                SequenceNumber = sequenceNumber,
                CreatedAt = now,
                GroupId = groupId,
                VariantIndex = i,
                IsSelected = i == activeIndex ? 1 : 0
            }, transaction);
        }

        await transaction.CommitAsync();
    }

    public async Task<List<Message>> GetVariantsAsync(string groupId)
    {
        await using var connection = await OpenConnectionAsync();
        var rows = await connection.QueryAsync<Message>("""
            SELECT Id, ChatId, Role, Content, SequenceNumber, CreatedAt, GroupId, VariantIndex, IsPinned, GenerationSeconds,
                   MicroSummary, IsMemoryPinned, IsExcludedFromMemory, IsHiddenFromContext
            FROM Messages
            WHERE GroupId = @GroupId
            ORDER BY VariantIndex ASC;
            """, new { GroupId = groupId });
        return rows.ToList();
    }
}
