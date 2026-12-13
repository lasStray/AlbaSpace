using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using AlbaSpace.Models;
using AlbaSpace.Services;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

/// <summary>Снимок актуального состояния генерации и промптов для точного расчёта в Инспекторе промпта.</summary>
public sealed record PromptInspectorInputSnapshot(
    Chat? ActiveChat,
    ConnectionProfile ActiveProfile,
    IReadOnlyList<ConnectionProfile> AllProfiles,
    GenerationSettings GenerationSettings,
    List<Message> History,
    string BaseSystemPromptRaw,
    string CharacterPromptText,
    string HtmlInstructionText,
    bool IsHtmlEnabled,
    string HtmlMode,
    string PostHistoryInstructionRaw,
    string PostHistoryRole,
    int PostHistoryDepth,
    int ActivePromptModulesCount,
    int TotalPromptModulesCount,
    string ActivePersonaName);

/// <summary>VM-обёртка сообщения из реального массива messages[] API с кистью роли для Avalonia compiled bindings.</summary>
public sealed class PromptInspectorMessageItem
{
    public int OrderNumber { get; init; }
    public string Role { get; init; } = "system";
    public string RoleUpper { get; init; } = "SYSTEM";
    public string SourceLabel { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
    public int TokenCount { get; init; }
    public int CharCount { get; init; }
    public string MetaLine { get; init; } = string.Empty;
    public IBrush RoleBadgeBrush { get; init; } = new SolidColorBrush(Color.Parse("#7C5CFF"));

    public static PromptInspectorMessageItem FromModel(InspectedApiMessage model)
    {
        var color = Color.TryParse(model.RoleAccentHex, out var parsed)
            ? parsed
            : Color.Parse("#6E7B8B");

        return new PromptInspectorMessageItem
        {
            OrderNumber = model.OrderNumber,
            Role = model.Role,
            RoleUpper = model.RoleUpper,
            SourceLabel = model.SourceLabel,
            Content = model.Content,
            TokenCount = model.TokenCount,
            CharCount = model.CharCount,
            MetaLine = model.MetaLine,
            RoleBadgeBrush = new SolidColorBrush(color)
        };
    }
}

/// <summary>
/// Инспектор всего промпта: собирает точный HTTP-запрос через LlmClientService.BuildChatRequestPreview
/// и промпт автосаммаризации через HumanMemoryEngine.BuildSummarizerPreviewAsync без отправки в сеть.
/// </summary>
public partial class PromptInspectorViewModel : ViewModelBase
{
    private readonly DatabaseService _db;
    private readonly LlmClientService _llm;
    private readonly HumanMemoryEngine _memoryEngine;
    private readonly SceneStateEngine _sceneEngine;
    private readonly Func<PromptInspectorInputSnapshot> _snapshotProvider;
    private readonly Action<string> _notify;
    private readonly Action _openGenerationPromptsAction;
    private readonly Action _openMemoryPromptsAction;
    private readonly Action? _openSceneAction;

    private readonly List<PromptInspectorMessageItem> _allApiMessages = new();

    public ObservableCollection<PromptInspectorMessageItem> FilteredApiMessages { get; } = new();
    public ObservableCollection<PromptLayerBreakdownItem> LayerBreakdowns { get; } = new();
    public ObservableCollection<MemoryRecallTraceItem> MemoryTraces { get; } = new();

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _simulatedUserInput = string.Empty;
    [ObservableProperty] private string _roleFilter = "all";
    [ObservableProperty] private string _searchQuery = string.Empty;

    [ObservableProperty] private string _chatContextTitle = "Нет активного чата";
    [ObservableProperty] private string _endpointUrl = string.Empty;
    [ObservableProperty] private string _modelName = "—";
    [ObservableProperty] private string _parametersSummary = string.Empty;
    [ObservableProperty] private string _tokenSummaryLabel = "0 / 0 ток.";
    [ObservableProperty] private double _contextUsagePercent;
    [ObservableProperty] private string _historySummaryLabel = string.Empty;
    [ObservableProperty] private string _memorySavingsSummary = string.Empty;
    [ObservableProperty] private string _warningMessage = string.Empty;
    [ObservableProperty] private string _rawJson = string.Empty;
    [ObservableProperty] private string _plainTextTranscript = string.Empty;
    [ObservableProperty] private string _lastUpdatedLabel = string.Empty;

