using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

/// <summary>
/// Главный фасад Блока Памяти (Human Memory Engine).
/// Координирует рабочую, краткосрочную и долгосрочную память, Multi-Query Vector RAG, Data-Bank,
/// ультра-гибкие кейворды, автосаммари с задержкой (Qvink), авто-промоушен в Ядро и авто-консолидацию (NemoLore),
/// Popup+Fade и «Завершить сцену здесь» (ReMemory), а также хронологическую дорожную карту сюжета.
/// </summary>
public sealed class HumanMemoryEngine
{
    private readonly DatabaseService _db;
    private readonly MemoryEmbeddingService _embeddings;
    private readonly MemoryRetrievalEngine _retrieval;
    private readonly MemorySummarizerService _summarizer;
    private readonly DataBankChunker _chunker;
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _chatLocks = new();

    public HumanMemoryEngine(DatabaseService db, LlmClientService llm)
    {
        _db = db;
        _embeddings = new MemoryEmbeddingService(llm);
        _retrieval = new MemoryRetrievalEngine(_embeddings);
        _summarizer = new MemorySummarizerService(llm);
        _chunker = new DataBankChunker(_embeddings);
    }

    public async Task<MemoryContextResult> PrepareContextAsync(
        Chat chat,
        IReadOnlyList<Message> fullHistory,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile,
        bool recordUsage = true,
        string userName = "Игрок",
        CancellationToken cancellationToken = default)
    {
        var settings = await _db.GetMemorySettingsAsync();
        if (!settings.IsEnabled)
        {
            var visible = fullHistory.Where(m => m.Role == MessageRole.System || !m.IsHiddenFromContext).ToList();
            var rawTokens = fullHistory
                .Where(m => m.Role != MessageRole.System)
                .Sum(m => (int)Math.Ceiling((m.Content?.Length ?? 0) / 3.5));
            var visTokens = visible
                .Where(m => m.Role != MessageRole.System)
                .Sum(m => (int)Math.Ceiling((m.Content?.Length ?? 0) / 3.5));

            return new MemoryContextResult
            {
                OptimizedHistory = visible,
                OriginalHistoryTokens = rawTokens,
                OptimizedHistoryTokens = visTokens,
                HiddenMessagesCount = fullHistory.Count(m => m.Role != MessageRole.System && m.IsHiddenFromContext)
            };
        }

        var chatState = await _db.GetChatMemoryStateAsync(chat.Id);
        var memories = await _db.GetMemoryEntriesForChatAsync(chat.Id, chat.CharacterName);
        var docs = await _db.GetDataBankDocumentsAsync(chat.Id, chat.CharacterName);
        var chunks = await _db.GetDataBankChunksForDocumentsAsync(docs.Where(d => d.IsEnabled).Select(d => d.Id));
        var roadmap = await _db.GetRoadmapNodesAsync(chat.Id);
        var embeddingProfile = ResolveEmbeddingProfile(settings, profiles, activeProfile);

        // Multi-Query RAG Planner (Horae)
        List<string>? multiQueries = null;
        if (settings.EnableMultiQueryRag)
        {
            var visibleDialog = fullHistory
                .Where(m => m.Role != MessageRole.System && !m.IsHiddenFromContext && !m.IsExcludedFromMemory && !string.IsNullOrWhiteSpace(m.Content))
                .ToList();
            var summarizerProfile = ResolveSummarizerProfile(settings, profiles, activeProfile);
            multiQueries = await _summarizer.GenerateMultiRagQueriesAsync(
                chat,
                visibleDialog,
                chatState,
                settings,
                summarizerProfile,
                userName,
                allowLlmCall: recordUsage,
                cancellationToken: cancellationToken);
        }

        var result = await _retrieval.BuildContextAsync(
            chat,
            fullHistory,
            settings,
            chatState,
            memories,
            docs,
            chunks,
            roadmap,
            embeddingProfile,
            multiQueries: multiQueries,
            userName: userName,
            allowPopupRoll: recordUsage,
            cancellationToken: cancellationToken);

        if (recordUsage)
        {
            var currentTurn = fullHistory.Count(m => m.Role != MessageRole.System);
            if (result.RecalledMemoryIds.Count > 0)
                await _db.MarkMemoriesRecalledAsync(result.RecalledMemoryIds, currentTurn);
            if (result.PopupTriggeredMemoryIds.Count > 0)
                await _db.FadePopupMemoriesAsync(result.PopupTriggeredMemoryIds, settings.PopupMemoryFadePercent);
            if (result.EstimatedTokensSaved > 0)
                await _db.AddChatTokensSavedAsync(chat.Id, result.EstimatedTokensSaved);
        }

        return result;
    }

