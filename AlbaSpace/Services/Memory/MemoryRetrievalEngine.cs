using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

/// <summary>
/// Когнитивный движок выборки и сборки памяти:
/// Hybrid Multi-Query Vector RAG (Horae) + BM25 + 2-проходные кейворды +
/// ходовое старение с льготным периодом (NemoLore) / кривая забывания Эббингауза +
/// защита свежих сообщений и отдельная инъекция Data-Bank (VectorStorage) +
/// ностальгические Popup+Fade воспоминания (ReMemory) + дорожная карта сюжета.
/// </summary>
public sealed class MemoryRetrievalEngine
{
    private readonly MemoryEmbeddingService _embeddings;

    public MemoryRetrievalEngine(MemoryEmbeddingService embeddings)
    {
        _embeddings = embeddings;
    }

    public async Task<MemoryContextResult> BuildContextAsync(
        Chat chat,
        IReadOnlyList<Message> fullHistory,
        MemorySettings settings,
        ChatMemoryState chatState,
        IReadOnlyList<MemoryEntry> memories,
        IReadOnlyList<DataBankDocument> dataBankDocs,
        IReadOnlyList<DataBankChunk> dataBankChunks,
        IReadOnlyList<PlotRoadmapNode> roadmapNodes,
        ConnectionProfile? embeddingProfile,
        IReadOnlyList<string>? multiQueries = null,
        string userName = "Игрок",
        bool allowPopupRoll = true,
        CancellationToken cancellationToken = default)
    {
        // Скрытые сообщения (ReMemory «Завершить сцену здесь») никогда не попадают в активную историю LLM
        var hiddenCount = fullHistory.Count(m => m.Role != MessageRole.System && m.IsHiddenFromContext);
        var visibleHistory = fullHistory.Where(m => m.Role == MessageRole.System || !m.IsHiddenFromContext).ToList();

        var nonSystemHistory = visibleHistory
            .Where(m => m.Role != MessageRole.System && !string.IsNullOrWhiteSpace(m.Content))
            .ToList();
        var originalHistoryTokens = fullHistory
            .Where(m => m.Role != MessageRole.System && !string.IsNullOrWhiteSpace(m.Content))
            .Sum(m => EstimateTokens(m.Content));

        if (!settings.IsEnabled)
        {
            var visibleTokens = nonSystemHistory.Sum(m => EstimateTokens(m.Content));
            return new MemoryContextResult
            {
                OptimizedHistory = visibleHistory,
                OriginalHistoryTokens = originalHistoryTokens,
                OptimizedHistoryTokens = visibleTokens,
                HiddenMessagesCount = hiddenCount
            };
        }

        // Исключённые из памяти реплики не участвуют в поиске RAG и сканировании кейвордов
        var memoryEligibleHistory = nonSystemHistory.Where(m => !m.IsExcludedFromMemory).ToList();
        var currentTurn = fullHistory.Count(m => m.Role != MessageRole.System && !string.IsNullOrWhiteSpace(m.Content));
        var latestSeq = nonSystemHistory.Count > 0 ? nonSystemHistory[^1].SequenceNumber : 0;

        var scanDepth = Math.Max(4, settings.KeywordScanDepth);
        var recentTexts = memoryEligibleHistory
            .TakeLast(scanDepth)
            .Select(m => m.Content)
            .ToList();

        var queryWindowCount = Math.Clamp(settings.RagQueryRecentMessages, 1, 16);
        var primaryQueryText = string.Join("\n", memoryEligibleHistory.TakeLast(queryWindowCount).Select(m => m.Content));

        // Multi-Query RAG: основной запрос + разнонаправленные подзапросы без местоимений
        var effectiveQueries = new List<string>();
        if (!string.IsNullOrWhiteSpace(primaryQueryText))
            effectiveQueries.Add(primaryQueryText);

        var usedMultiQueries = new List<string>();
        if (settings.EnableMultiQueryRag && multiQueries is { Count: > 0 })
        {
            foreach (var mq in multiQueries.Where(q => !string.IsNullOrWhiteSpace(q)).Distinct(StringComparer.OrdinalIgnoreCase).Take(Math.Clamp(settings.MultiQueryCount, 1, 6)))
            {
                var trimmed = mq.Trim();
                usedMultiQueries.Add(trimmed);
                effectiveQueries.Add(trimmed);
            }
        }

        var queryVectors = new List<QueryVectorSpec>(effectiveQueries.Count);
        foreach (var q in effectiveQueries)
        {
            var (vec, modelId) = await _embeddings.ComputeEmbeddingAsync(q, settings, embeddingProfile, cancellationToken);
            var localVec = modelId == MemoryEmbeddingService.LocalModelId
                ? vec
                : MemoryEmbeddingService.ComputeLocalHybridVector(q);
            queryVectors.Add(new QueryVectorSpec(q, vec, modelId, localVec));
        }

        if (queryVectors.Count == 0)
        {
            var emptyLocal = MemoryEmbeddingService.ComputeLocalHybridVector(string.Empty);
            queryVectors.Add(new QueryVectorSpec(string.Empty, emptyLocal, MemoryEmbeddingService.LocalModelId, emptyLocal));
        }

        // VectorStorage Protect #: не дублируем воспоминания, чья исходная сцена ещё лежит в защищённом окне свежих реплик
        var protectCount = Math.Clamp(settings.RagProtectRecentMessages, 0, 30);
        var protectCutoffSeq = protectCount > 0 && nonSystemHistory.Count >= protectCount
            ? nonSystemHistory[^protectCount].SequenceNumber
            : int.MaxValue;

        var enabledMemories = memories
            .Where(m => m.IsEnabled && !m.IsArchived && !string.IsNullOrWhiteSpace(m.Content))
            .ToList();
        var now = DateTime.UtcNow;

        // 1. Первый проход: оцениваем все записи долгосрочной/эпизодической памяти
        var scoredMemories = new List<ScoredMemory>(enabledMemories.Count);
        foreach (var entry in enabledMemories.Where(m => m.Tier != MemoryTier.ShortTerm))
        {
            var eval = ScoreMemoryEntry(
                entry, queryVectors, recentTexts, settings, currentTurn, latestSeq, protectCutoffSeq, now);
            scoredMemories.Add(eval);
        }

        var selectedMemories = new List<ScoredMemory>();
        var selectedIds = new HashSet<int>();

        // Закреплённые и ядро всегда приоритетны
        foreach (var pinned in scoredMemories
                     .Where(s => s.Entry.IsPinned || s.Entry.Tier == MemoryTier.Core)
                     .OrderByDescending(s => s.Entry.Importance)
                     .ThenByDescending(s => s.Score))
        {
            selectedMemories.Add(pinned);
            selectedIds.Add(pinned.Entry.Id);
        }

        // Лучшие по релевантности в пределах TopKMemories (с учётом защиты свежих реплик)
        foreach (var candidate in scoredMemories
                     .Where(s => !selectedIds.Contains(s.Entry.Id)
                                 && (!s.IsInsideProtectWindow || s.KeywordMatched)
                                 && (s.KeywordMatched || s.Score >= settings.MinRelevanceScore))
                     .OrderByDescending(s => s.Score))
        {
            if (selectedMemories.Count >= Math.Max(1, settings.TopKMemories) + 3)
                break;
            selectedMemories.Add(candidate);
            selectedIds.Add(candidate.Entry.Id);
        }

        // 2. Второй проход (ассоциативный каскад кейвордов)
        var cascadeTexts = new List<string>(recentTexts);
        if (settings.EnableRecursiveKeywords && selectedMemories.Count > 0)
        {
            foreach (var sm in selectedMemories.Take(5))
                cascadeTexts.Add($"{sm.Entry.Title} {sm.Entry.Content} {sm.Entry.Location} {sm.Entry.Participants}");

            foreach (var candidate in scoredMemories.Where(s => !selectedIds.Contains(s.Entry.Id)))
            {
                if (string.IsNullOrWhiteSpace(candidate.Entry.Keywords))
                    continue;

                var kw = KeywordRuleEngine.Evaluate(
                    candidate.Entry.Keywords,
                    cascadeTexts,
                    cascadeTexts.Count,
                    currentTurn,
                    candidate.Entry.LastTriggeredTurn,
                    candidate.Entry.CooldownTurns,
                    candidate.Entry.StickyTurns);

                if (kw.Matched)
                {
                    var boosted = candidate with
                    {
                        Score = Math.Min(1.0, candidate.Score + 0.32 * kw.Weight),
                        KeywordMatched = true,
                        Reason = $"Каскад · Ключ: {kw.MatchedClause}"
                    };
                    selectedMemories.Add(boosted);
                    selectedIds.Add(candidate.Entry.Id);
                    if (selectedMemories.Count >= Math.Max(1, settings.TopKMemories) + 4)
                        break;
                }
            }
        }

        // 2.5 Ностальгические «всплывающие» воспоминания с затуханием (ReMemory Popup + Fade)
        var popupTriggeredIds = new List<int>();
        if (settings.EnablePopupMemories && allowPopupRoll && settings.PopupMemoryChancePercent > 0)
        {
            var popupCandidates = scoredMemories
                .Where(s => !selectedIds.Contains(s.Entry.Id)
                            && !s.IsInsideProtectWindow
                            && s.Entry.Importance >= 0.55
                            && (s.Entry.PopupChancePercent > 0 || s.Entry.AccessCount <= 2))
                .OrderByDescending(s => s.Entry.Importance)
                .ThenBy(s => s.Entry.AccessCount)
                .Take(6)
                .ToList();

            foreach (var candidate in popupCandidates)
            {
                var effectiveChance = candidate.Entry.PopupChancePercent > 0
                    ? candidate.Entry.PopupChancePercent
                    : settings.PopupMemoryChancePercent;
                effectiveChance = Math.Clamp(effectiveChance, 0, 50);
                if (effectiveChance <= 0)
                    continue;

                if (Random.Shared.NextDouble() * 100.0 <= effectiveChance)
                {
                    var popped = candidate with
                    {
                        Score = Math.Max(candidate.Score, 0.50),
                        IsPopupMemory = true,
                        Reason = $"Всплывшее воспоминание (шанс {effectiveChance:0}%)"
                    };
                    selectedMemories.Add(popped);
                    selectedIds.Add(candidate.Entry.Id);
                    popupTriggeredIds.Add(candidate.Entry.Id);
                    break; // Не более 1 ностальгического воспоминания за ход, чтобы не засорять контекст
                }
            }
        }

        // 3. Поиск по Data-Bank (Multi-Query RAG + BM25 + кейворды с учётом каскада)
        var enabledDocs = dataBankDocs.Where(d => d.IsEnabled).ToDictionary(d => d.Id);
        var scoredChunks = new List<ScoredChunk>();
        foreach (var chunk in dataBankChunks)
        {
            if (!enabledDocs.TryGetValue(chunk.DocumentId, out var doc))
                continue;

            var scored = ScoreDataBankChunk(
                doc, chunk, queryVectors, cascadeTexts, settings, currentTurn);

            if (scored.KeywordMatched || scored.Score >= settings.MinRelevanceScore)
                scoredChunks.Add(scored);
        }

        var selectedChunks = scoredChunks
            .OrderByDescending(c => c.Score)
            .Take(Math.Max(0, settings.TopKDataBankChunks))
            .ToList();

        // 4. Компоновка блока памяти строго в пределах MemoryTokenBudget
        var budgetTokens = Math.Clamp(settings.MemoryTokenBudget, 300, 12000);
        var wrapperTemplate = settings.GetEffectiveMemoryInjectionWrapperTemplate();
        var wrapperOverheadTokens = EstimateTokens(wrapperTemplate.Replace("{{memory_body}}", string.Empty, StringComparison.OrdinalIgnoreCase));
        var usedTokens = wrapperOverheadTokens;
        var traces = new List<MemoryRecallTraceItem>();
        var recalledIds = new List<int>();
        var bodySb = new StringBuilder();

        // 4.1 Текущая сцена и краткосрочная память
        var shortTermSummaries = enabledMemories
            .Where(m => m.Tier == MemoryTier.ShortTerm)
            .OrderByDescending(m => m.SourceEndSeq)
            .ThenByDescending(m => m.CreatedAt)
            .Take(3)
            .Reverse()
            .ToList();

        var sceneBlock = BuildSceneAndShortTermBlock(chatState, shortTermSummaries, settings.CompressionLevel, settings.GetEffectiveSceneSectionHeader());
        if (!string.IsNullOrWhiteSpace(sceneBlock))
        {
            var tok = EstimateTokens(sceneBlock);
            if (usedTokens + tok <= budgetTokens)
            {
                bodySb.AppendLine(sceneBlock);
                bodySb.AppendLine();
                usedTokens += tok;
                traces.Add(new MemoryRecallTraceItem("Сцена / КСП", "Оперативная сцена и сводка", 1.0, "Краткосрочная память", tok));
            }
        }

        // 4.2 Хронологическая дорожная карта сюжета и перемещений (с относительными якорями давности)
        if (settings.IncludeRoadmapInContext && roadmapNodes.Count > 0)
        {
            var roadmapBlock = BuildRoadmapBlock(
                roadmapNodes, settings.MaxRoadmapNodesInContext, chatState.CurrentLocation,
                settings.GetEffectiveRoadmapSectionHeader(), latestSeq);
            var tok = EstimateTokens(roadmapBlock);
            if (usedTokens + tok <= budgetTokens)
            {
                bodySb.AppendLine(roadmapBlock);
                bodySb.AppendLine();
                usedTokens += tok;
                traces.Add(new MemoryRecallTraceItem("Дорожная карта", $"Хронология ({roadmapNodes.Count} узлов)", 0.98, "Связность сюжета и локаций", tok));
            }
        }

        // 4.3 Долгосрочные воспоминания
        var ltmLines = new List<string>();
        foreach (var sm in selectedMemories.OrderByDescending(s => s.Entry.IsPinned).ThenByDescending(s => s.Score))
        {
            var remaining = budgetTokens - usedTokens;
            if (remaining < 45)
                break;

            var useCompressed = settings.CompressionLevel >= CompressionLevel.Balanced &&
                                !string.IsNullOrWhiteSpace(sm.Entry.CompressedContent) &&
                                (remaining < 400 || EstimateTokens(sm.Entry.Content) > 95);

            var body = useCompressed ? sm.Entry.CompressedContent : sm.Entry.Content;
            var metaParts = new List<string> { sm.IsPopupMemory ? "Всплывшее" : sm.Entry.TierLabel };
            if (!string.IsNullOrWhiteSpace(sm.Entry.Location))
                metaParts.Add($"Локация: {sm.Entry.Location}");

            var line = $"- [{string.Join(" | ", metaParts)}] {(string.IsNullOrWhiteSpace(sm.Entry.Title) ? "" : sm.Entry.Title + ": ")}{body}";
            var tok = EstimateTokens(line);
            if (usedTokens + tok > budgetTokens)
            {
                if (!useCompressed && !string.IsNullOrWhiteSpace(sm.Entry.CompressedContent))
                {
                    line = $"- [{string.Join(" | ", metaParts)}] {sm.Entry.CompressedContent}";
                    tok = EstimateTokens(line);
                }

                if (usedTokens + tok > budgetTokens)
                    continue;
            }

            ltmLines.Add(line);
            usedTokens += tok;
            recalledIds.Add(sm.Entry.Id);
            traces.Add(new MemoryRecallTraceItem(
                sm.IsPopupMemory ? "Popup" : sm.Entry.TierLabel,
                string.IsNullOrWhiteSpace(sm.Entry.Title) ? Truncate(body, 40) : sm.Entry.Title,
                sm.Score,
                sm.Reason,
                tok));
        }

        if (ltmLines.Count > 0)
        {
            bodySb.AppendLine(settings.GetEffectiveLongTermSectionHeader());
            foreach (var line in ltmLines)
                bodySb.AppendLine(line);
            bodySb.AppendLine();
        }

        // 4.4 Чанки из Data-Bank (внутри Блока Памяти ИЛИ отдельной инъекцией VectorStorage)
        var dbLines = new List<string>();
        var separateDataBankTokens = 0;
        var dbBudget = settings.SeparateDataBankInjection ? Math.Max(450, budgetTokens / 2) : budgetTokens;
        var dbUsed = settings.SeparateDataBankInjection ? 0 : usedTokens;

        foreach (var sc in selectedChunks)
        {
            var remaining = dbBudget - dbUsed;
            if (remaining < 55)
                break;

            var body = settings.CompressionLevel == CompressionLevel.Aggressive && !string.IsNullOrWhiteSpace(sc.Chunk.CompressedContent)
                ? sc.Chunk.CompressedContent
                : sc.Chunk.Content;

            var line = $"- [{sc.Document.Title}]: {body}";
            var tok = EstimateTokens(line);
            if (dbUsed + tok > dbBudget)
                continue;

            dbLines.Add(line);
            dbUsed += tok;
            if (!settings.SeparateDataBankInjection)
                usedTokens += tok;
            traces.Add(new MemoryRecallTraceItem("Data-Bank", sc.Document.Title, sc.Score, sc.Reason, tok));
        }

        var charLabel = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();
        var userLabel = string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim();
        var separateDataBankBlock = string.Empty;

        if (dbLines.Count > 0)
        {
            if (settings.SeparateDataBankInjection)
            {
                var dbBody = string.Join("\n", dbLines);
                var dbWrapper = settings.GetEffectiveDataBankInjectionWrapperTemplate();
                separateDataBankBlock = dbWrapper.Contains("{{databank_body}}", StringComparison.OrdinalIgnoreCase)
                    ? dbWrapper.Replace("{{databank_body}}", dbBody, StringComparison.OrdinalIgnoreCase)
                    : $"{dbWrapper}\n\n{dbBody}";
                separateDataBankBlock = separateDataBankBlock
                    .Replace("{{char}}", charLabel, StringComparison.OrdinalIgnoreCase)
                    .Replace("{{user}}", userLabel, StringComparison.OrdinalIgnoreCase)
                    .Trim();
                separateDataBankTokens = EstimateTokens(separateDataBankBlock);
            }
            else
            {
                bodySb.AppendLine(settings.GetEffectiveDataBankSectionHeader());
                foreach (var line in dbLines)
                    bodySb.AppendLine(line);
                bodySb.AppendLine();
            }
        }

        var rawMemoryBody = bodySb.ToString().Trim();
        var compiled = string.Empty;
        if (!string.IsNullOrWhiteSpace(rawMemoryBody))
        {
            compiled = wrapperTemplate.Contains("{{memory_body}}", StringComparison.OrdinalIgnoreCase)
                ? wrapperTemplate.Replace("{{memory_body}}", rawMemoryBody, StringComparison.OrdinalIgnoreCase)
                : $"{wrapperTemplate}\n\n{rawMemoryBody}";
            compiled = compiled
                .Replace("{{char}}", charLabel, StringComparison.OrdinalIgnoreCase)
                .Replace("{{user}}", userLabel, StringComparison.OrdinalIgnoreCase)
                .Trim();
        }

        var memoryBlockTokens = EstimateTokens(compiled);

        // 5. Оптимизация истории (уже без скрытых сцен ReMemory)
        var optimizedHistory = BuildOptimizedHistory(visibleHistory, settings, chatState, shortTermSummaries.Count > 0 || roadmapNodes.Count > 0);
        var optimizedHistoryTokens = optimizedHistory
            .Where(m => m.Role != MessageRole.System)
            .Sum(m => EstimateTokens(m.Content));

        return new MemoryContextResult
        {
            CompiledMemoryBlock = compiled,
            InjectionRole = settings.GetEffectiveInjectionRole(),
            InjectionPosition = Math.Clamp(settings.InjectionPosition, 0, 3),
            InjectionDepth = Math.Clamp(settings.InjectionDepth, 0, 24),
            SeparateDataBankBlock = separateDataBankBlock,
            DataBankInjectionRole = settings.GetEffectiveDataBankInjectionRole(),
            DataBankInjectionPosition = Math.Clamp(settings.DataBankInjectionPosition, 0, 3),
            DataBankInjectionDepth = Math.Clamp(settings.DataBankInjectionDepth, 0, 24),
            DataBankBlockTokens = separateDataBankTokens,
            OptimizedHistory = optimizedHistory,
            OriginalHistoryTokens = originalHistoryTokens,
            OptimizedHistoryTokens = optimizedHistoryTokens,
            MemoryBlockTokens = memoryBlockTokens,
            HiddenMessagesCount = hiddenCount,
            RecalledMemoryIds = recalledIds,
            PopupTriggeredMemoryIds = popupTriggeredIds,
            MultiQueriesUsed = usedMultiQueries,
            Traces = traces
        };
    }

