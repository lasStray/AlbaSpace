using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using AlbaSpace.Models;
using Dapper;

namespace AlbaSpace.Services;

public partial class DatabaseService
{
    private static readonly JsonSerializerOptions SceneJsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<ChatSceneState> GetChatSceneStateAsync(int chatId)
    {
        await using var connection = await OpenConnectionAsync();
        var json = await connection.QueryFirstOrDefaultAsync<string>(
            "SELECT PayloadJson FROM ChatSceneStates WHERE ChatId = @ChatId;",
            new { ChatId = chatId });

        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<ChatSceneState>(json, SceneJsonOptions);
                if (parsed is not null)
                {
                    parsed.ChatId = chatId;
                    parsed.Modules ??= new SceneModuleSettings();
                    parsed.Characters ??= new();
                    parsed.Npcs ??= new();
                    parsed.Reputations ??= new();
                    parsed.Inventory ??= new();
                    parsed.Currencies ??= new();
                    parsed.RpgStats ??= new();
                    parsed.Skills ??= new();
                    parsed.Agenda ??= new();
                    parsed.RejectedSuggestionKeys ??= new();
                    return parsed;
                }
            }
            catch
            {
                // Повреждённый JSON не должен ломать загрузку чата.
            }
        }

        return new ChatSceneState
        {
            ChatId = chatId,
            UpdatedAt = DateTime.UtcNow
        };
    }

    public async Task SaveChatSceneStateAsync(ChatSceneState state)
    {
        state.UpdatedAt = DateTime.UtcNow;
        var json = JsonSerializer.Serialize(state, SceneJsonOptions);

        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("""
            INSERT INTO ChatSceneStates (ChatId, PayloadJson, UpdatedAt)
            VALUES (@ChatId, @PayloadJson, @UpdatedAt)
            ON CONFLICT(ChatId) DO UPDATE SET
                PayloadJson = excluded.PayloadJson,
                UpdatedAt = excluded.UpdatedAt;
            """, new
        {
            state.ChatId,
            PayloadJson = json,
            UpdatedAt = state.UpdatedAt.ToString("O")
        });
    }

    public async Task ClearChatSceneStateAsync(int chatId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync(
            "DELETE FROM ChatSceneStates WHERE ChatId = @ChatId;",
            new { ChatId = chatId });
    }
}