    public async Task<SummarizerPromptPreview> BuildSummarizerPreviewAsync(
        Chat chat,
        IReadOnlyList<Message> allMessages,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile,
        string userName,
        MemorySettings? overrideSettings = null)
    {
        var settings = overrideSettings ?? await _db.GetMemorySettingsAsync();
        var chatState = await _db.GetChatMemoryStateAsync(chat.Id);
        var dialog = allMessages
            .Where(m => m.Role != MessageRole.System && !m.IsExcludedFromMemory && !string.IsNullOrWhiteSpace(m.Content))
            .OrderBy(m => m.SequenceNumber)
            .ToList();

        var unsummarized = dialog
            .Where(m => m.SequenceNumber > chatState.LastSummarizedSeq)
            .Take(24)
            .ToList();

        if (unsummarized.Count == 0 && dialog.Count > 0)
            unsummarized = dialog.TakeLast(Math.Min(8, dialog.Count)).ToList();

        var summarizerProfile = ResolveSummarizerProfile(settings, profiles, activeProfile);
        return _summarizer.BuildSummarizerPreview(chat, unsummarized, chatState, settings, summarizerProfile, userName);
    }

    public async Task<MemoryConsolidationReport> ConsolidateIfNeededAsync(
        Chat chat,
        IReadOnlyList<Message> allMessages,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile,
        string userName,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        var settings = await _db.GetMemorySettingsAsync();
        if (!settings.IsEnabled || (!force && !settings.AutoSummarizeEnabled))
            return new MemoryConsolidationReport { WasExecuted = false };

        var gate = _chatLocks.GetOrAdd(chat.Id, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(force ? 5000 : 0, cancellationToken))
            return new MemoryConsolidationReport { WasExecuted = false };

        try
        {
            var chatState = await _db.GetChatMemoryStateAsync(chat.Id);
            var dialog = allMessages
                .Where(m => m.Role != MessageRole.System && !m.IsExcludedFromMemory && !string.IsNullOrWhiteSpace(m.Content))
                .OrderBy(m => m.SequenceNumber)
                .ToList();

            // Qvink Summarization Delay: в авто-режиме не трогаем самые свежие N реплик (защита от свайпов)
            var delay = force ? 0 : Math.Clamp(settings.SummarizationDelayMessages, 0, 10);
            var eligibleCount = Math.Max(0, dialog.Count - delay);
            var eligibleDialog = dialog.Take(eligibleCount).ToList();

            var unsummarized = eligibleDialog
                .Where(m => m.SequenceNumber > chatState.LastSummarizedSeq)
                .ToList();

            var threshold = Math.Clamp(settings.AutoSummarizeEveryMessages, 2, 60);
            if (!force && unsummarized.Count < threshold)
                return new MemoryConsolidationReport { WasExecuted = false };

            if (unsummarized.Count == 0)
                return new MemoryConsolidationReport { WasExecuted = false };

            var batch = unsummarized.Take(24).ToList();
            var summarizerProfile = ResolveSummarizerProfile(settings, profiles, activeProfile);
            var embeddingProfile = ResolveEmbeddingProfile(settings, profiles, activeProfile);
            var existingMemories = await _db.GetMemoryEntriesForChatAsync(chat.Id, chat.CharacterName);

            var payload = await _summarizer.ExtractMemoryUpdateAsync(
                chat,
                batch,
                chatState,
                settings,
                summarizerProfile,
                userName,
                existingMemories,
                cancellationToken);

            var startSeq = batch[0].SequenceNumber;
            var endSeq = batch[^1].SequenceNumber;
            var newMemoriesCount = 0;
            var updatedMemoriesCount = 0;

            // 1. Запись краткосрочной памяти
            if (!string.IsNullOrWhiteSpace(payload.ShortSummary))
            {
                var rawKw = KeywordRuleEngine.ExtractAutoKeywords(payload.ShortSummary, 6);
                var stEntry = new MemoryEntry
                {
                    ChatId = chat.Id,
                    CharacterName = chat.CharacterName,
                    Scope = MemoryScope.Chat,
                    Tier = MemoryTier.ShortTerm,
                    Title = $"Эпизод #{startSeq}–#{endSeq}",
                    Content = payload.ShortSummary,
                    CompressedContent = ProgrammaticTextCompressor.Compress(payload.ShortSummary, settings.CompressionLevel),
                    Keywords = settings.StripMainNamesFromKeywords
                        ? MemorySummarizerService.StripMainNames(rawKw, chat.CharacterName, userName)
                        : rawKw,
                    Location = payload.CurrentLocation,
                    Participants = payload.PresentCharacters,
                    Importance = 0.72,
                    DecayStrength = 1.0,
                    SourceStartSeq = startSeq,
                    SourceEndSeq = endSeq,
                    SourceType = "auto",
                    IsEnabled = true
                };

                await SaveMemoryWithEmbeddingAsync(stEntry, settings, embeddingProfile, cancellationToken);
                existingMemories.Add(stEntry);
                newMemoriesCount++;
            }

            // 2. Извлечённые факты с поддержкой Update-by-ID (WREC/NemoLore) и дедупликацией
            foreach (var fact in payload.Facts)
            {
                if (fact.UpdateId > 0)
                {
                    var target = existingMemories.FirstOrDefault(m => m.Id == fact.UpdateId && m.ChatId == chat.Id);
                    if (target is not null)
                    {
                        target.Title = fact.Title;
                        target.Content = fact.Content;
                        target.CompressedContent = ProgrammaticTextCompressor.Compress(fact.Content, settings.CompressionLevel);
                        target.Keywords = string.IsNullOrWhiteSpace(fact.Keywords) ? target.Keywords : fact.Keywords;
                        target.Location = string.IsNullOrWhiteSpace(fact.Location) ? target.Location : fact.Location;
                        target.Importance = Math.Max(target.Importance, fact.Importance);
                        target.EntityKey = string.IsNullOrWhiteSpace(fact.EntityKey) ? target.EntityKey : fact.EntityKey;
                        target.SourceEndSeq = endSeq;
                        target.LastAccessedAt = DateTime.UtcNow;
                        await SaveMemoryWithEmbeddingAsync(target, settings, embeddingProfile, cancellationToken);
                        updatedMemoriesCount++;
                        continue;
                    }
                }

                var isDuplicate = existingMemories.Any(m =>
                    !m.IsArchived &&
                    (string.Equals(m.Content.Trim(), fact.Content.Trim(), StringComparison.OrdinalIgnoreCase) ||
                     MemoryEmbeddingService.ComputeLexicalOverlap(m.Content, fact.Content) >= 0.85));

                if (isDuplicate)
                    continue;

                var entry = new MemoryEntry
                {
                    ChatId = chat.Id,
                    CharacterName = chat.CharacterName,
                    Scope = MemoryScope.Chat,
                    Tier = fact.Tier,
                    Title = fact.Title,
                    Content = fact.Content,
                    CompressedContent = ProgrammaticTextCompressor.Compress(fact.Content, settings.CompressionLevel),
                    Keywords = fact.Keywords,
                    Location = fact.Location,
                    Participants = payload.PresentCharacters,
                    Importance = fact.Importance,
                    DecayStrength = 1.0,
                    PopupChancePercent = settings.PopupMemoryChancePercent,
                    EntityKey = string.IsNullOrWhiteSpace(fact.EntityKey)
                        ? DeriveEntityKey(fact.Title, fact.Keywords)
                        : fact.EntityKey,
                    SourceType = "auto",
                    SourceStartSeq = startSeq,
                    SourceEndSeq = endSeq,
                    IsEnabled = true
                };

                await SaveMemoryWithEmbeddingAsync(entry, settings, embeddingProfile, cancellationToken);
                existingMemories.Add(entry);
                newMemoriesCount++;
            }

            // 3. Дорожная карта сюжета
            var existingRoadmap = await _db.GetRoadmapNodesAsync(chat.Id);
            var nextOrder = existingRoadmap.Count == 0 ? 1 : existingRoadmap.Max(n => n.OrderIndex) + 1;
            var newNodesCount = 0;

            foreach (var ev in payload.RoadmapEvents)
            {
                var node = new PlotRoadmapNode
                {
                    ChatId = chat.Id,
                    OrderIndex = nextOrder++,
                    InWorldTime = ev.InWorldTime,
                    Title = ev.Title,
                    Summary = ev.Summary,
                    EventType = ev.EventType,
                    LocationFrom = ev.LocationFrom,
                    LocationTo = ev.LocationTo,
                    Participants = ev.Participants,
                    Consequences = ev.Consequences,
                    Significance = ev.Significance,
                    IsKeyMilestone = ev.IsKeyMilestone,
                    SourceStartSeq = startSeq,
                    SourceEndSeq = endSeq
                };

                await _db.SaveRoadmapNodeAsync(node);
                newNodesCount++;
            }

            // 4. NemoLore Auto Core Promotion: особо важные факты со временем становятся несгораемым Ядром
            var corePromoted = 0;
            if (settings.EnableAutoCorePromotion && dialog.Count >= Math.Max(5, settings.CorePromotionMinMessages))
            {
                var promoThreshold = Math.Clamp(settings.CorePromotionImportanceThreshold, 0.5, 1.0);
                var toPromote = existingMemories
                    .Where(m => m.ChatId == chat.Id
                                && !m.IsArchived
                                && m.IsEnabled
                                && m.Tier != MemoryTier.Core
                                && m.Tier != MemoryTier.ShortTerm
                                && (m.Importance >= promoThreshold || (m.AccessCount >= 5 && m.Importance >= 0.80)))
                    .Take(3)
                    .ToList();

                foreach (var item in toPromote)
                {
                    item.Tier = MemoryTier.Core;
                    item.DecayStrength = 1.0;
                    await _db.SaveMemoryEntryAsync(item);
                    corePromoted++;
                }
            }

            // 5. NemoLore Auto Consolidation: схлопывание >= N мелких записей одной сущности в единую плотную запись
            var consolidatedCount = 0;
            if (settings.EnableAutoConsolidation)
            {
                consolidatedCount = await RunEntityConsolidationAsync(
                    chat, existingMemories, settings, embeddingProfile, cancellationToken);
            }

            // 6. Обновляем оперативное состояние сцены чата
            chatState.LastSummarizedSeq = endSeq;
            if (!string.IsNullOrWhiteSpace(payload.ShortSummary))
                chatState.ActiveSceneSummary = payload.ShortSummary;
            if (!string.IsNullOrWhiteSpace(payload.CurrentLocation))
                chatState.CurrentLocation = payload.CurrentLocation;
            if (!string.IsNullOrWhiteSpace(payload.PresentCharacters))
                chatState.PresentCharacters = payload.PresentCharacters;
            if (!string.IsNullOrWhiteSpace(payload.ActiveMood))
                chatState.ActiveMood = payload.ActiveMood;
            if (!string.IsNullOrWhiteSpace(payload.OpenThreads))
                chatState.OpenThreads = payload.OpenThreads;

            await _db.SaveChatMemoryStateAsync(chatState);

            return new MemoryConsolidationReport
            {
                WasExecuted = true,
                UsedLlmApi = payload.UsedLlmApi,
                ModeUsedLabel = payload.ModeLabel,
                ProcessedMessages = batch.Count,
                NewMemoriesAdded = newMemoriesCount,
                UpdatedMemoriesCount = updatedMemoriesCount,
                CorePromotedCount = corePromoted,
                ConsolidatedCount = consolidatedCount,
                NewRoadmapNodesAdded = newNodesCount,
                CurrentLocation = chatState.CurrentLocation,
                Summary = payload.ShortSummary,
                Warning = payload.Warning
            };
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Сохраняет отдельную реплику чата в долгосрочную память (кнопка «Запомнить в память»).</summary>
    public async Task<MemoryEntry> CreateMemoryFromMessageAsync(
        Chat chat,
        Message message,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile,
        string userName,
        CancellationToken cancellationToken = default)
    {
        var settings = await _db.GetMemorySettingsAsync();
        var embeddingProfile = ResolveEmbeddingProfile(settings, profiles, activeProfile);
        var chatState = await _db.GetChatMemoryStateAsync(chat.Id);

        var speaker = message.IsUser ? (string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim()) : chat.CharacterName;
        var cleanBody = message.Content.Length > 700
            ? ProgrammaticTextCompressor.Compress(message.Content, CompressionLevel.Light, 650)
            : message.Content.Trim();
        var rawKw = KeywordRuleEngine.ExtractAutoKeywords(cleanBody, 6);
        var kw = settings.StripMainNamesFromKeywords
            ? MemorySummarizerService.StripMainNames(rawKw, chat.CharacterName, userName)
            : rawKw;

        var entry = new MemoryEntry
        {
            ChatId = chat.Id,
            CharacterName = chat.CharacterName,
            Scope = MemoryScope.Chat,
            Tier = MemoryTier.Episodic,
            Title = $"Памятная реплика #{message.SequenceNumber} ({speaker})",
            Content = $"{speaker}: {cleanBody}",
            CompressedContent = ProgrammaticTextCompressor.Compress(cleanBody, settings.CompressionLevel),
            Keywords = kw,
            Location = chatState.CurrentLocation,
            Participants = chatState.PresentCharacters,
            Importance = 0.86,
            DecayStrength = 1.0,
            PopupChancePercent = settings.PopupMemoryChancePercent,
            EntityKey = DeriveEntityKey(speaker, kw),
            SourceType = "pinned_msg",
            SourceStartSeq = message.SequenceNumber,
            SourceEndSeq = message.SequenceNumber,
            IsPinned = false,
            IsEnabled = true
        };

        await SaveMemoryWithEmbeddingAsync(entry, settings, embeddingProfile, cancellationToken);
        await _db.UpdateMessageMemoryFlagsAsync(message.Id, isMemoryPinned: true, isExcludedFromMemory: false);
        message.IsMemoryPinned = true;
        message.IsExcludedFromMemory = false;
        return entry;
    }

    /// <summary>
    /// ReMemory «Завершить сцену здесь»: сжимает сообщения до выбранной реплики в 1 запись долгосрочной памяти,
    /// добавляет веху на дорожную карту и НЕДЕСТРУКТИВНО скрывает эти реплики из активного контекста LLM.
    /// </summary>
    public async Task<(MemoryEntry Memory, int HiddenCount)> EndSceneAtMessageAsync(
        Chat chat,
        IReadOnlyList<Message> allMessages,
        Message boundaryMessage,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile,
        string userName,
        CancellationToken cancellationToken = default)
    {
        var settings = await _db.GetMemorySettingsAsync();
        var chatState = await _db.GetChatMemoryStateAsync(chat.Id);
        var summarizerProfile = ResolveSummarizerProfile(settings, profiles, activeProfile);
        var embeddingProfile = ResolveEmbeddingProfile(settings, profiles, activeProfile);

        var slice = allMessages
            .Where(m => m.Role != MessageRole.System
                        && !m.IsHiddenFromContext
                        && !m.IsExcludedFromMemory
                        && m.SequenceNumber <= boundaryMessage.SequenceNumber
                        && !string.IsNullOrWhiteSpace(m.Content))
            .OrderBy(m => m.SequenceNumber)
            .ToList();

        var (title, summary, keywords, location) = await _summarizer.SummarizeSceneSliceAsync(
            chat, slice, chatState, settings, summarizerProfile, userName, cancellationToken);

        var startSeq = slice.Count > 0 ? slice[0].SequenceNumber : boundaryMessage.SequenceNumber;
        var endSeq = boundaryMessage.SequenceNumber;

        var entry = new MemoryEntry
        {
            ChatId = chat.Id,
            CharacterName = chat.CharacterName,
            Scope = MemoryScope.Chat,
            Tier = MemoryTier.LongTerm,
            Title = title,
            Content = summary,
            CompressedContent = ProgrammaticTextCompressor.Compress(summary, settings.CompressionLevel),
            Keywords = keywords,
            Location = location,
            Participants = chatState.PresentCharacters,
            Importance = 0.85,
            DecayStrength = 1.0,
            PopupChancePercent = settings.PopupMemoryChancePercent,
            EntityKey = DeriveEntityKey(title, keywords),
            SourceType = "scene_end",
            SourceStartSeq = startSeq,
            SourceEndSeq = endSeq,
            IsEnabled = true
        };

        await SaveMemoryWithEmbeddingAsync(entry, settings, embeddingProfile, cancellationToken);

        // Веха на дорожной карте
        var roadmap = await _db.GetRoadmapNodesAsync(chat.Id);
        var nextOrder = roadmap.Count == 0 ? 1 : roadmap.Max(n => n.OrderIndex) + 1;
        await _db.SaveRoadmapNodeAsync(new PlotRoadmapNode
        {
            ChatId = chat.Id,
            OrderIndex = nextOrder,
            Title = title,
            Summary = summary,
            EventType = RoadmapEventType.Event,
            LocationTo = location,
            Participants = chatState.PresentCharacters,
            Significance = 4,
            IsKeyMilestone = true,
            SourceStartSeq = startSeq,
            SourceEndSeq = endSeq
        });

        await _db.HideMessagesUpToSeqAsync(chat.Id, endSeq);
        var hiddenCount = 0;
        foreach (var m in allMessages.Where(m => m.SequenceNumber <= endSeq && !m.IsHiddenFromContext))
        {
            m.IsHiddenFromContext = true;
            hiddenCount++;
        }

        if (endSeq > chatState.LastSummarizedSeq)
        {
            chatState.LastSummarizedSeq = endSeq;
            chatState.ActiveSceneSummary = summary;
            if (!string.IsNullOrWhiteSpace(location))
                chatState.CurrentLocation = location;
            await _db.SaveChatMemoryStateAsync(chatState);
        }

        return (entry, hiddenCount);
    }

    private async Task<int> RunEntityConsolidationAsync(
        Chat chat,
        List<MemoryEntry> existingMemories,
        MemorySettings settings,
        ConnectionProfile? embeddingProfile,
        CancellationToken cancellationToken)
    {
        var minRecords = Math.Clamp(settings.ConsolidationMinRecords, 3, 25);
        var groups = existingMemories
            .Where(m => m.ChatId == chat.Id
                        && !m.IsArchived
                        && m.IsEnabled
                        && !m.IsPinned
                        && m.Tier != MemoryTier.Core
                        && m.Tier != MemoryTier.ShortTerm
                        && !string.IsNullOrWhiteSpace(m.EntityKey))
            .GroupBy(m => m.EntityKey.Trim().ToLowerInvariant())
            .Where(g => g.Count() >= minRecords)
            .ToList();

        var consolidated = 0;
        foreach (var group in groups)
        {
            var members = group.OrderBy(m => m.SourceStartSeq).ThenBy(m => m.Id).ToList();
            var label = members[0].EntityKey.Trim();
            var mergedContent = string.Join(" ", members.Select(m => m.Content.Trim()));
            var compact = ProgrammaticTextCompressor.Compress(mergedContent, CompressionLevel.Balanced, 550);
            var mergedKeywords = string.Join(", ", members
                .SelectMany(m => (m.Keywords ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                .Select(k => k.Trim())
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(10));

            var mergedEntry = new MemoryEntry
            {
                ChatId = chat.Id,
                CharacterName = chat.CharacterName,
                Scope = MemoryScope.Chat,
                Tier = MemoryTier.LongTerm,
                Title = $"Сводка о «{label}» ({members.Count} фактов)",
                Content = compact,
                CompressedContent = ProgrammaticTextCompressor.Compress(compact, CompressionLevel.Aggressive, 340),
                Keywords = mergedKeywords,
                Location = members.LastOrDefault(m => !string.IsNullOrWhiteSpace(m.Location))?.Location ?? string.Empty,
                Participants = members.LastOrDefault(m => !string.IsNullOrWhiteSpace(m.Participants))?.Participants ?? string.Empty,
                Importance = Math.Min(0.95, members.Max(m => m.Importance) + 0.05),
                DecayStrength = 1.0,
                PopupChancePercent = settings.PopupMemoryChancePercent,
                EntityKey = label,
                SourceType = "consolidated",
                SourceStartSeq = members.Min(m => m.SourceStartSeq),
                SourceEndSeq = members.Max(m => m.SourceEndSeq),
                IsEnabled = true
            };

            await SaveMemoryWithEmbeddingAsync(mergedEntry, settings, embeddingProfile, cancellationToken);
            await _db.ArchiveMemoryEntriesAsync(members.Select(m => m.Id));
            foreach (var old in members)
            {
                old.IsArchived = true;
                old.IsEnabled = false;
            }
            existingMemories.Add(mergedEntry);
            consolidated++;
        }

        return consolidated;
    }

    private static string DeriveEntityKey(string title, string keywords)
    {
        var firstKw = (keywords ?? string.Empty)
            .Split(new[] { ',', ';', '&', '|' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(k => k.Trim().TrimEnd('*'))
            .FirstOrDefault(k => k.Length >= 3);
        if (!string.IsNullOrWhiteSpace(firstKw))
            return firstKw;

        var firstWord = (title ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(w => w.Length >= 3);
        return firstWord ?? string.Empty;
    }

    public async Task<int> SaveMemoryWithEmbeddingAsync(
        MemoryEntry entry,
        MemorySettings? settings = null,
        ConnectionProfile? embeddingProfile = null,
        CancellationToken cancellationToken = default)
    {
        settings ??= await _db.GetMemorySettingsAsync();
        if (string.IsNullOrWhiteSpace(entry.CompressedContent))
            entry.CompressedContent = ProgrammaticTextCompressor.Compress(entry.Content, settings.CompressionLevel);

        var vectorText = $"{entry.Title}\n{entry.Content}\n{entry.Location} {entry.Participants}";
        var (vec, modelId) = await _embeddings.ComputeEmbeddingAsync(vectorText, settings, embeddingProfile, cancellationToken);
        entry.EmbeddingModel = modelId;
        entry.EmbeddingBlob = MemoryEmbeddingService.SerializeVector(vec);

        return await _db.SaveMemoryEntryAsync(entry);
    }

    public async Task<int> SaveDataBankDocumentAsync(
        DataBankDocument document,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile,
        CancellationToken cancellationToken = default)
    {
        var settings = await _db.GetMemorySettingsAsync();
        var embeddingProfile = ResolveEmbeddingProfile(settings, profiles, activeProfile);
        var chunks = await _chunker.BuildChunksAsync(document, settings, embeddingProfile, cancellationToken);
        return await _db.SaveDataBankDocumentWithChunksAsync(document, chunks);
    }

    public async Task<(int MemoriesIndexed, int ChunksIndexed)> ReindexChatVectorsAsync(
        Chat chat,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile,
        CancellationToken cancellationToken = default)
    {
        var settings = await _db.GetMemorySettingsAsync();
        var embeddingProfile = ResolveEmbeddingProfile(settings, profiles, activeProfile);

        var memories = await _db.GetMemoryEntriesForChatAsync(chat.Id, chat.CharacterName);
        foreach (var entry in memories)
        {
            entry.CompressedContent = ProgrammaticTextCompressor.Compress(entry.Content, settings.CompressionLevel);
            var text = $"{entry.Title}\n{entry.Content}\n{entry.Location} {entry.Participants}";
            var (vec, modelId) = await _embeddings.ComputeEmbeddingAsync(text, settings, embeddingProfile, cancellationToken);
            entry.EmbeddingModel = modelId;
            entry.EmbeddingBlob = MemoryEmbeddingService.SerializeVector(vec);
            await _db.SaveMemoryEntryAsync(entry);
        }

        var docs = await _db.GetDataBankDocumentsAsync(chat.Id, chat.CharacterName);
        var totalChunks = 0;
        foreach (var doc in docs)
        {
            var chunks = await _chunker.BuildChunksAsync(doc, settings, embeddingProfile, cancellationToken);
            await _db.SaveDataBankDocumentWithChunksAsync(doc, chunks);
            totalChunks += chunks.Count;
        }

        return (memories.Count, totalChunks);
    }

    public static ConnectionProfile? ResolveSummarizerProfile(
        MemorySettings settings,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile)
    {
        if (settings.SummarizerMode == SummarizerProviderMode.ProgrammaticOnly)
            return null;

        if (settings.SummarizerMode == SummarizerProviderMode.DedicatedCheapProfile && settings.SummarizerProfileId > 0)
        {
            if (activeProfile is not null && activeProfile.Id == settings.SummarizerProfileId)
                return activeProfile;
            var dedicated = profiles.FirstOrDefault(p => p.Id == settings.SummarizerProfileId);
            if (dedicated is not null && !string.IsNullOrWhiteSpace(dedicated.BaseUrl))
                return dedicated;
        }

        return activeProfile;
    }

    public static ConnectionProfile? ResolveEmbeddingProfile(
        MemorySettings settings,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile)
    {
        if (settings.EmbeddingMode != EmbeddingProviderMode.OpenAiCompatibleApi)
            return null;

        if (settings.EmbeddingProfileId > 0)
        {
            if (activeProfile is not null && activeProfile.Id == settings.EmbeddingProfileId)
                return activeProfile;
            var dedicated = profiles.FirstOrDefault(p => p.Id == settings.EmbeddingProfileId);
            if (dedicated is not null && !string.IsNullOrWhiteSpace(dedicated.BaseUrl))
                return dedicated;
        }

        return activeProfile;
    }
}