    private ScoredMemory ScoreMemoryEntry(
        MemoryEntry entry,
        IReadOnlyList<QueryVectorSpec> queryVectors,
        IReadOnlyList<string> recentTexts,
        MemorySettings settings,
        int currentTurn,
        int latestSeq,
        int protectCutoffSeq,
        DateTime now)
    {
        var fallbackText = $"{entry.Title} {entry.Content}";
        var lexicalTarget = $"{entry.Title} {entry.Content} {entry.Location} {entry.Participants}";

        var bestVectorScore = 0.0;
        var bestLexicalScore = 0.0;
        var matchedQueryIndex = 0;

        for (var i = 0; i < queryVectors.Count; i++)
        {
            var qv = queryVectors[i];
            var vs = ComputeCompatibleVectorSimilarity(
                entry.EmbeddingBlob,
                entry.EmbeddingModel,
                fallbackText,
                qv.Vector,
                qv.ModelId,
                qv.LocalVector);
            var ls = MemoryEmbeddingService.ComputeLexicalOverlap(qv.QueryText, lexicalTarget);

            if (vs > bestVectorScore)
            {
                bestVectorScore = vs;
                matchedQueryIndex = i;
            }
            if (ls > bestLexicalScore)
                bestLexicalScore = ls;
        }

        var kw = KeywordRuleEngine.Evaluate(
            entry.Keywords,
            recentTexts,
            settings.KeywordScanDepth,
            currentTurn,
            entry.LastTriggeredTurn,
            entry.CooldownTurns,
            entry.StickyTurns);

        var salience = Math.Clamp(entry.Importance, 0.0, 1.0);
        var retention = ComputeRetentionFactor(entry, settings, currentTurn, latestSeq, salience, now);

        var keywordBonus = kw.Matched ? Math.Min(0.45, 0.25 * kw.Weight) : 0.0;
        var baseScore = (bestVectorScore * 0.42 + bestLexicalScore * 0.20 + salience * 0.14 + keywordBonus) * (0.65 + 0.35 * retention);
        var finalScore = Math.Clamp(baseScore, 0.0, 1.0);

        var isProtected = !entry.IsPinned
                          && entry.Tier != MemoryTier.Core
                          && entry.SourceEndSeq > 0
                          && entry.SourceEndSeq >= protectCutoffSeq;

        var reasons = new List<string>();
        if (entry.IsPinned) reasons.Add("Закреплено");
        if (entry.Tier == MemoryTier.Core) reasons.Add("Ядро");
        if (kw.Matched) reasons.Add(kw.IsSticky ? kw.MatchedClause : $"Ключ: {kw.MatchedClause}");
        if (bestVectorScore >= 0.18)
            reasons.Add(matchedQueryIndex > 0 ? $"Multi-RAG #{matchedQueryIndex} {Math.Round(bestVectorScore * 100):0}%" : $"RAG {Math.Round(bestVectorScore * 100):0}%");
        if (bestLexicalScore >= 0.20) reasons.Add($"Лексика {Math.Round(bestLexicalScore * 100):0}%");
        if (retention < 0.85) reasons.Add($"Свежесть {Math.Round(retention * 100):0}%");
        if (reasons.Count == 0) reasons.Add($"Важность {Math.Round(salience * 100):0}%");

        return new ScoredMemory(entry, finalScore, kw.Matched, string.Join(" · ", reasons), isProtected);
    }

