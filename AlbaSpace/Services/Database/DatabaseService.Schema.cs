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
    public async Task InitializeAsync()
    {
        await using var connection = await OpenConnectionAsync();

        await connection.ExecuteAsync("PRAGMA journal_mode = WAL;");
        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS Chats (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL DEFAULT '',
                IsFavorite INTEGER NOT NULL DEFAULT 0,
                CharacterName TEXT NOT NULL DEFAULT 'Ассистент'
            );
            """);

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS GenerationPresets (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL UNIQUE,
                Temperature REAL NOT NULL DEFAULT 0.60,
                MaxTokens INTEGER NOT NULL DEFAULT 8192,
                MaxContextTokens INTEGER NOT NULL DEFAULT 200000,
                EnableMediaSending INTEGER NOT NULL,
                AllowModelMedia INTEGER NOT NULL,
                EnableHtmlGeneration INTEGER NOT NULL,
                HtmlAggressiveness INTEGER NOT NULL,
                HtmlGenerationMode TEXT NOT NULL,
                SystemPrompt TEXT NOT NULL
            );
            """);

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS PromptModules (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                Content TEXT NOT NULL,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                SortOrder INTEGER NOT NULL DEFAULT 0
            );
            """);

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS Messages (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ChatId INTEGER NOT NULL,
                Role INTEGER NOT NULL,
                Content TEXT NOT NULL,
                SequenceNumber INTEGER NOT NULL,
                CreatedAt TEXT NOT NULL,
                GroupId TEXT NOT NULL DEFAULT '',
                VariantIndex INTEGER NOT NULL DEFAULT 0,
                IsSelected INTEGER NOT NULL DEFAULT 1,
                IsPinned INTEGER NOT NULL DEFAULT 0,
                GenerationSeconds REAL NOT NULL DEFAULT 0,
                MicroSummary TEXT NOT NULL DEFAULT '',
                IsMemoryPinned INTEGER NOT NULL DEFAULT 0,
                IsExcludedFromMemory INTEGER NOT NULL DEFAULT 0,
                IsHiddenFromContext INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (ChatId) REFERENCES Chats(Id) ON DELETE CASCADE
            );
            """);

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS ConnectionProfiles (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                BaseUrl TEXT NOT NULL,
                ApiKey TEXT NOT NULL,
                ModelName TEXT,
                IsActive INTEGER NOT NULL
            );
            """);

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS GenerationSettings (
                Id INTEGER PRIMARY KEY,
                Temperature REAL NOT NULL DEFAULT 0.60,
                MaxTokens INTEGER NOT NULL DEFAULT 8192,
                MaxContextTokens INTEGER NOT NULL DEFAULT 200000,
                EnableMediaSending INTEGER NOT NULL DEFAULT 1,
                AllowModelMedia INTEGER NOT NULL DEFAULT 0,
                EnableHtmlGeneration INTEGER NOT NULL DEFAULT 0,
                HtmlAggressiveness INTEGER NOT NULL DEFAULT 50,
                HtmlGenerationMode TEXT NOT NULL DEFAULT 'Минимум',
                SystemPrompt TEXT NOT NULL,
                UserAvatarPath TEXT NOT NULL DEFAULT '',
                BackgroundImagePath TEXT NOT NULL DEFAULT '',
                UserInterfaceFontFamily TEXT NOT NULL DEFAULT 'Inter',
                OfferStartupMessageTranslation INTEGER NOT NULL DEFAULT 1,
                StartupTranslationProvider TEXT NOT NULL DEFAULT 'Google Translate',
                MainCharacterName TEXT NOT NULL DEFAULT '',
                CharacterPromptTemplate TEXT NOT NULL DEFAULT '',
                HtmlPromptMinimum TEXT NOT NULL DEFAULT '',
                HtmlPromptNormal TEXT NOT NULL DEFAULT '',
                HtmlPromptMaximum TEXT NOT NULL DEFAULT '',
                HtmlPromptAlways TEXT NOT NULL DEFAULT '',
                PostHistoryInstruction TEXT NOT NULL DEFAULT '',
                PostHistoryRole TEXT NOT NULL DEFAULT 'system',
                PostHistoryDepth INTEGER NOT NULL DEFAULT 1,
                DescriptionExpansionPrompt TEXT NOT NULL DEFAULT '',
                FirstMessageExpansionPrompt TEXT NOT NULL DEFAULT ''
            );
            """);

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS MemorySettings (
                Id INTEGER PRIMARY KEY,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                WorkingMemoryMessages INTEGER NOT NULL DEFAULT 16,
                EnableHistoryWindowCompression INTEGER NOT NULL DEFAULT 1,
                CompressionLevel INTEGER NOT NULL DEFAULT 2,
                MemoryTokenBudget INTEGER NOT NULL DEFAULT 1800,
                InjectionDepth INTEGER NOT NULL DEFAULT 4,
                AutoSummarizeEnabled INTEGER NOT NULL DEFAULT 1,
                AutoSummarizeEveryMessages INTEGER NOT NULL DEFAULT 8,
                SummarizerMode INTEGER NOT NULL DEFAULT 1,
                SummarizerProfileId INTEGER NOT NULL DEFAULT 0,
                SummarizerModelOverride TEXT NOT NULL DEFAULT '',
                EmbeddingMode INTEGER NOT NULL DEFAULT 0,
                EmbeddingProfileId INTEGER NOT NULL DEFAULT 0,
                EmbeddingModelOverride TEXT NOT NULL DEFAULT 'text-embedding-3-small',
                TopKMemories INTEGER NOT NULL DEFAULT 6,
                TopKDataBankChunks INTEGER NOT NULL DEFAULT 3,
                MinRelevanceScore REAL NOT NULL DEFAULT 0.22,
                KeywordScanDepth INTEGER NOT NULL DEFAULT 6,
                EnableRecursiveKeywords INTEGER NOT NULL DEFAULT 1,
                EnableForgettingCurve INTEGER NOT NULL DEFAULT 1,
                ForgettingHalfLifeDays REAL NOT NULL DEFAULT 14.0,
                IncludeRoadmapInContext INTEGER NOT NULL DEFAULT 1,
                MaxRoadmapNodesInContext INTEGER NOT NULL DEFAULT 10,
                DataBankChunkSize INTEGER NOT NULL DEFAULT 650,
                DataBankChunkOverlap INTEGER NOT NULL DEFAULT 120,
                InjectionRole TEXT NOT NULL DEFAULT 'system',
                InjectionPosition INTEGER NOT NULL DEFAULT 1,
                SummarizerTemperature REAL NOT NULL DEFAULT 0.2,
                SummarizerMaxTokens INTEGER NOT NULL DEFAULT 1100,
                SummarizerSystemPrompt TEXT NOT NULL DEFAULT '',
                SummarizerUserPromptTemplate TEXT NOT NULL DEFAULT '',
                MemoryInjectionWrapperTemplate TEXT NOT NULL DEFAULT '',
                SceneSectionHeader TEXT NOT NULL DEFAULT '',
                RoadmapSectionHeader TEXT NOT NULL DEFAULT '',
                LongTermSectionHeader TEXT NOT NULL DEFAULT '',
                DataBankSectionHeader TEXT NOT NULL DEFAULT '',
                EnableMultiQueryRag INTEGER NOT NULL DEFAULT 1,
                MultiQueryCount INTEGER NOT NULL DEFAULT 4,
                UseTurnBasedAging INTEGER NOT NULL DEFAULT 1,
                AgingGraceMessages INTEGER NOT NULL DEFAULT 80,
                AgingRatePerInterval REAL NOT NULL DEFAULT 0.08,
                AgingFloor REAL NOT NULL DEFAULT 0.35,
                EnableAutoCorePromotion INTEGER NOT NULL DEFAULT 1,
                CorePromotionMinMessages INTEGER NOT NULL DEFAULT 20,
                CorePromotionImportanceThreshold REAL NOT NULL DEFAULT 0.9,
                EnableAutoConsolidation INTEGER NOT NULL DEFAULT 1,
                ConsolidationMinRecords INTEGER NOT NULL DEFAULT 6,
                SummarizationDelayMessages INTEGER NOT NULL DEFAULT 1,
                RagProtectRecentMessages INTEGER NOT NULL DEFAULT 5,
                RagQueryRecentMessages INTEGER NOT NULL DEFAULT 3,
                SeparateDataBankInjection INTEGER NOT NULL DEFAULT 0,
                DataBankInjectionRole TEXT NOT NULL DEFAULT 'system',
                DataBankInjectionPosition INTEGER NOT NULL DEFAULT 1,
                DataBankInjectionDepth INTEGER NOT NULL DEFAULT 5,
                DataBankInjectionWrapperTemplate TEXT NOT NULL DEFAULT '',
                EnablePopupMemories INTEGER NOT NULL DEFAULT 1,
                PopupMemoryChancePercent INTEGER NOT NULL DEFAULT 10,
                PopupMemoryFadePercent INTEGER NOT NULL DEFAULT 3,
                StripMainNamesFromKeywords INTEGER NOT NULL DEFAULT 1,
                EnableContinuityGuard INTEGER NOT NULL DEFAULT 1,
                RagQueryRewritePrompt TEXT NOT NULL DEFAULT '',
                WrecSuggestionsSystemPrompt TEXT NOT NULL DEFAULT '',
                RoadwaySystemPrompt TEXT NOT NULL DEFAULT '',
                RoadwayImpersonatePrompt TEXT NOT NULL DEFAULT ''
            );
            """);

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS ChatMemoryStates (
                ChatId INTEGER PRIMARY KEY,
                LastSummarizedSeq INTEGER NOT NULL DEFAULT 0,
                ActiveSceneSummary TEXT NOT NULL DEFAULT '',
                CurrentLocation TEXT NOT NULL DEFAULT '',
                PresentCharacters TEXT NOT NULL DEFAULT '',
                ActiveMood TEXT NOT NULL DEFAULT '',
                OpenThreads TEXT NOT NULL DEFAULT '',
                TotalTokensSaved INTEGER NOT NULL DEFAULT 0,
                UpdatedAt TEXT NOT NULL,
                FOREIGN KEY (ChatId) REFERENCES Chats(Id) ON DELETE CASCADE
            );
            """);

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS MemoryEntries (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ChatId INTEGER NOT NULL,
                CharacterName TEXT NOT NULL DEFAULT '',
                Scope INTEGER NOT NULL DEFAULT 0,
                Tier INTEGER NOT NULL DEFAULT 1,
                Title TEXT NOT NULL DEFAULT '',
                Content TEXT NOT NULL,
                CompressedContent TEXT NOT NULL DEFAULT '',
                Keywords TEXT NOT NULL DEFAULT '',
                Location TEXT NOT NULL DEFAULT '',
                Participants TEXT NOT NULL DEFAULT '',
                Importance REAL NOT NULL DEFAULT 0.65,
                DecayStrength REAL NOT NULL DEFAULT 1.0,
                AccessCount INTEGER NOT NULL DEFAULT 0,
                CooldownTurns INTEGER NOT NULL DEFAULT 0,
                StickyTurns INTEGER NOT NULL DEFAULT 0,
                LastTriggeredTurn INTEGER NOT NULL DEFAULT -1000,
                IsPinned INTEGER NOT NULL DEFAULT 0,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                IsArchived INTEGER NOT NULL DEFAULT 0,
                PopupChancePercent REAL NOT NULL DEFAULT 0,
                EntityKey TEXT NOT NULL DEFAULT '',
                SourceType TEXT NOT NULL DEFAULT 'manual',
                SourceStartSeq INTEGER NOT NULL DEFAULT 0,
                SourceEndSeq INTEGER NOT NULL DEFAULT 0,
                EmbeddingModel TEXT NOT NULL DEFAULT '',
                EmbeddingBlob BLOB,
                CreatedAt TEXT NOT NULL,
                LastAccessedAt TEXT NOT NULL,
                FOREIGN KEY (ChatId) REFERENCES Chats(Id) ON DELETE CASCADE
            );
            """);

        await connection.ExecuteAsync(
            "CREATE INDEX IF NOT EXISTS IX_MemoryEntries_Chat_Tier ON MemoryEntries(ChatId, Tier, IsEnabled);");
        await connection.ExecuteAsync(
            "CREATE INDEX IF NOT EXISTS IX_MemoryEntries_Scope_Char ON MemoryEntries(Scope, CharacterName);");

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS DataBankDocuments (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ChatId INTEGER,
                CharacterName TEXT NOT NULL DEFAULT '',
                Scope INTEGER NOT NULL DEFAULT 0,
                Title TEXT NOT NULL,
                SourceFileName TEXT NOT NULL DEFAULT '',
                Content TEXT NOT NULL,
                Keywords TEXT NOT NULL DEFAULT '',
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                ChunkCount INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL,
                FOREIGN KEY (ChatId) REFERENCES Chats(Id) ON DELETE CASCADE
            );
            """);

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS DataBankChunks (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DocumentId INTEGER NOT NULL,
                ChunkIndex INTEGER NOT NULL,
                Content TEXT NOT NULL,
                CompressedContent TEXT NOT NULL DEFAULT '',
                Keywords TEXT NOT NULL DEFAULT '',
                EmbeddingModel TEXT NOT NULL DEFAULT '',
                EmbeddingBlob BLOB,
                FOREIGN KEY (DocumentId) REFERENCES DataBankDocuments(Id) ON DELETE CASCADE
            );
            """);

        await connection.ExecuteAsync(
            "CREATE INDEX IF NOT EXISTS IX_DataBankChunks_Doc ON DataBankChunks(DocumentId, ChunkIndex);");

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS PlotRoadmapNodes (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ChatId INTEGER NOT NULL,
                OrderIndex INTEGER NOT NULL,
                ChapterLabel TEXT NOT NULL DEFAULT '',
                InWorldTime TEXT NOT NULL DEFAULT '',
                Title TEXT NOT NULL,
                Summary TEXT NOT NULL DEFAULT '',
                EventType INTEGER NOT NULL DEFAULT 0,
                LocationFrom TEXT NOT NULL DEFAULT '',
                LocationTo TEXT NOT NULL DEFAULT '',
                Participants TEXT NOT NULL DEFAULT '',
                Consequences TEXT NOT NULL DEFAULT '',
                Significance INTEGER NOT NULL DEFAULT 3,
                IsKeyMilestone INTEGER NOT NULL DEFAULT 0,
                SourceStartSeq INTEGER NOT NULL DEFAULT 0,
                SourceEndSeq INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL,
                FOREIGN KEY (ChatId) REFERENCES Chats(Id) ON DELETE CASCADE
            );
            """);

        await connection.ExecuteAsync(
            "CREATE INDEX IF NOT EXISTS IX_PlotRoadmapNodes_Chat_Order ON PlotRoadmapNodes(ChatId, OrderIndex);");

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS ChatSceneStates (
                ChatId INTEGER PRIMARY KEY,
                PayloadJson TEXT NOT NULL DEFAULT '{}',
                UpdatedAt TEXT NOT NULL,
                FOREIGN KEY (ChatId) REFERENCES Chats(Id) ON DELETE CASCADE
            );
            """);

        await connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS Lorebooks (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                DataJson TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            """);

        await MigrateAsync(connection);

        var memSettingsCount = await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM MemorySettings;");
        if (memSettingsCount == 0)
        {
            await connection.ExecuteAsync("INSERT INTO MemorySettings (Id) VALUES (1);");
        }

        var profilesCount = await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ConnectionProfiles;");
        if (profilesCount == 0)
        {
            var defaultProfile = new ConnectionProfile
            {
                Name = "Основной профиль",
                IsActive = true
            };

            var oldTableExists = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='ApiSettings';");

            if (oldTableExists > 0)
            {
                var oldSettings = await connection.QueryFirstOrDefaultAsync<LegacyApiSettings>(
                    "SELECT Id, BaseUrl, ApiKey, ModelName FROM ApiSettings WHERE Id = 1;");

                if (oldSettings is not null)
                {
                    defaultProfile.BaseUrl = oldSettings.BaseUrl;
                    defaultProfile.ApiKey = oldSettings.ApiKey;
                    defaultProfile.ModelName = oldSettings.ModelName;
                }
            }

            await connection.ExecuteAsync("""
                INSERT INTO ConnectionProfiles (Name, BaseUrl, ApiKey, ModelName, IsActive)
                VALUES (@Name, @BaseUrl, @ApiKey, @ModelName, @IsActive);
                """, defaultProfile);
        }

        var genCount = await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM GenerationSettings;");
        if (genCount == 0)
        {
            await connection.ExecuteAsync("""
                INSERT INTO GenerationSettings
                    (Id, Temperature, MaxTokens, MaxContextTokens, EnableMediaSending, AllowModelMedia,
                     EnableHtmlGeneration, HtmlAggressiveness, HtmlGenerationMode, SystemPrompt, UserAvatarPath)
                VALUES (1, 0.60, 8192, 200000, 1, 0, 0, 50, 'Минимум', '', '');
                """);
        }

        var chatsCount = await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Chats;");
        if (chatsCount == 0)
        {
            var now = DateTime.UtcNow;
            var defaultChat = new Chat
            {
                Title = "Новый чат",
                CreatedAt = now,
                UpdatedAt = now.ToString("O"),
                CharacterName = "Ассистент"
            };

            await connection.ExecuteAsync("""
                INSERT INTO Chats (Title, CreatedAt, UpdatedAt, IsFavorite, CharacterName)
                VALUES (@Title, @CreatedAt, @UpdatedAt, 0, @CharacterName);
                """, defaultChat);
        }
    }
}