    // Вкладка 3: точный промпт автосаммаризатора памяти
    [ObservableProperty] private string _summarizerModeLabel = "—";
    [ObservableProperty] private string _summarizerProfileLabel = "—";
    [ObservableProperty] private string _summarizerModelName = "—";
    [ObservableProperty] private string _summarizerParamsLabel = string.Empty;
    [ObservableProperty] private string _summarizerSystemPrompt = string.Empty;
    [ObservableProperty] private string _summarizerUserPrompt = string.Empty;
    [ObservableProperty] private string _summarizerNotice = string.Empty;

    public bool IsTabMessages => SelectedTab == 0;
    public bool IsTabLayers => SelectedTab == 1;
    public bool IsTabRawJson => SelectedTab == 2;
    public bool IsTabSummarizer => SelectedTab == 3;

    public bool IsRoleFilterAll => RoleFilter == "all";
    public bool IsRoleFilterSystem => RoleFilter == "system";
    public bool IsRoleFilterUser => RoleFilter == "user";
    public bool IsRoleFilterAssistant => RoleFilter == "assistant";

    public bool HasWarning => !string.IsNullOrWhiteSpace(WarningMessage);
    public bool HasMemorySavings => !string.IsNullOrWhiteSpace(MemorySavingsSummary);
    public bool HasMemoryTraces => MemoryTraces.Count > 0;
    public bool HasFilteredMessages => FilteredApiMessages.Count > 0;
    public bool HasSimulatedInput => !string.IsNullOrWhiteSpace(SimulatedUserInput);
    public bool HasSummarizerNotice => !string.IsNullOrWhiteSpace(SummarizerNotice);

    public string MessagesTabLabel => $"Лента API ({_allApiMessages.Count})";
    public string LayersTabLabel => $"Слои и бюджет ({LayerBreakdowns.Count})";

    public PromptInspectorViewModel(
        DatabaseService db,
        LlmClientService llm,
        HumanMemoryEngine memoryEngine,
        SceneStateEngine sceneEngine,
        Func<PromptInspectorInputSnapshot> snapshotProvider,
        Action<string> notify,
        Action openGenerationPromptsAction,
        Action openMemoryPromptsAction,
        Action? openSceneAction = null)
    {
        _db = db;
        _llm = llm;
        _memoryEngine = memoryEngine;
        _sceneEngine = sceneEngine;
        _snapshotProvider = snapshotProvider;
        _notify = notify;
        _openGenerationPromptsAction = openGenerationPromptsAction;
        _openMemoryPromptsAction = openMemoryPromptsAction;
        _openSceneAction = openSceneAction;
    }

    partial void OnSelectedTabChanged(int value)
    {
        OnPropertyChanged(nameof(IsTabMessages));
        OnPropertyChanged(nameof(IsTabLayers));
        OnPropertyChanged(nameof(IsTabRawJson));
        OnPropertyChanged(nameof(IsTabSummarizer));
    }

    partial void OnRoleFilterChanged(string value)
    {
        OnPropertyChanged(nameof(IsRoleFilterAll));
        OnPropertyChanged(nameof(IsRoleFilterSystem));
        OnPropertyChanged(nameof(IsRoleFilterUser));
        OnPropertyChanged(nameof(IsRoleFilterAssistant));
        ApplyMessageFilter();
    }

    partial void OnSearchQueryChanged(string value) => ApplyMessageFilter();
    partial void OnWarningMessageChanged(string value) => OnPropertyChanged(nameof(HasWarning));
    partial void OnMemorySavingsSummaryChanged(string value) => OnPropertyChanged(nameof(HasMemorySavings));
    partial void OnSimulatedUserInputChanged(string value) => OnPropertyChanged(nameof(HasSimulatedInput));
    partial void OnSummarizerNoticeChanged(string value) => OnPropertyChanged(nameof(HasSummarizerNotice));