    private static double ComputeRetentionFactor(
        MemoryEntry entry,
        MemorySettings settings,
        int currentTurn,
        int latestSeq,
        double salience,
        DateTime now)
    {
        if (entry.IsPinned || entry.Tier == MemoryTier.Core)
            return 1.0;

        // NemoLore Turn-Based Aging: старение по игровым ходам с льготным периодом и «полом»
        if (settings.UseTurnBasedAging)
        {
            var referenceTurn = Math.Max(entry.LastTriggeredTurn, entry.SourceEndSeq);
            var currentRef = Math.Max(currentTurn, latestSeq);
            var ageMessages = Math.Max(0, currentRef - referenceTurn);
            var grace = Math.Clamp(settings.AgingGraceMessages, 5, 1000);
            if (ageMessages <= grace)
                return 1.0;

            var rate = Math.Clamp(settings.AgingRatePerInterval, 0.01, 0.40);
            var floor = Math.Clamp(settings.AgingFloor, 0.10, 0.95);
            var intervals = (ageMessages - grace) / 25.0;
            // Высокая важность и частые срабатывания замедляют старение
            var resistance = 1.0 + salience * 0.8 + Math.Min(0.6, entry.AccessCount * 0.12);
            var decayed = 1.0 - (intervals * rate / resistance);
            return Math.Clamp(decayed, floor, 1.0);
        }

        // Классическая кривая забывания Эббингауза по календарным дням
        if (settings.EnableForgettingCurve)
        {
            var ageDays = Math.Max(0, (now - entry.LastAccessedAt).TotalDays);
            var effectiveHalfLife = Math.Max(1.0, settings.ForgettingHalfLifeDays) *
                                    (1.0 + salience * 2.5 + Math.Log(1.0 + Math.Max(0, entry.AccessCount)));
            return Math.Clamp(Math.Exp(-0.693 * ageDays / effectiveHalfLife) * Math.Clamp(entry.DecayStrength, 0.2, 1.0), 0.15, 1.0);
        }

        return 1.0;
    }

