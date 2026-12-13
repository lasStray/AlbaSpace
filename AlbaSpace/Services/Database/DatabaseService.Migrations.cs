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
    // --- Миграция ---

    private static async Task MigrateAsync(SqliteConnection connection)
    {
        var chatCols = (await connection.QueryAsync<string>(
            "SELECT name FROM pragma_table_info('Chats');")).ToList();

        var moduleCols = (await connection.QueryAsync<string>(
            "SELECT name FROM pragma_table_info('PromptModules');")).ToList();
        foreach (var (col, def) in new[]
        {
            ("Role", "TEXT NOT NULL DEFAULT 'system'"),
            ("InjectionPosition", "INTEGER NOT NULL DEFAULT 0"),
            ("InjectionDepth", "INTEGER NOT NULL DEFAULT 0")
        })
        {
            if (!moduleCols.Contains(col, StringComparer.OrdinalIgnoreCase))
                await connection.ExecuteAsync($"ALTER TABLE PromptModules ADD COLUMN {col} {def};");
        }

        var presetCols = (await connection.QueryAsync<string>(
            "SELECT name FROM pragma_table_info('GenerationPresets');")).ToList();
        foreach (var (col, def) in new[]
        {
            ("TopP", "REAL NOT NULL DEFAULT 0.9"),
            ("FrequencyPenalty", "REAL NOT NULL DEFAULT 0"),
            ("PresencePenalty", "REAL NOT NULL DEFAULT 0"),
            ("UncapContext", "INTEGER NOT NULL DEFAULT 1"),
            ("SwipesPerGeneration", "INTEGER NOT NULL DEFAULT 1"),
            ("StreamResponse", "INTEGER NOT NULL DEFAULT 0"),
            ("Seed", "INTEGER NOT NULL DEFAULT -1"),
            ("CharacterNameInsertion", "TEXT NOT NULL DEFAULT '(По умолчанию)'"),
            ("ContinuePostfix", "TEXT NOT NULL DEFAULT '(Пробел)'"),
            ("ContinuePrefill", "INTEGER NOT NULL DEFAULT 0"),
            ("MergeSystemMessages", "INTEGER NOT NULL DEFAULT 1"),
            ("EnableTools", "INTEGER NOT NULL DEFAULT 0"),
            ("InterleavedThinking", "TEXT NOT NULL DEFAULT 'С момента последнего сообщения пользователя'"),
            ("SendInlineMedia", "INTEGER NOT NULL DEFAULT 0"),
            ("InlineImageQuality", "TEXT NOT NULL DEFAULT 'Автоопределение'"),
            ("RequestReasoning", "INTEGER NOT NULL DEFAULT 0"),
            ("ReasoningEffort", "TEXT NOT NULL DEFAULT 'Авто'"),
            ("Verbosity", "TEXT NOT NULL DEFAULT 'Auto'"),
            ("LogitBiasPreset", "TEXT NOT NULL DEFAULT 'Default (none)'"),
            ("LogitBiasData", "TEXT NOT NULL DEFAULT '[]'")
        })
        {
            if (!presetCols.Contains(col, StringComparer.OrdinalIgnoreCase))
                await connection.ExecuteAsync($"ALTER TABLE GenerationPresets ADD COLUMN {col} {def};");
        }

        if (!chatCols.Contains("UpdatedAt", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE Chats ADD COLUMN UpdatedAt TEXT NOT NULL DEFAULT '';");
            await connection.ExecuteAsync(
                "UPDATE Chats SET UpdatedAt = CreatedAt WHERE UpdatedAt = '';");
        }

        if (!chatCols.Contains("IsFavorite", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE Chats ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0;");
        }

        if (!chatCols.Contains("CharacterName", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE Chats ADD COLUMN CharacterName TEXT NOT NULL DEFAULT 'Ассистент';");
        }

        var extraChatCols = new (string Name, string Def)[]
        {
            ("Bio", "TEXT NOT NULL DEFAULT ''"),
            ("CharacterDescription", "TEXT NOT NULL DEFAULT ''"),
            ("Age", "TEXT NOT NULL DEFAULT ''"),
            ("Sex", "TEXT NOT NULL DEFAULT ''"),
            ("Gender", "TEXT NOT NULL DEFAULT ''"),
            ("MainGenre", "TEXT NOT NULL DEFAULT ''"),
            ("Tags", "TEXT NOT NULL DEFAULT 'roleplay, assistant'"),
            ("FirstMessage", "TEXT NOT NULL DEFAULT ''"),
            ("AlternateGreetings", "TEXT NOT NULL DEFAULT ''"),
            ("AvatarPath", "TEXT NOT NULL DEFAULT ''")
        };

        foreach (var (colName, colDef) in extraChatCols)
        {
            if (!chatCols.Contains(colName, StringComparer.OrdinalIgnoreCase))
            {
                await connection.ExecuteAsync($"ALTER TABLE Chats ADD COLUMN {colName} {colDef};");
            }
        }

        if (!chatCols.Contains("CharacterDescription", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync("""
                UPDATE Chats
                SET CharacterDescription = Bio,
                    Bio = COALESCE(NULLIF(CharacterName, ''), Bio)
                WHERE Bio LIKE 'Описание:%'
                   OR Bio LIKE 'Характер:%'
                   OR Bio LIKE 'Сценарий:%'
                   OR Bio LIKE 'Примеры диалога:%'
                   OR Bio LIKE 'Альтернативные приветствия:%'
                   OR Bio LIKE 'Инструкция персонажа:%';
                """);
            await connection.ExecuteAsync("UPDATE Chats SET Bio = CharacterName WHERE TRIM(Bio) = '';");
        }

        await connection.ExecuteAsync(
            "CREATE INDEX IF NOT EXISTS IX_Chats_UpdatedAt ON Chats(UpdatedAt DESC);");

        var msgCols = (await connection.QueryAsync<string>(
            "SELECT name FROM pragma_table_info('Messages');")).ToList();

        if (!msgCols.Contains("GroupId", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE Messages ADD COLUMN GroupId TEXT NOT NULL DEFAULT '';");
            await connection.ExecuteAsync("""
                UPDATE Messages
                SET GroupId = 'legacy-' || Id
                WHERE GroupId = '' AND Role = 2;
                """);
        }

        if (!msgCols.Contains("VariantIndex", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE Messages ADD COLUMN VariantIndex INTEGER NOT NULL DEFAULT 0;");
        }

        if (!msgCols.Contains("IsSelected", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE Messages ADD COLUMN IsSelected INTEGER NOT NULL DEFAULT 1;");
        }

        if (!msgCols.Contains("IsPinned", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE Messages ADD COLUMN IsPinned INTEGER NOT NULL DEFAULT 0;");
        }

        if (!msgCols.Contains("GenerationSeconds", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE Messages ADD COLUMN GenerationSeconds REAL NOT NULL DEFAULT 0;");
        }

        foreach (var (colName, colDef) in new (string, string)[]
        {
            ("MicroSummary", "TEXT NOT NULL DEFAULT ''"),
            ("IsMemoryPinned", "INTEGER NOT NULL DEFAULT 0"),
            ("IsExcludedFromMemory", "INTEGER NOT NULL DEFAULT 0"),
            ("IsHiddenFromContext", "INTEGER NOT NULL DEFAULT 0")
        })
        {
            if (!msgCols.Contains(colName, StringComparer.OrdinalIgnoreCase))
                await connection.ExecuteAsync($"ALTER TABLE Messages ADD COLUMN {colName} {colDef};");
        }

        await connection.ExecuteAsync(
            "CREATE INDEX IF NOT EXISTS IX_Messages_Chat_Group ON Messages(ChatId, GroupId);");

        var genCols = (await connection.QueryAsync<string>(
            "SELECT name FROM pragma_table_info('GenerationSettings');")).ToList();

        if (!genCols.Contains("UserAvatarPath", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE GenerationSettings ADD COLUMN UserAvatarPath TEXT NOT NULL DEFAULT '';");
        }

        if (!genCols.Contains("BackgroundImagePath", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE GenerationSettings ADD COLUMN BackgroundImagePath TEXT NOT NULL DEFAULT '';");
        }

        if (!genCols.Contains("UserInterfaceFontFamily", StringComparer.OrdinalIgnoreCase))
        {
            await connection.ExecuteAsync(
                "ALTER TABLE GenerationSettings ADD COLUMN UserInterfaceFontFamily TEXT NOT NULL DEFAULT 'Inter';");
        }

        var extraGenerationColumns = new (string Name, string Definition)[]
        {
            ("MaxContextTokens", "INTEGER NOT NULL DEFAULT 200000"),
            ("EnableMediaSending", "INTEGER NOT NULL DEFAULT 1"),
            ("AllowModelMedia", "INTEGER NOT NULL DEFAULT 0"),
            ("EnableHtmlGeneration", "INTEGER NOT NULL DEFAULT 0"),
            ("HtmlAggressiveness", "INTEGER NOT NULL DEFAULT 50"),
            ("HtmlGenerationMode", "TEXT NOT NULL DEFAULT 'Минимум'"),
            ("OfferStartupMessageTranslation", "INTEGER NOT NULL DEFAULT 1"),
            ("StartupTranslationProvider", "TEXT NOT NULL DEFAULT 'Google Translate'"),
            ("MainCharacterName", "TEXT NOT NULL DEFAULT ''"),
            ("TopP", "REAL NOT NULL DEFAULT 0.9"),
            ("FrequencyPenalty", "REAL NOT NULL DEFAULT 0"),
            ("PresencePenalty", "REAL NOT NULL DEFAULT 0"),
            ("UncapContext", "INTEGER NOT NULL DEFAULT 1"),
            ("SwipesPerGeneration", "INTEGER NOT NULL DEFAULT 1"),
            ("StreamResponse", "INTEGER NOT NULL DEFAULT 0"),
            ("Seed", "INTEGER NOT NULL DEFAULT -1"),
            ("CharacterNameInsertion", "TEXT NOT NULL DEFAULT '(По умолчанию)'"),
            ("ContinuePostfix", "TEXT NOT NULL DEFAULT '(Пробел)'"),
            ("ContinuePrefill", "INTEGER NOT NULL DEFAULT 0"),
            ("MergeSystemMessages", "INTEGER NOT NULL DEFAULT 1"),
            ("EnableTools", "INTEGER NOT NULL DEFAULT 0"),
            ("InterleavedThinking", "TEXT NOT NULL DEFAULT 'С момента последнего сообщения пользователя'"),
            ("SendInlineMedia", "INTEGER NOT NULL DEFAULT 0"),
            ("InlineImageQuality", "TEXT NOT NULL DEFAULT 'Автоопределение'"),
            ("RequestReasoning", "INTEGER NOT NULL DEFAULT 0"),
            ("ReasoningEffort", "TEXT NOT NULL DEFAULT 'Авто'"),
            ("Verbosity", "TEXT NOT NULL DEFAULT 'Auto'"),
            ("LogitBiasPreset", "TEXT NOT NULL DEFAULT 'Default (none)'"),
            ("LogitBiasData", "TEXT NOT NULL DEFAULT '[]'"),
            ("CharacterPromptTemplate", "TEXT NOT NULL DEFAULT ''"),
            ("HtmlPromptMinimum", "TEXT NOT NULL DEFAULT ''"),
            ("HtmlPromptNormal", "TEXT NOT NULL DEFAULT ''"),
            ("HtmlPromptMaximum", "TEXT NOT NULL DEFAULT ''"),
            ("HtmlPromptAlways", "TEXT NOT NULL DEFAULT ''"),
            ("PostHistoryInstruction", "TEXT NOT NULL DEFAULT ''"),
            ("PostHistoryRole", "TEXT NOT NULL DEFAULT 'system'"),
            ("PostHistoryDepth", "INTEGER NOT NULL DEFAULT 0"),
            ("ImageGenerationProvider", "TEXT NOT NULL DEFAULT 'OpenAI'"),
            ("ImageGenerationBaseUrl", "TEXT NOT NULL DEFAULT 'https://api.openai.com/v1'"),
            ("ImageGenerationRawEndpoint", "INTEGER NOT NULL DEFAULT 0"),
            ("ImageGenerationApiKey", "TEXT NOT NULL DEFAULT ''"),
            ("ImageGenerationModel", "TEXT NOT NULL DEFAULT 'gpt-image-1'"),
            ("ImageGenerationSize", "TEXT NOT NULL DEFAULT '1024x1024'"),
            ("ImageGenerationQuality", "TEXT NOT NULL DEFAULT 'medium'"),
            ("EnableInlineImageGeneration", "INTEGER NOT NULL DEFAULT 0"),
            ("ImageGenerationAspectRatio", "TEXT NOT NULL DEFAULT '1:1'"),
            ("ImageGenerationImageSize", "TEXT NOT NULL DEFAULT '1K'"),
            ("ImageGenerationNegativePrompt", "TEXT NOT NULL DEFAULT ''"),
            ("ImageGenerationSteps", "INTEGER NOT NULL DEFAULT 23"),
            ("ImageGenerationSampler", "TEXT NOT NULL DEFAULT 'k_euler_ancestral'"),
            ("ImageGenerationGuidanceScale", "REAL NOT NULL DEFAULT 7"),
            ("ImageGenerationGuidanceRescale", "REAL NOT NULL DEFAULT 0"),
            ("ImageGenerationPollIntervalSeconds", "INTEGER NOT NULL DEFAULT 3"),
            ("ImageGenerationPollTimeoutSeconds", "INTEGER NOT NULL DEFAULT 600"),
            ("DescriptionExpansionPrompt", "TEXT NOT NULL DEFAULT ''"),
            ("FirstMessageExpansionPrompt", "TEXT NOT NULL DEFAULT ''")
        };

        foreach (var (columnName, definition) in extraGenerationColumns)
        {
            if (!genCols.Contains(columnName, StringComparer.OrdinalIgnoreCase))
            {
                await connection.ExecuteAsync($"ALTER TABLE GenerationSettings ADD COLUMN {columnName} {definition};");
            }
        }

        var memSettingsCols = (await connection.QueryAsync<string>(
            "SELECT name FROM pragma_table_info('MemorySettings');")).ToList();
        var extraMemorySettingsColumns = new (string Name, string Definition)[]
        {
            ("InjectionRole", "TEXT NOT NULL DEFAULT 'system'"),
            ("InjectionPosition", "INTEGER NOT NULL DEFAULT 1"),
            ("SummarizerTemperature", "REAL NOT NULL DEFAULT 0.2"),
            ("SummarizerMaxTokens", "INTEGER NOT NULL DEFAULT 1100"),
            ("SummarizerSystemPrompt", "TEXT NOT NULL DEFAULT ''"),
            ("SummarizerUserPromptTemplate", "TEXT NOT NULL DEFAULT ''"),
            ("MemoryInjectionWrapperTemplate", "TEXT NOT NULL DEFAULT ''"),
            ("SceneSectionHeader", "TEXT NOT NULL DEFAULT ''"),
            ("RoadmapSectionHeader", "TEXT NOT NULL DEFAULT ''"),
            ("LongTermSectionHeader", "TEXT NOT NULL DEFAULT ''"),
            ("DataBankSectionHeader", "TEXT NOT NULL DEFAULT ''"),
            ("EnableMultiQueryRag", "INTEGER NOT NULL DEFAULT 1"),
            ("MultiQueryCount", "INTEGER NOT NULL DEFAULT 4"),
            ("UseTurnBasedAging", "INTEGER NOT NULL DEFAULT 1"),
            ("AgingGraceMessages", "INTEGER NOT NULL DEFAULT 80"),
            ("AgingRatePerInterval", "REAL NOT NULL DEFAULT 0.08"),
            ("AgingFloor", "REAL NOT NULL DEFAULT 0.35"),
            ("EnableAutoCorePromotion", "INTEGER NOT NULL DEFAULT 1"),
            ("CorePromotionMinMessages", "INTEGER NOT NULL DEFAULT 20"),
            ("CorePromotionImportanceThreshold", "REAL NOT NULL DEFAULT 0.9"),
            ("EnableAutoConsolidation", "INTEGER NOT NULL DEFAULT 1"),
            ("ConsolidationMinRecords", "INTEGER NOT NULL DEFAULT 6"),
            ("SummarizationDelayMessages", "INTEGER NOT NULL DEFAULT 1"),
            ("RagProtectRecentMessages", "INTEGER NOT NULL DEFAULT 5"),
            ("RagQueryRecentMessages", "INTEGER NOT NULL DEFAULT 3"),
            ("SeparateDataBankInjection", "INTEGER NOT NULL DEFAULT 0"),
            ("DataBankInjectionRole", "TEXT NOT NULL DEFAULT 'system'"),
            ("DataBankInjectionPosition", "INTEGER NOT NULL DEFAULT 1"),
            ("DataBankInjectionDepth", "INTEGER NOT NULL DEFAULT 5"),
            ("DataBankInjectionWrapperTemplate", "TEXT NOT NULL DEFAULT ''"),
            ("EnablePopupMemories", "INTEGER NOT NULL DEFAULT 1"),
            ("PopupMemoryChancePercent", "INTEGER NOT NULL DEFAULT 10"),
            ("PopupMemoryFadePercent", "INTEGER NOT NULL DEFAULT 3"),
            ("StripMainNamesFromKeywords", "INTEGER NOT NULL DEFAULT 1"),
            ("EnableContinuityGuard", "INTEGER NOT NULL DEFAULT 1"),
            ("RagQueryRewritePrompt", "TEXT NOT NULL DEFAULT ''"),
            ("WrecSuggestionsSystemPrompt", "TEXT NOT NULL DEFAULT ''"),
            ("RoadwaySystemPrompt", "TEXT NOT NULL DEFAULT ''"),
            ("RoadwayImpersonatePrompt", "TEXT NOT NULL DEFAULT ''")
        };
        foreach (var (columnName, definition) in extraMemorySettingsColumns)
        {
            if (!memSettingsCols.Contains(columnName, StringComparer.OrdinalIgnoreCase))
            {
                await connection.ExecuteAsync($"ALTER TABLE MemorySettings ADD COLUMN {columnName} {definition};");
            }
        }

        var memEntryCols = (await connection.QueryAsync<string>(
            "SELECT name FROM pragma_table_info('MemoryEntries');")).ToList();
        foreach (var (columnName, definition) in new (string, string)[]
        {
            ("IsArchived", "INTEGER NOT NULL DEFAULT 0"),
            ("PopupChancePercent", "REAL NOT NULL DEFAULT 0"),
            ("EntityKey", "TEXT NOT NULL DEFAULT ''"),
            ("SourceType", "TEXT NOT NULL DEFAULT 'manual'")
        })
        {
            if (!memEntryCols.Contains(columnName, StringComparer.OrdinalIgnoreCase))
            {
                await connection.ExecuteAsync($"ALTER TABLE MemoryEntries ADD COLUMN {columnName} {definition};");
            }
        }

        foreach (var columnName in new[]
                 {
                     "StartupLocalModelBaseUrl",
                     "StartupLocalModelApiKey",
                     "StartupLocalModelName",
                     "GoogleTranslateApiKey"
                 })
        {
            if (genCols.Contains(columnName, StringComparer.OrdinalIgnoreCase))
            {
                await connection.ExecuteAsync($"ALTER TABLE GenerationSettings DROP COLUMN {columnName};");
            }
        }

        await connection.ExecuteAsync(
            "UPDATE GenerationSettings SET StartupTranslationProvider = 'Текущее API-подключение' WHERE StartupTranslationProvider = 'Своя локальная модель';");
    }
}