    public async Task OpenAndRefreshAsync(int? initialTab = null)
    {
        if (initialTab.HasValue)
            SelectedTab = Math.Clamp(initialTab.Value, 0, 3);
        IsOpen = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void SelectTab(string? tabIndex)
    {
        if (int.TryParse(tabIndex, out var idx))
            SelectedTab = Math.Clamp(idx, 0, 3);
    }

    [RelayCommand]
    private void SetRoleFilter(string? role)
    {
        RoleFilter = string.IsNullOrWhiteSpace(role) ? "all" : role.Trim().ToLowerInvariant();
    }

    [RelayCommand]
    private async Task ClearSimulatedInputAsync()
    {
        SimulatedUserInput = string.Empty;
        await RefreshAsync();
    }

    [RelayCommand]
    private void OpenGenerationPrompts()
    {
        IsOpen = false;
        _openGenerationPromptsAction();
    }

    [RelayCommand]
    private void OpenMemoryPrompts()
    {
        IsOpen = false;
        _openMemoryPromptsAction();
    }

    [RelayCommand]
    private void OpenSceneSummary()
    {
        IsOpen = false;
        _openSceneAction?.Invoke();
    }

    public void NotifyCopied(string what) => _notify($"Скопировано в буфер: {what}");

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsLoading)
            return;