    private ScoredChunk ScoreDataBankChunk(
        DataBankDocument doc,
        DataBankChunk chunk,
        IReadOnlyList<QueryVectorSpec> queryVectors,
        IReadOnlyList<string> scanTexts,
        MemorySettings settings,
        int currentTurn)
    {
        var targetText = $"{doc.Title} {chunk.Content}";
        var bestVectorScore = 0.0;
        var bestLexicalScore = 0.0;
        var bestQueryIdx = 0;

        for (var i = 0; i < queryVectors.Count; i++)
        {
            var qv = queryVectors[i];
            var vs = ComputeCompatibleVectorSimilarity(
                chunk.EmbeddingBlob,
                chunk.EmbeddingModel,
                targetText,
                qv.Vector,
                qv.ModelId,
                qv.LocalVector);
            var ls = MemoryEmbeddingService.ComputeLexicalOverlap(qv.QueryText, targetText);
            if (vs > bestVectorScore)
            {
                bestVectorScore = vs;
                bestQueryIdx = i;
            }
            if (ls > bestLexicalScore)
                bestLexicalScore = ls;
        }

        var kw = KeywordRuleEngine.Evaluate(
            chunk.Keywords,
            scanTexts,
            settings.KeywordScanDepth,
            currentTurn);

        var keywordBonus = kw.Matched ? Math.Min(0.45, 0.28 * kw.Weight) : 0.0;
        var score = Math.Clamp(bestVectorScore * 0.50 + bestLexicalScore * 0.25 + keywordBonus, 0.0, 1.0);

        var reasons = new List<string>();
        if (kw.Matched) reasons.Add($"Ключ: {kw.MatchedClause}");
        if (bestVectorScore >= 0.18)
            reasons.Add(bestQueryIdx > 0 ? $"Multi-RAG #{bestQueryIdx} {Math.Round(bestVectorScore * 100):0}%" : $"RAG {Math.Round(bestVectorScore * 100):0}%");
        if (bestLexicalScore >= 0.20) reasons.Add($"Совп. {Math.Round(bestLexicalScore * 100):0}%");

        return new ScoredChunk(doc, chunk, score, kw.Matched, reasons.Count > 0 ? string.Join(" · ", reasons) : "Data-Bank");
    }

