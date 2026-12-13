using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public partial class DatabaseService
{
    // --- Настройки Блока Памяти ---

    public async Task<MemorySettings> GetMemorySettingsAsync()
    {
        await using var connection = await OpenConnectionAsync();
        var settings = await connection.QueryFirstOrDefaultAsync<MemorySettings>(
            "SELECT * FROM MemorySettings WHERE Id = 1;");
        return settings ?? MemorySettings.CreateDefault();
    }

    public async Task SaveMemorySettingsAsync(MemorySettings settings)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("""
            INSERT INTO MemorySettings (
                Id, IsEnabled, WorkingMemoryMessages, EnableHistoryWindowCompression, CompressionLevel,
                MemoryTokenBudget, InjectionDepth, AutoSummarizeEnabled, AutoSummarizeEveryMessages,
                SummarizerMode, SummarizerProfileId, SummarizerModelOverride,
                EmbeddingMode, EmbeddingProfileId, EmbeddingModelOverride,
                TopKMemories, TopKDataBankChunks, MinRelevanceScore, KeywordScanDepth,
                EnableRecursiveKeywords, EnableForgettingCurve, ForgettingHalfLifeDays,
                IncludeRoadmapInContext, MaxRoadmapNodesInContext, DataBankChunkSize, DataBankChunkOverlap,
                InjectionRole, InjectionPosition, SummarizerTemperature, SummarizerMaxTokens,
                SummarizerSystemPrompt, SummarizerUserPromptTemplate, MemoryInjectionWrapperTemplate,
                SceneSectionHeader, RoadmapSectionHeader, LongTermSectionHeader, DataBankSectionHeader,
                EnableMultiQueryRag, MultiQueryCount, UseTurnBasedAging, AgingGraceMessages, AgingRatePerInterval, AgingFloor,
                EnableAutoCorePromotion, CorePromotionMinMessages, CorePromotionImportanceThreshold,
                EnableAutoConsolidation, ConsolidationMinRecords, SummarizationDelayMessages,
                RagProtectRecentMessages, RagQueryRecentMessages,
                SeparateDataBankInjection, DataBankInjectionRole, DataBankInjectionPosition, DataBankInjectionDepth, DataBankInjectionWrapperTemplate,
                EnablePopupMemories, PopupMemoryChancePercent, PopupMemoryFadePercent,
                StripMainNamesFromKeywords, EnableContinuityGuard,
                RagQueryRewritePrompt, WrecSuggestionsSystemPrompt, RoadwaySystemPrompt, RoadwayImpersonatePrompt
            )
            VALUES (
                1, @IsEnabled, @WorkingMemoryMessages, @EnableHistoryWindowCompression, @CompressionLevel,
                @MemoryTokenBudget, @InjectionDepth, @AutoSummarizeEnabled, @AutoSummarizeEveryMessages,
                @SummarizerMode, @SummarizerProfileId, @SummarizerModelOverride,
                @EmbeddingMode, @EmbeddingProfileId, @EmbeddingModelOverride,
                @TopKMemories, @TopKDataBankChunks, @MinRelevanceScore, @KeywordScanDepth,
                @EnableRecursiveKeywords, @EnableForgettingCurve, @ForgettingHalfLifeDays,
                @IncludeRoadmapInContext, @MaxRoadmapNodesInContext, @DataBankChunkSize, @DataBankChunkOverlap,
                @InjectionRole, @InjectionPosition, @SummarizerTemperature, @SummarizerMaxTokens,
                @SummarizerSystemPrompt, @SummarizerUserPromptTemplate, @MemoryInjectionWrapperTemplate,
                @SceneSectionHeader, @RoadmapSectionHeader, @LongTermSectionHeader, @DataBankSectionHeader,
                @EnableMultiQueryRag, @MultiQueryCount, @UseTurnBasedAging, @AgingGraceMessages, @AgingRatePerInterval, @AgingFloor,
                @EnableAutoCorePromotion, @CorePromotionMinMessages, @CorePromotionImportanceThreshold,
                @EnableAutoConsolidation, @ConsolidationMinRecords, @SummarizationDelayMessages,
                @RagProtectRecentMessages, @RagQueryRecentMessages,
                @SeparateDataBankInjection, @DataBankInjectionRole, @DataBankInjectionPosition, @DataBankInjectionDepth, @DataBankInjectionWrapperTemplate,
                @EnablePopupMemories, @PopupMemoryChancePercent, @PopupMemoryFadePercent,
                @StripMainNamesFromKeywords, @EnableContinuityGuard,
                @RagQueryRewritePrompt, @WrecSuggestionsSystemPrompt, @RoadwaySystemPrompt, @RoadwayImpersonatePrompt
            )
            ON CONFLICT(Id) DO UPDATE SET
                IsEnabled = excluded.IsEnabled,
                WorkingMemoryMessages = excluded.WorkingMemoryMessages,
                EnableHistoryWindowCompression = excluded.EnableHistoryWindowCompression,
                CompressionLevel = excluded.CompressionLevel,
                MemoryTokenBudget = excluded.MemoryTokenBudget,
                InjectionDepth = excluded.InjectionDepth,
                AutoSummarizeEnabled = excluded.AutoSummarizeEnabled,
                AutoSummarizeEveryMessages = excluded.AutoSummarizeEveryMessages,
                SummarizerMode = excluded.SummarizerMode,
                SummarizerProfileId = excluded.SummarizerProfileId,
                SummarizerModelOverride = excluded.SummarizerModelOverride,
                EmbeddingMode = excluded.EmbeddingMode,
                EmbeddingProfileId = excluded.EmbeddingProfileId,
                EmbeddingModelOverride = excluded.EmbeddingModelOverride,
                TopKMemories = excluded.TopKMemories,
                TopKDataBankChunks = excluded.TopKDataBankChunks,
                MinRelevanceScore = excluded.MinRelevanceScore,
                KeywordScanDepth = excluded.KeywordScanDepth,
                EnableRecursiveKeywords = excluded.EnableRecursiveKeywords,
                EnableForgettingCurve = excluded.EnableForgettingCurve,
                ForgettingHalfLifeDays = excluded.ForgettingHalfLifeDays,
                IncludeRoadmapInContext = excluded.IncludeRoadmapInContext,
                MaxRoadmapNodesInContext = excluded.MaxRoadmapNodesInContext,
                DataBankChunkSize = excluded.DataBankChunkSize,
                DataBankChunkOverlap = excluded.DataBankChunkOverlap,
                InjectionRole = excluded.InjectionRole,
                InjectionPosition = excluded.InjectionPosition,
                SummarizerTemperature = excluded.SummarizerTemperature,
                SummarizerMaxTokens = excluded.SummarizerMaxTokens,
                SummarizerSystemPrompt = excluded.SummarizerSystemPrompt,
                SummarizerUserPromptTemplate = excluded.SummarizerUserPromptTemplate,
                MemoryInjectionWrapperTemplate = excluded.MemoryInjectionWrapperTemplate,
                SceneSectionHeader = excluded.SceneSectionHeader,
                RoadmapSectionHeader = excluded.RoadmapSectionHeader,
                LongTermSectionHeader = excluded.LongTermSectionHeader,
                DataBankSectionHeader = excluded.DataBankSectionHeader,
                EnableMultiQueryRag = excluded.EnableMultiQueryRag,
                MultiQueryCount = excluded.MultiQueryCount,
                UseTurnBasedAging = excluded.UseTurnBasedAging,
                AgingGraceMessages = excluded.AgingGraceMessages,
                AgingRatePerInterval = excluded.AgingRatePerInterval,
                AgingFloor = excluded.AgingFloor,
                EnableAutoCorePromotion = excluded.EnableAutoCorePromotion,
                CorePromotionMinMessages = excluded.CorePromotionMinMessages,
                CorePromotionImportanceThreshold = excluded.CorePromotionImportanceThreshold,
                EnableAutoConsolidation = excluded.EnableAutoConsolidation,
                ConsolidationMinRecords = excluded.ConsolidationMinRecords,
                SummarizationDelayMessages = excluded.SummarizationDelayMessages,
                RagProtectRecentMessages = excluded.RagProtectRecentMessages,
                RagQueryRecentMessages = excluded.RagQueryRecentMessages,
                SeparateDataBankInjection = excluded.SeparateDataBankInjection,
                DataBankInjectionRole = excluded.DataBankInjectionRole,
                DataBankInjectionPosition = excluded.DataBankInjectionPosition,
                DataBankInjectionDepth = excluded.DataBankInjectionDepth,
                DataBankInjectionWrapperTemplate = excluded.DataBankInjectionWrapperTemplate,
                EnablePopupMemories = excluded.EnablePopupMemories,
                PopupMemoryChancePercent = excluded.PopupMemoryChancePercent,
                PopupMemoryFadePercent = excluded.PopupMemoryFadePercent,
                StripMainNamesFromKeywords = excluded.StripMainNamesFromKeywords,
                EnableContinuityGuard = excluded.EnableContinuityGuard,
                RagQueryRewritePrompt = excluded.RagQueryRewritePrompt,
                WrecSuggestionsSystemPrompt = excluded.WrecSuggestionsSystemPrompt,
                RoadwaySystemPrompt = excluded.RoadwaySystemPrompt,
                RoadwayImpersonatePrompt = excluded.RoadwayImpersonatePrompt;
            """, settings);
    }

    // --- Оперативное состояние памяти чата ---

    public async Task<ChatMemoryState> GetChatMemoryStateAsync(int chatId)
    {
        await using var connection = await OpenConnectionAsync();
        var state = await connection.QueryFirstOrDefaultAsync<ChatMemoryState>(
            "SELECT * FROM ChatMemoryStates WHERE ChatId = @ChatId;",
            new { ChatId = chatId });

        return state ?? new ChatMemoryState
        {
            ChatId = chatId,
            UpdatedAt = DateTime.UtcNow
        };
    }

    public async Task SaveChatMemoryStateAsync(ChatMemoryState state)
    {
        state.UpdatedAt = DateTime.UtcNow;
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("""
            INSERT INTO ChatMemoryStates (
                ChatId, LastSummarizedSeq, ActiveSceneSummary, CurrentLocation,
                PresentCharacters, ActiveMood, OpenThreads, TotalTokensSaved, UpdatedAt
            )
            VALUES (
                @ChatId, @LastSummarizedSeq, @ActiveSceneSummary, @CurrentLocation,
                @PresentCharacters, @ActiveMood, @OpenThreads, @TotalTokensSaved, @UpdatedAt
            )
            ON CONFLICT(ChatId) DO UPDATE SET
                LastSummarizedSeq = excluded.LastSummarizedSeq,
                ActiveSceneSummary = excluded.ActiveSceneSummary,
                CurrentLocation = excluded.CurrentLocation,
                PresentCharacters = excluded.PresentCharacters,
                ActiveMood = excluded.ActiveMood,
                OpenThreads = excluded.OpenThreads,
                TotalTokensSaved = excluded.TotalTokensSaved,
                UpdatedAt = excluded.UpdatedAt;
            """, state);
    }

    public async Task AddChatTokensSavedAsync(int chatId, int tokensSaved)
    {
        if (tokensSaved <= 0)
            return;

        var state = await GetChatMemoryStateAsync(chatId);
        state.TotalTokensSaved += tokensSaved;
        await SaveChatMemoryStateAsync(state);
    }

    // --- Записи памяти (краткосрочная, долгосрочная, факты, отношения, ядро) ---

    public async Task<List<MemoryEntry>> GetMemoryEntriesForChatAsync(int chatId, string? characterName = null)
    {
        await using var connection = await OpenConnectionAsync();
        var charKey = (characterName ?? string.Empty).Trim();
        var rows = await connection.QueryAsync<MemoryEntry>("""
            SELECT * FROM MemoryEntries
            WHERE ChatId = @ChatId
               OR Scope = 2
               OR (Scope = 1 AND @CharacterName <> '' AND LOWER(TRIM(CharacterName)) = LOWER(@CharacterName))
            ORDER BY IsPinned DESC, Tier ASC, Importance DESC, LastAccessedAt DESC, Id DESC;
            """, new { ChatId = chatId, CharacterName = charKey });

        return rows.ToList();
    }

    public async Task<int> SaveMemoryEntryAsync(MemoryEntry entry)
    {
        await using var connection = await OpenConnectionAsync();
        if (entry.Id <= 0)
        {
            entry.CreatedAt = entry.CreatedAt == default ? DateTime.UtcNow : entry.CreatedAt;
            entry.LastAccessedAt = entry.LastAccessedAt == default ? DateTime.UtcNow : entry.LastAccessedAt;

            entry.Id = await connection.ExecuteScalarAsync<int>("""
                INSERT INTO MemoryEntries (
                    ChatId, CharacterName, Scope, Tier, Title, Content, CompressedContent,
                    Keywords, Location, Participants, Importance, DecayStrength, AccessCount,
                    CooldownTurns, StickyTurns, LastTriggeredTurn, IsPinned, IsEnabled,
                    IsArchived, PopupChancePercent, EntityKey, SourceType,
                    SourceStartSeq, SourceEndSeq, EmbeddingModel, EmbeddingBlob, CreatedAt, LastAccessedAt
                )
                VALUES (
                    @ChatId, @CharacterName, @Scope, @Tier, @Title, @Content, @CompressedContent,
                    @Keywords, @Location, @Participants, @Importance, @DecayStrength, @AccessCount,
                    @CooldownTurns, @StickyTurns, @LastTriggeredTurn, @IsPinned, @IsEnabled,
                    @IsArchived, @PopupChancePercent, @EntityKey, @SourceType,
                    @SourceStartSeq, @SourceEndSeq, @EmbeddingModel, @EmbeddingBlob, @CreatedAt, @LastAccessedAt
                );
                SELECT last_insert_rowid();
                """, entry);
            return entry.Id;
        }

        await connection.ExecuteAsync("""
            UPDATE MemoryEntries
            SET ChatId = @ChatId,
                CharacterName = @CharacterName,
                Scope = @Scope,
                Tier = @Tier,
                Title = @Title,
                Content = @Content,
                CompressedContent = @CompressedContent,
                Keywords = @Keywords,
                Location = @Location,
                Participants = @Participants,
                Importance = @Importance,
                DecayStrength = @DecayStrength,
                AccessCount = @AccessCount,
                CooldownTurns = @CooldownTurns,
                StickyTurns = @StickyTurns,
                LastTriggeredTurn = @LastTriggeredTurn,
                IsPinned = @IsPinned,
                IsEnabled = @IsEnabled,
                IsArchived = @IsArchived,
                PopupChancePercent = @PopupChancePercent,
                EntityKey = @EntityKey,
                SourceType = @SourceType,
                SourceStartSeq = @SourceStartSeq,
                SourceEndSeq = @SourceEndSeq,
                EmbeddingModel = @EmbeddingModel,
                EmbeddingBlob = @EmbeddingBlob,
                LastAccessedAt = @LastAccessedAt
            WHERE Id = @Id;
            """, entry);
        return entry.Id;
    }

    public async Task MarkMemoriesRecalledAsync(IEnumerable<int> memoryIds, int currentTurn)
    {
        var ids = memoryIds.Distinct().ToArray();
        if (ids.Length == 0)
            return;

        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("""
            UPDATE MemoryEntries
            SET AccessCount = AccessCount + 1,
                DecayStrength = MIN(1.0, DecayStrength + 0.12),
                LastTriggeredTurn = @CurrentTurn,
                LastAccessedAt = @Now
            WHERE Id IN @Ids;
            """, new { Ids = ids, CurrentTurn = currentTurn, Now = DateTime.UtcNow });
    }

    public async Task FadePopupMemoriesAsync(IEnumerable<int> memoryIds, double fadeStep)
    {
        var ids = memoryIds.Distinct().ToArray();
        if (ids.Length == 0 || fadeStep <= 0)
            return;

        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("""
            UPDATE MemoryEntries
            SET PopupChancePercent = MAX(0, PopupChancePercent - @FadeStep)
            WHERE Id IN @Ids;
            """, new { Ids = ids, FadeStep = fadeStep });
    }

    public async Task ArchiveMemoryEntriesAsync(IEnumerable<int> memoryIds)
    {
        var ids = memoryIds.Distinct().ToArray();
        if (ids.Length == 0)
            return;

        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("""
            UPDATE MemoryEntries
            SET IsArchived = 1, IsEnabled = 0
            WHERE Id IN @Ids;
            """, new { Ids = ids });
    }

    public async Task DeleteMemoryEntryAsync(int entryId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("DELETE FROM MemoryEntries WHERE Id = @Id;", new { Id = entryId });
    }

    // --- Data-Bank (документы и векторные чанки) ---

    public async Task<List<DataBankDocument>> GetDataBankDocumentsAsync(int chatId, string? characterName = null)
    {
        await using var connection = await OpenConnectionAsync();
        var charKey = (characterName ?? string.Empty).Trim();
        var rows = await connection.QueryAsync<DataBankDocument>("""
            SELECT * FROM DataBankDocuments
            WHERE Scope = 2
               OR (Scope = 1 AND @CharacterName <> '' AND LOWER(TRIM(CharacterName)) = LOWER(@CharacterName))
               OR (Scope = 0 AND ChatId = @ChatId)
            ORDER BY Scope DESC, UpdatedAt DESC, Id DESC;
            """, new { ChatId = chatId, CharacterName = charKey });

        return rows.ToList();
    }

    public async Task<List<DataBankChunk>> GetDataBankChunksForDocumentsAsync(IEnumerable<int> documentIds)
    {
        var ids = documentIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new List<DataBankChunk>();

        await using var connection = await OpenConnectionAsync();
        var rows = await connection.QueryAsync<DataBankChunk>("""
            SELECT * FROM DataBankChunks
            WHERE DocumentId IN @Ids
            ORDER BY DocumentId ASC, ChunkIndex ASC;
            """, new { Ids = ids });

        return rows.ToList();
    }

    public async Task<int> SaveDataBankDocumentWithChunksAsync(
        DataBankDocument document,
        IReadOnlyList<DataBankChunk> chunks)
    {
        document.ChunkCount = chunks.Count;
        document.UpdatedAt = DateTime.UtcNow;
        if (document.CreatedAt == default)
            document.CreatedAt = document.UpdatedAt;

        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        if (document.Id <= 0)
        {
            document.Id = await connection.ExecuteScalarAsync<int>("""
                INSERT INTO DataBankDocuments (
                    ChatId, CharacterName, Scope, Title, SourceFileName, Content,
                    Keywords, IsEnabled, ChunkCount, CreatedAt, UpdatedAt
                )
                VALUES (
                    @ChatId, @CharacterName, @Scope, @Title, @SourceFileName, @Content,
                    @Keywords, @IsEnabled, @ChunkCount, @CreatedAt, @UpdatedAt
                );
                SELECT last_insert_rowid();
                """, document, tx);
        }
        else
        {
            await connection.ExecuteAsync("""
                UPDATE DataBankDocuments
                SET ChatId = @ChatId,
                    CharacterName = @CharacterName,
                    Scope = @Scope,
                    Title = @Title,
                    SourceFileName = @SourceFileName,
                    Content = @Content,
                    Keywords = @Keywords,
                    IsEnabled = @IsEnabled,
                    ChunkCount = @ChunkCount,
                    UpdatedAt = @UpdatedAt
                WHERE Id = @Id;
                """, document, tx);

            await connection.ExecuteAsync(
                "DELETE FROM DataBankChunks WHERE DocumentId = @DocumentId;",
                new { DocumentId = document.Id },
                tx);
        }

        foreach (var chunk in chunks)
        {
            chunk.DocumentId = document.Id;
            await connection.ExecuteAsync("""
                INSERT INTO DataBankChunks (
                    DocumentId, ChunkIndex, Content, CompressedContent, Keywords, EmbeddingModel, EmbeddingBlob
                )
                VALUES (
                    @DocumentId, @ChunkIndex, @Content, @CompressedContent, @Keywords, @EmbeddingModel, @EmbeddingBlob
                );
                """, chunk, tx);
        }

        await tx.CommitAsync();
        return document.Id;
    }

    public async Task SetDataBankDocumentEnabledAsync(int documentId, bool isEnabled)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync(
            "UPDATE DataBankDocuments SET IsEnabled = @IsEnabled, UpdatedAt = @Now WHERE Id = @Id;",
            new { Id = documentId, IsEnabled = isEnabled, Now = DateTime.UtcNow });
    }

    public async Task DeleteDataBankDocumentAsync(int documentId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("DELETE FROM DataBankDocuments WHERE Id = @Id;", new { Id = documentId });
    }

    // --- Дорожная карта сюжета и перемещений ---

    public async Task<List<PlotRoadmapNode>> GetRoadmapNodesAsync(int chatId)
    {
        await using var connection = await OpenConnectionAsync();
        var rows = await connection.QueryAsync<PlotRoadmapNode>("""
            SELECT * FROM PlotRoadmapNodes
            WHERE ChatId = @ChatId
            ORDER BY OrderIndex ASC, Id ASC;
            """, new { ChatId = chatId });

        return rows.ToList();
    }

    public async Task<int> SaveRoadmapNodeAsync(PlotRoadmapNode node)
    {
        await using var connection = await OpenConnectionAsync();
        if (node.Id <= 0)
        {
            node.CreatedAt = node.CreatedAt == default ? DateTime.UtcNow : node.CreatedAt;
            if (node.OrderIndex <= 0)
            {
                var maxOrder = await connection.ExecuteScalarAsync<int>(
                    "SELECT COALESCE(MAX(OrderIndex), 0) FROM PlotRoadmapNodes WHERE ChatId = @ChatId;",
                    new { node.ChatId });
                node.OrderIndex = maxOrder + 1;
            }

            node.Id = await connection.ExecuteScalarAsync<int>("""
                INSERT INTO PlotRoadmapNodes (
                    ChatId, OrderIndex, ChapterLabel, InWorldTime, Title, Summary,
                    EventType, LocationFrom, LocationTo, Participants, Consequences,
                    Significance, IsKeyMilestone, SourceStartSeq, SourceEndSeq, CreatedAt
                )
                VALUES (
                    @ChatId, @OrderIndex, @ChapterLabel, @InWorldTime, @Title, @Summary,
                    @EventType, @LocationFrom, @LocationTo, @Participants, @Consequences,
                    @Significance, @IsKeyMilestone, @SourceStartSeq, @SourceEndSeq, @CreatedAt
                );
                SELECT last_insert_rowid();
                """, node);
            return node.Id;
        }

        await connection.ExecuteAsync("""
            UPDATE PlotRoadmapNodes
            SET OrderIndex = @OrderIndex,
                ChapterLabel = @ChapterLabel,
                InWorldTime = @InWorldTime,
                Title = @Title,
                Summary = @Summary,
                EventType = @EventType,
                LocationFrom = @LocationFrom,
                LocationTo = @LocationTo,
                Participants = @Participants,
                Consequences = @Consequences,
                Significance = @Significance,
                IsKeyMilestone = @IsKeyMilestone,
                SourceStartSeq = @SourceStartSeq,
                SourceEndSeq = @SourceEndSeq
            WHERE Id = @Id;
            """, node);
        return node.Id;
    }

    public async Task DeleteRoadmapNodeAsync(int nodeId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("DELETE FROM PlotRoadmapNodes WHERE Id = @Id;", new { Id = nodeId });
    }

    public async Task ClearChatMemoryAsync(int chatId)
    {
        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        await connection.ExecuteAsync("DELETE FROM MemoryEntries WHERE ChatId = @ChatId AND Scope = 0;", new { ChatId = chatId }, tx);
        await connection.ExecuteAsync("DELETE FROM PlotRoadmapNodes WHERE ChatId = @ChatId;", new { ChatId = chatId }, tx);
        await connection.ExecuteAsync("DELETE FROM ChatMemoryStates WHERE ChatId = @ChatId;", new { ChatId = chatId }, tx);

        await tx.CommitAsync();
    }
}