        IsLoading = true;
        try
        {
            var snap = _snapshotProvider();
            var chat = snap.ActiveChat;
            var gen = snap.GenerationSettings;

            ChatContextTitle = chat is null
                ? "Нет активного чата (предпросмотр глобальных промптов)"
                : $"{chat.CharacterName} · {chat.Title}";

            var workingHistory = snap.History
                .Select(m => new Message
                {
                    Id = m.Id,
                    ChatId = m.ChatId,
                    Role = m.Role,
                    Content = m.Content,
                    SequenceNumber = m.SequenceNumber,
                    CreatedAt = m.CreatedAt,
                    IsPinned = m.IsPinned,
                    MicroSummary = m.MicroSummary,
                    IsMemoryPinned = m.IsMemoryPinned,
                    IsExcludedFromMemory = m.IsExcludedFromMemory,
                    IsHiddenFromContext = m.IsHiddenFromContext
                })
                .ToList();

            var simText = SimulatedUserInput.Trim();
            if (!string.IsNullOrEmpty(simText))
            {
                var nextSeq = (workingHistory.LastOrDefault()?.SequenceNumber ?? 0) + 1;
                workingHistory.Add(new Message
                {
                    ChatId = chat?.Id ?? 0,
                    Role = MessageRole.User,
                    Content = simText,
                    SequenceNumber = nextSeq,
                    CreatedAt = DateTime.UtcNow
                });
            }

            MemoryContextResult? memResult = null;
            SceneContextBuildResult? sceneResult = null;
            var preparedHistory = workingHistory;

            if (chat is not null)
            {
                memResult = await _memoryEngine.PrepareContextAsync(
                    chat,
                    workingHistory,
                    snap.AllProfiles,
                    snap.ActiveProfile,
                    recordUsage: false,
                    userName: snap.ActivePersonaName);

                if (!string.IsNullOrWhiteSpace(memResult.CompiledMemoryBlock))
                {
                    if (memResult.InjectionPosition == 0 &&
                        string.Equals(memResult.InjectionRole, "system", StringComparison.OrdinalIgnoreCase))
                    {
                        gen.SystemPrompt = string.IsNullOrWhiteSpace(gen.SystemPrompt)
                            ? memResult.CompiledMemoryBlock
                            : $"{gen.SystemPrompt}{Environment.NewLine}{Environment.NewLine}{memResult.CompiledMemoryBlock}";
                    }
                    else
                    {
                        var pos = memResult.InjectionPosition == 0 ? 2 : memResult.InjectionPosition;
                        gen.Injections.Add(new PromptInjection(
                            Role: memResult.InjectionRole,
                            Content: memResult.CompiledMemoryBlock,
                            Position: pos,
                            Depth: memResult.InjectionDepth,
                            Source: "Блок Памяти"));
                    }
                }

                if (memResult.HasSeparateDataBank)
                {
                    if (memResult.DataBankInjectionPosition == 0 &&
                        string.Equals(memResult.DataBankInjectionRole, "system", StringComparison.OrdinalIgnoreCase))
                    {
                        gen.SystemPrompt = string.IsNullOrWhiteSpace(gen.SystemPrompt)
                            ? memResult.SeparateDataBankBlock
                            : $"{gen.SystemPrompt}{Environment.NewLine}{Environment.NewLine}{memResult.SeparateDataBankBlock}";
                    }
                    else
                    {
                        var pos = memResult.DataBankInjectionPosition == 0 ? 2 : memResult.DataBankInjectionPosition;
                        gen.Injections.Add(new PromptInjection(
                            Role: memResult.DataBankInjectionRole,
                            Content: memResult.SeparateDataBankBlock,
                            Position: pos,
                            Depth: memResult.DataBankInjectionDepth,
                            Source: "Data-Bank (отдельно)"));
                    }
                }

                var sceneState = await _db.GetChatSceneStateAsync(chat.Id);
                var memState = await _db.GetChatMemoryStateAsync(chat.Id);
                var memSettings = await _db.GetMemorySettingsAsync();
                sceneResult = _sceneEngine.BuildSceneContext(chat, sceneState, memState, memSettings.EnableContinuityGuard, snap.ActivePersonaName);
                if (sceneResult.HasContent)
                {
                    if (sceneResult.InjectionPosition == 0 &&
                        string.Equals(sceneResult.InjectionRole, "system", StringComparison.OrdinalIgnoreCase))
                    {
                        gen.SystemPrompt = string.IsNullOrWhiteSpace(gen.SystemPrompt)
                            ? sceneResult.CompiledSceneBlock
                            : $"{gen.SystemPrompt}{Environment.NewLine}{Environment.NewLine}{sceneResult.CompiledSceneBlock}";
                    }
                    else
                    {
                        var pos = sceneResult.InjectionPosition == 0 ? 2 : sceneResult.InjectionPosition;
                        gen.Injections.Add(new PromptInjection(
                            Role: sceneResult.InjectionRole,
                            Content: sceneResult.CompiledSceneBlock,
                            Position: pos,
                            Depth: sceneResult.InjectionDepth,
                            Source: "Сводка сцены и RPG"));
                    }
                }

                preparedHistory = memResult.OptimizedHistory;
            }

            var preview = _llm.BuildChatRequestPreview(
                snap.ActiveProfile,
                gen,
                preparedHistory,
                snap.CharacterPromptText);

            EndpointUrl = preview.EndpointUrl;
            ModelName = string.IsNullOrWhiteSpace(preview.Model) ? "(модель не выбрана)" : preview.Model;

            var paramParts = new List<string>
            {
                $"Temp {preview.Temperature:0.00}",
                preview.MaxResponseTokens is > 0 ? $"Max {preview.MaxResponseTokens:N0}" : "Max авто"
            };
            if (preview.TopP.HasValue) paramParts.Add($"Top-P {preview.TopP.Value:0.00}");
            if (preview.FrequencyPenalty.HasValue) paramParts.Add($"Freq {preview.FrequencyPenalty.Value:0.00}");
            if (preview.PresencePenalty.HasValue) paramParts.Add($"Pres {preview.PresencePenalty.Value:0.00}");
            if (preview.Seed.HasValue) paramParts.Add($"Seed {preview.Seed.Value}");
            if (preview.VariantsCount > 1) paramParts.Add($"N={preview.VariantsCount}");
            if (gen.RequestReasoning) paramParts.Add($"Thinking ({gen.ReasoningEffort})");
            if (!string.IsNullOrWhiteSpace(gen.LogitBiasData) && gen.LogitBiasData.Trim() != "[]" && gen.LogitBiasData.Trim() != "{}")
                paramParts.Add($"LogitBias ({gen.LogitBiasPreset})");
            ParametersSummary = string.Join(" · ", paramParts);

            var limitLabel = preview.MaxContextTokens > 0 ? $"{preview.MaxContextTokens:N0}" : "без лимита";
            ContextUsagePercent = preview.MaxContextTokens > 0
                ? Math.Clamp(preview.TotalInputTokens * 100.0 / preview.MaxContextTokens, 0, 100)
                : 0;
            TokenSummaryLabel = preview.MaxContextTokens > 0
                ? $"~{preview.TotalInputTokens:N0} / {limitLabel} ток. ({ContextUsagePercent:0.0}%) · {preview.TotalInputChars:N0} симв."
                : $"~{preview.TotalInputTokens:N0} ток. ({limitLabel}) · {preview.TotalInputChars:N0} симв.";

            var hiddenNote = memResult is { HiddenMessagesCount: > 0 }
                ? $" · скрыто завершёнными сценами: {memResult.HiddenMessagesCount}"
                : string.Empty;
            HistorySummaryLabel = preview.DroppedHistoryCount > 0
                ? $"В запрос попало {preview.IncludedHistoryCount} из {preview.TotalHistoryCount} реплик (отсечено лимитом контекста: {preview.DroppedHistoryCount}{hiddenNote})"
                : $"В запрос попало {preview.IncludedHistoryCount} реплик диалога" + (HasSimulatedInput ? " (включая симулируемую)" : "") + hiddenNote;

            var savingsParts = new List<string>();
            if (memResult is not null && memResult.WasApplied)
            {
                savingsParts.Add(memResult.EstimatedTokensSaved > 0
                    ? $"Память: ~{memResult.MemoryBlockTokens:N0} ток. (экономия ~{memResult.EstimatedTokensSaved:N0} ток.)"
                    : $"Память: ~{memResult.MemoryBlockTokens:N0} ток. ({memResult.Traces.Count} совп.)");
            }
            if (memResult is { HasSeparateDataBank: true })
                savingsParts.Add($"Data-Bank: ~{memResult.DataBankBlockTokens:N0} ток.");
            if (sceneResult is { HasContent: true })
                savingsParts.Add($"Сцена/RPG: ~{sceneResult.EstimatedTokens:N0} ток. ({sceneResult.ActiveModuleNames.Count} мод.)");
            MemorySavingsSummary = string.Join(" · ", savingsParts);

            var warningParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(preview.Warning))
                warningParts.Add(preview.Warning);
            if (sceneResult is { ContinuityWarnings.Count: > 0 })
                warningParts.Add("Continuity Guard: " + string.Join(" | ", sceneResult.ContinuityWarnings));
            WarningMessage = string.Join(" · ", warningParts);