    private static double ComputeCompatibleVectorSimilarity(
        byte[]? storedBlob,
        string? storedModel,
        string fallbackText,
        float[] queryVector,
        string queryModelId,
        float[] localQueryVector)
    {
        var storedVec = MemoryEmbeddingService.DeserializeVector(storedBlob);
        if (storedVec is not null &&
            storedVec.Length == queryVector.Length &&
            string.Equals(storedModel, queryModelId, StringComparison.OrdinalIgnoreCase))
        {
            return Math.Max(0, MemoryEmbeddingService.CosineSimilarity(queryVector, storedVec));
        }

        var localTarget = MemoryEmbeddingService.ComputeLocalHybridVector(fallbackText);
        return Math.Max(0, MemoryEmbeddingService.CosineSimilarity(localQueryVector, localTarget));
    }

    private static string BuildSceneAndShortTermBlock(
        ChatMemoryState state,
        IReadOnlyList<MemoryEntry> shortTermSummaries,
        CompressionLevel compressionLevel,
        string sectionHeader)
    {
        var sb = new StringBuilder();
        var hasSceneFields = !string.IsNullOrWhiteSpace(state.CurrentLocation) ||
                             !string.IsNullOrWhiteSpace(state.PresentCharacters) ||
                             !string.IsNullOrWhiteSpace(state.ActiveMood) ||
                             !string.IsNullOrWhiteSpace(state.OpenThreads) ||
                             !string.IsNullOrWhiteSpace(state.ActiveSceneSummary);

        if (!hasSceneFields && shortTermSummaries.Count == 0)
            return string.Empty;

        sb.AppendLine(sectionHeader);
        if (!string.IsNullOrWhiteSpace(state.CurrentLocation))
            sb.AppendLine($"Текущая локация: {state.CurrentLocation}");
        if (!string.IsNullOrWhiteSpace(state.PresentCharacters))
            sb.AppendLine($"Присутствуют: {state.PresentCharacters}");
        if (!string.IsNullOrWhiteSpace(state.ActiveMood))
            sb.AppendLine($"Атмосфера: {state.ActiveMood}");
        if (!string.IsNullOrWhiteSpace(state.OpenThreads))
            sb.AppendLine($"Открытые цели/обещания: {state.OpenThreads}");
        if (!string.IsNullOrWhiteSpace(state.ActiveSceneSummary))
            sb.AppendLine($"Актуальная сводка: {state.ActiveSceneSummary}");

        foreach (var st in shortTermSummaries)
        {
            var text = compressionLevel == CompressionLevel.Aggressive && !string.IsNullOrWhiteSpace(st.CompressedContent)
                ? st.CompressedContent
                : st.Content;
            sb.AppendLine($"• {text}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string BuildRoadmapBlock(
        IReadOnlyList<PlotRoadmapNode> nodes,
        int maxNodes,
        string currentLocation,
        string sectionHeader,
        int latestSeq)
    {
        var limit = Math.Clamp(maxNodes, 3, 40);
        var milestones = nodes.Where(n => n.IsKeyMilestone).ToList();
        var recent = nodes.TakeLast(limit).ToList();

        var combined = milestones
            .Concat(recent)
            .DistinctBy(n => n.Id)
            .OrderBy(n => n.OrderIndex)
            .ThenBy(n => n.Id)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine(sectionHeader);
        if (!string.IsNullOrWhiteSpace(currentLocation))
            sb.AppendLine($"Текущая точка маршрута: {currentLocation}");

        foreach (var node in combined)
        {
            var prefix = node.IsKeyMilestone ? $"★ #{node.OrderIndex}" : $"#{node.OrderIndex}";
            var relativeHint = BuildRelativeAnchor(node, latestSeq);
            var timePart = node.HasInWorldTime
                ? $" ({node.InWorldTime}{(string.IsNullOrEmpty(relativeHint) ? "" : $" · {relativeHint}")})"
                : string.IsNullOrEmpty(relativeHint) ? string.Empty : $" ({relativeHint})";
            var movePart = node.HasMovement ? $" [Маршрут: {node.MovementLabel}]" : string.Empty;
            var consPart = node.HasConsequences ? $" → Итог: {node.Consequences}" : string.Empty;
            sb.AppendLine($"{prefix}{timePart} [{node.EventTypeLabel}] {node.Title}{movePart}: {node.Summary}{consPart}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string BuildRelativeAnchor(PlotRoadmapNode node, int latestSeq)
    {
        if (latestSeq <= 0 || node.SourceEndSeq <= 0)
            return string.Empty;
        var diff = latestSeq - node.SourceEndSeq;
        if (diff <= 4) return "только что";
        if (diff <= 14) return "недавно";
        return $"~{diff} репл. назад";
    }

    private static List<Message> BuildOptimizedHistory(
        IReadOnlyList<Message> visibleHistory,
        MemorySettings settings,
        ChatMemoryState chatState,
        bool hasMemoryCoverage)
    {
        if (!settings.EnableHistoryWindowCompression)
            return visibleHistory.ToList();

        var systemMsgs = visibleHistory.Where(m => m.Role == MessageRole.System).ToList();
        var dialogMsgs = visibleHistory.Where(m => m.Role != MessageRole.System && !string.IsNullOrWhiteSpace(m.Content)).ToList();

        var workingCount = Math.Clamp(settings.WorkingMemoryMessages, 4, 120);
        if (dialogMsgs.Count <= workingCount)
            return visibleHistory.ToList();

        var splitIndex = dialogMsgs.Count - workingCount;
        var older = dialogMsgs.Take(splitIndex).ToList();
        var recentWorking = dialogMsgs.Skip(splitIndex).ToList();

        var result = new List<Message>(systemMsgs);

        var unsummarizedOlder = hasMemoryCoverage
            ? older.Where(m => m.SequenceNumber > chatState.LastSummarizedSeq || m.IsPinned).ToList()
            : older.TakeLast(Math.Min(12, older.Count)).ToList();

        foreach (var oldMsg in unsummarizedOlder)
        {
            var content = !string.IsNullOrWhiteSpace(oldMsg.MicroSummary)
                ? oldMsg.MicroSummary
                : settings.CompressionLevel == CompressionLevel.Off
                    ? oldMsg.Content
                    : ProgrammaticTextCompressor.Compress(oldMsg.Content, settings.CompressionLevel);

            result.Add(new Message
            {
                Id = oldMsg.Id,
                ChatId = oldMsg.ChatId,
                Role = oldMsg.Role,
                Content = content,
                SequenceNumber = oldMsg.SequenceNumber,
                CreatedAt = oldMsg.CreatedAt,
                IsPinned = oldMsg.IsPinned
            });
        }

        result.AddRange(recentWorking);
        return result;
    }

    private static int EstimateTokens(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : (int)Math.Ceiling(text.Length / 3.5);

    private static string Truncate(string text, int maxLen) =>
        text.Length <= maxLen ? text : text[..maxLen].TrimEnd() + "…";

    private sealed record QueryVectorSpec(string QueryText, float[] Vector, string ModelId, float[] LocalVector);
    private sealed record ScoredMemory(MemoryEntry Entry, double Score, bool KeywordMatched, string Reason, bool IsInsideProtectWindow = false, bool IsPopupMemory = false);
    private sealed record ScoredChunk(DataBankDocument Document, DataBankChunk Chunk, double Score, bool KeywordMatched, string Reason);
}