            RawJson = preview.RawJson;
            PlainTextTranscript = preview.PlainTextTranscript;
            LastUpdatedLabel = $"Обновлено {DateTime.Now:HH:mm:ss}";

            _allApiMessages.Clear();
            foreach (var msg in preview.Messages)
                _allApiMessages.Add(PromptInspectorMessageItem.FromModel(msg));
            ApplyMessageFilter();

            MemoryTraces.Clear();
            if (memResult is not null)
            {
                foreach (var trace in memResult.Traces)
                    MemoryTraces.Add(trace);
            }
            OnPropertyChanged(nameof(HasMemoryTraces));

            RebuildLayerBreakdowns(snap, preview, memResult, sceneResult);

            // Вкладка 3: предпросмотр промпта автосаммаризатора памяти
            if (chat is not null)
            {
                var sumPreview = await _memoryEngine.BuildSummarizerPreviewAsync(
                    chat,
                    workingHistory,
                    snap.AllProfiles,
                    snap.ActiveProfile,
                    snap.ActivePersonaName);

                SummarizerModeLabel = sumPreview.ModeLabel;
                SummarizerProfileLabel = sumPreview.ProfileLabel;
                SummarizerModelName = sumPreview.ModelName;
                SummarizerParamsLabel = sumPreview.IsProgrammaticOnly
                    ? $"Локальный алгоритм · реплик в пакете: {sumPreview.BatchMessageCount}"
                    : $"Temp {sumPreview.Temperature:0.00} · Max {sumPreview.MaxTokens:N0} ток. · реплик в пакете: {sumPreview.BatchMessageCount} · ~{sumPreview.EstimatedTokens:N0} вход. ток.";
                SummarizerSystemPrompt = sumPreview.SystemPrompt;
                SummarizerUserPrompt = sumPreview.UserPrompt;
                SummarizerNotice = sumPreview.IsProgrammaticOnly
                    ? "В Блоке Памяти сейчас выбран режим «Только программное сжатие» — LLM-саммаризатор не вызывается, но ниже показан шаблон на случай переключения в Гибридный или LLM-режим."
                    : string.Empty;
            }
            else
            {
                SummarizerModeLabel = "Нет активного чата";
                SummarizerProfileLabel = "—";
                SummarizerModelName = "—";
                SummarizerParamsLabel = string.Empty;
                SummarizerSystemPrompt = string.Empty;
                SummarizerUserPrompt = string.Empty;
                SummarizerNotice = "Откройте любой чат, чтобы увидеть точный промпт автосаммаризатора для текущей сцены.";
            }

            OnPropertyChanged(nameof(MessagesTabLabel));
            OnPropertyChanged(nameof(LayersTabLabel));
        }
        catch (Exception ex)
        {
            WarningMessage = $"Ошибка сборки предпросмотра промпта: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void RebuildLayerBreakdowns(
        PromptInspectorInputSnapshot snap,
        PreparedLlmRequestPreview preview,
        MemoryContextResult? memResult,
        SceneContextBuildResult? sceneResult)
    {
        LayerBreakdowns.Clear();
        var total = Math.Max(1, preview.TotalInputTokens);

        void AddLayer(string category, string title, bool isIncluded, string status, string detail, string content, int? explicitTokens = null)
        {
            var tokens = explicitTokens ?? EstimateTokens(content);
            var share = isIncluded && tokens > 0 ? Math.Min(100.0, tokens * 100.0 / total) : 0;
            LayerBreakdowns.Add(new PromptLayerBreakdownItem
            {
                Category = category,
                Title = title,
                IsIncluded = isIncluded,
                StatusLabel = status,
                Detail = detail,
                TokenCount = tokens,
                SharePercent = share,
                PreviewText = TrimPreview(content)
            });
        }

        // 1. Базовый системный промпт
        var baseSys = snap.BaseSystemPromptRaw.Trim();
        AddLayer(
            "Система",
            "Базовый системный промпт",
            !string.IsNullOrWhiteSpace(baseSys),
            string.IsNullOrWhiteSpace(baseSys) ? "Пусто" : "В system",
            "Настройки генерации → Промпты → Базовый системный промпт",
            baseSys);

        // 2. Архив промптов (модули)
        var nonMemoryInjections = snap.GenerationSettings.Injections
            .Where(i => i.Source.StartsWith("Архив:", StringComparison.Ordinal))
            .ToList();
        var archiveTokens = nonMemoryInjections.Sum(i => EstimateTokens(i.Content));
        var sysMsgTokens = preview.Messages
            .Where(m => m.Role == "system" && m.SourceLabel.Contains("Системный промпт", StringComparison.Ordinal))
            .Sum(m => m.TokenCount);
        var estimatedSystemArchiveTokens = Math.Max(0, sysMsgTokens
            - EstimateTokens(baseSys)
            - EstimateTokens(snap.CharacterPromptText)
            - EstimateTokens(snap.HtmlInstructionText)
            - (memResult is not null && memResult.InjectionPosition == 0 && memResult.InjectionRole == "system"
                ? memResult.MemoryBlockTokens
                : 0)
            - (memResult is { HasSeparateDataBank: true, DataBankInjectionPosition: 0 } && memResult.DataBankInjectionRole == "system"
                ? memResult.DataBankBlockTokens
                : 0)
            - (sceneResult is { HasContent: true, InjectionPosition: 0 } && sceneResult.InjectionRole == "system"
                ? sceneResult.EstimatedTokens
                : 0));
        var totalArchiveTokens = estimatedSystemArchiveTokens + archiveTokens;

        AddLayer(
            "Архив промптов",
            $"Модули Архива ({snap.ActivePromptModulesCount} активных из {snap.TotalPromptModulesCount})",
            snap.ActivePromptModulesCount > 0,
            snap.ActivePromptModulesCount > 0 ? "Активно" : "Выкл / пусто",
            nonMemoryInjections.Count > 0
                ? $"Системные модули + отдельные инъекции по глубине: {nonMemoryInjections.Count}"
                : "Компилируются в системный промпт по порядку дерева",
            nonMemoryInjections.Count > 0
                ? string.Join("\n---\n", nonMemoryInjections.Select(i => $"[{i.Source} · {i.Role} · pos={i.Position} depth={i.Depth}]\n{i.Content}"))
                : string.Empty,
            explicitTokens: totalArchiveTokens);

        // 3. Карточка персонажа
        AddLayer(
            "Персонаж",
            $"Карточка персонажа ({snap.ActiveChat?.CharacterName ?? "—"})",
            !string.IsNullOrWhiteSpace(snap.CharacterPromptText),
            string.IsNullOrWhiteSpace(snap.CharacterPromptText) ? "Пусто" : "В system",
            "Собирается по редактируемому шаблону карточки ({{char}}, {{bio}}, {{description}}, {{personality}}, {{scenario}}, {{tags}})",
            snap.CharacterPromptText);

        // Lorebook-инъекции добавляются отдельно от системного промпта и должны быть видны в точном предпросмотре.
        var lorebookInjections = snap.GenerationSettings.Injections
            .Where(injection => injection.Source.StartsWith("Лорбук:", StringComparison.Ordinal))
            .ToList();
        var firedLorebooks = lorebookInjections.Select(injection => injection.Source)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        AddLayer(
            "Лорбуки",
            $"Срабатывания лорбуков ({firedLorebooks.Count})",
            lorebookInjections.Count > 0,
            lorebookInjections.Count > 0 ? $"Добавлено блоков: {lorebookInjections.Count}" : "Нет сработавших записей",
            lorebookInjections.Count > 0
                ? string.Join(" · ", firedLorebooks.Select(source => source["Лорбук:".Length..].Trim()))
                : "Проверьте, что книга включена, соответствует выбранному персонажу и ключи есть в последних сообщениях",
            string.Join("\n---\n", lorebookInjections.Select(injection => $"[{injection.Source} · {injection.Role} · pos={injection.Position} depth={injection.Depth}]\n{injection.Content}")));

        // 4. Инструкция HTML-генерации
        AddLayer(
            "HTML-разметка",
            $"Генерация HTML ({snap.HtmlMode})",
            snap.IsHtmlEnabled && !string.IsNullOrWhiteSpace(snap.HtmlInstructionText),
            snap.IsHtmlEnabled ? $"Вкл ({snap.HtmlMode})" : "Выключено",
            "Настройки генерации → Модель → Генерировать HTML",
            snap.HtmlInstructionText);

        // 5. Заметка автора / Пост-инструкция
        var postRaw = snap.PostHistoryInstructionRaw.Trim();
        AddLayer(
            "Пост-инструкция",
            "Заметка автора / Author's Note",
            !string.IsNullOrWhiteSpace(postRaw),
            string.IsNullOrWhiteSpace(postRaw) ? "Пусто" : $"Глубина {snap.PostHistoryDepth} ({snap.PostHistoryRole})",
            "Встраивается ближе к концу диалога для удержания стиля и правил сцены",
            postRaw);

        // 6. Блок Памяти (STM + Roadmap + LTM + Data-Bank)
        var memText = memResult?.CompiledMemoryBlock ?? string.Empty;
        var memPosLabel = memResult is null
            ? "Нет активного чата"
            : memResult.InjectionPosition switch
            {
                0 => $"В начало system ({memResult.InjectionRole})",
                2 => $"Перед историей ({memResult.InjectionRole})",
                3 => $"В конец диалога ({memResult.InjectionRole})",
                _ => $"По глубине {memResult.InjectionDepth} от конца ({memResult.InjectionRole})"
            };
        var multiQueryInfo = memResult is { MultiQueriesUsed.Count: > 0 }
            ? $" · Multi-Query: {string.Join(" / ", memResult.MultiQueriesUsed.Take(4))}"
            : string.Empty;
        AddLayer(
            "Блок Памяти",
            "Когнитивная память (STM · Карта · LTM · RAG)",
            !string.IsNullOrWhiteSpace(memText),
            !string.IsNullOrWhiteSpace(memText) ? "Активна" : "Не добавлена",
            memResult is null
                ? "Откройте чат для расчёта памяти"
                : $"{memPosLabel} · сработало RAG/кейворд: {memResult.Traces.Count} · сжатием сэкономлено ~{memResult.EstimatedTokensSaved:N0} ток.{multiQueryInfo}",
            memText,
            explicitTokens: memResult?.MemoryBlockTokens ?? 0);

        // 6б. Отдельная инъекция Data-Bank (VectorStorage style)
        if (memResult is { HasSeparateDataBank: true })
        {
            var dbPosLabel = memResult.DataBankInjectionPosition switch
            {
                0 => $"В system ({memResult.DataBankInjectionRole})",
                2 => $"Перед историей ({memResult.DataBankInjectionRole})",
                3 => $"В конец диалога ({memResult.DataBankInjectionRole})",
                _ => $"По глубине {memResult.DataBankInjectionDepth} ({memResult.DataBankInjectionRole})"
            };
            AddLayer(
                "Data-Bank",
                "Отдельная инъекция Data-Bank (RAG-файлы)",
                true,
                dbPosLabel,
                "Передаётся независимо от основного блока памяти по собственному шаблону",
                memResult.SeparateDataBankBlock,
                explicitTokens: memResult.DataBankBlockTokens);
        }

        // 6в. Сводка текущей сцены и RPG (модульный Horae-леджер; 0 токенов если выключено)
        var sceneText = sceneResult?.CompiledSceneBlock ?? string.Empty;
        var scenePosLabel = sceneResult is null || !sceneResult.HasContent
            ? "0 токенов (выкл / пусто)"
            : sceneResult.InjectionPosition switch
            {
                0 => $"В system ({sceneResult.InjectionRole})",
                2 => $"Перед историей ({sceneResult.InjectionRole})",
                3 => $"В конец диалога ({sceneResult.InjectionRole})",
                _ => $"По глубине {sceneResult.InjectionDepth} ({sceneResult.InjectionRole})"
            };
        AddLayer(
            "Сцена и RPG",
            sceneResult is { ActiveModuleNames.Count: > 0 }
                ? $"Сводка текущей сцены ({sceneResult.ActiveModuleNames.Count} актив. мод.)"
                : "Сводка текущей сцены и RPG",
            sceneResult?.HasContent ?? false,
            scenePosLabel,
            sceneResult is { ActiveModuleNames.Count: > 0 }
                ? $"Активные модули: {string.Join(", ", sceneResult.ActiveModuleNames)} (выключенные = 0 токенов)"
                : "Выключенные или пустые модули не отправляются модели и тратят 0 токенов",
            sceneText,
            explicitTokens: sceneResult?.EstimatedTokens ?? 0);

        // 7. История диалога
        var historyMessages = preview.Messages
            .Where(m => m.SourceLabel.StartsWith("История", StringComparison.Ordinal))
            .ToList();
        var historyTokens = historyMessages.Sum(m => m.TokenCount);
        AddLayer(
            "История чата",
            $"Рабочая история диалога ({preview.IncludedHistoryCount} из {preview.TotalHistoryCount} реплик)",
            historyMessages.Count > 0,
            preview.DroppedHistoryCount > 0 ? $"Срезано {preview.DroppedHistoryCount}" : "Полностью в окне",
            memResult is not null && memResult.OriginalHistoryTokens > memResult.OptimizedHistoryTokens
                ? $"Исходная история ~{memResult.OriginalHistoryTokens:N0} ток. → после программного сжатия ~{memResult.OptimizedHistoryTokens:N0} ток."
                : "Передаётся в хронологическом порядке с учётом лимита контекста",
            historyMessages.LastOrDefault()?.Content ?? string.Empty,
            explicitTokens: historyTokens);
    }

    private void ApplyMessageFilter()
    {
        FilteredApiMessages.Clear();
        var q = SearchQuery.Trim();

        foreach (var item in _allApiMessages)
        {
            if (RoleFilter != "all" && !string.Equals(item.Role, RoleFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrEmpty(q) &&
                !item.Content.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !item.SourceLabel.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;

            FilteredApiMessages.Add(item);
        }

        OnPropertyChanged(nameof(HasFilteredMessages));
    }

    private static int EstimateTokens(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : (int)Math.Ceiling(text.Length / 3.5);

    private static string TrimPreview(string text, int maxChars = 360)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var trimmed = text.Trim();
        return trimmed.Length <= maxChars ? trimmed : $"{trimmed[..maxChars].TrimEnd()}…";
    }
}
