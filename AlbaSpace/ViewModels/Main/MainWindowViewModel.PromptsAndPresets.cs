using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;
using AlbaSpace.Services;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private void UpdateContextStats()
    {
        var parts = BuildPromptParts();
        var sysTok = EstimateTokens(parts.System) + EstimateTokens(BuildCharacterPrompt(_currentChat));
        var injTok = parts.Injections.Sum(i => EstimateTokens(i.Content) + 4);
        var histTok = Messages
            .Where(m => !m.IsHiddenFromContext && !string.IsNullOrWhiteSpace(m.Content))
            .Sum(message => EstimateTokens(message.Content) + 4);
        var total = sysTok + injTok + histTok;

        SystemTokens = sysTok + injTok;
        HistoryTokens = histTok;
        EstimatedTokens = total;
        TokenUsagePercent = ContextLimit <= 0 ? 0 : Math.Clamp(total * 100.0 / ContextLimit, 0, 100);

        OnPropertyChanged(nameof(TokenUsageLabel));
        OnPropertyChanged(nameof(ContextMeterSummary));
        OnPropertyChanged(nameof(TokenBreakdownLabel));
        OnPropertyChanged(nameof(TotalPromptTokens));
    }

    private static int EstimateTokens(string? text) => string.IsNullOrEmpty(text)
        ? 0
        : (int)Math.Ceiling(text.Length / 3.5);

    private (string System, List<PromptInjection> Injections) BuildPromptParts()
    {
        var ordered = PromptModules.OrderBy(m => m.SortOrder).ThenBy(m => m.Id).ToList();
        var allItems = ordered.Cast<IPromptItem>().ToList();
        var vars = new Dictionary<string, string>(StringComparer.Ordinal);
        var rawDesc = _currentChat?.CharacterDescription ?? "";
        var macroContext = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["description"] = rawDesc,
            ["personality"] = ExtractCharacterSection(rawDesc, "Характер"),
            ["scenario"] = ExtractCharacterSection(rawDesc, "Сценарий")
        };

        var compilation = _promptCompiler.Compile(allItems, SystemPrompt);
        var system = SillyTavernMacroProcessor.Apply(compilation.Text, vars, macroContext);
        var htmlInstruction = BuildHtmlGenerationInstruction();
        var imageInstruction = BuildInlineImageGenerationInstruction();
        foreach (var instruction in new[] { htmlInstruction, imageInstruction }.Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            system = string.IsNullOrWhiteSpace(system)
                ? instruction
                : $"{system}{Environment.NewLine}{Environment.NewLine}{instruction}";
        }

        var injections = new List<PromptInjection>();
        foreach (var m in ordered.Where(m => m.IsEnabled && (m.InjectionPosition != 0 || m.Role != "system")))
        {
            var meta = _promptMetadataProvider.GetMetadata(m);
            if (meta.Role is PromptItemRole.Container or PromptItemRole.Switch)
                continue;

            var rawContent = _promptMetadataProvider.RemoveMetadata(m.Content);
            var rendered = _promptCompiler.RenderWithContext(rawContent, compilation.Context, allItems);
            var text = SillyTavernMacroProcessor.Apply(rendered, vars, macroContext);
            if (!string.IsNullOrWhiteSpace(text))
                injections.Add(new PromptInjection(m.Role, text, m.InjectionPosition, m.InjectionDepth, $"Архив: {m.Name}"));
        }

        var lorebookInjections = LorebookService.Activate(PreviewLorebooks, Messages.ToList(), _currentChat?.CharacterName, CurrentChatMacroContext);
        injections.AddRange(lorebookInjections);
        LorebookWorkspace.UpdateRuntimeStatuses(_currentChat?.CharacterName, lorebookInjections);

        if (!string.IsNullOrWhiteSpace(PostHistoryInstruction))
        {
            var renderedPost = _promptCompiler.RenderWithContext(PostHistoryInstruction.Trim(), compilation.Context, allItems);
            var postText = SillyTavernMacroProcessor.Apply(renderedPost, vars, macroContext);
            if (!string.IsNullOrWhiteSpace(postText))
            {
                var role = PostHistoryRole?.Trim().ToLowerInvariant() switch
                {
                    "user" => "user",
                    "assistant" => "assistant",
                    _ => "system"
                };
                injections.Add(new PromptInjection(role, postText, 1, Math.Clamp(PostHistoryDepth, 0, 50), "Заметка автора / Пост-инструкция"));
            }
        }

        return (system, injections);
    }

    private string BuildHtmlGenerationInstruction()
    {
        if (!IsHtmlGenerationEnabled)
            return string.Empty;

        var raw = HtmlGenerationMode switch
        {
            "Минимум" => HtmlPromptMinimum,
            "Обычно" => HtmlPromptNormal,
            "Максимум" => HtmlPromptMaximum,
            "Постоянно" => HtmlPromptAlways,
            _ => HtmlPromptMinimum
        };

        return string.IsNullOrWhiteSpace(raw) ? string.Empty : ChatMacroProcessor.Apply(raw.Trim(), CurrentChatMacroContext);
    }

    private string BuildInlineImageGenerationInstruction() =>
        EnableInlineImageGeneration && IsMediaSendingEnabled && !IsPerchanceProvider
            ? "When a scene would benefit from an illustration, you may insert one inline image using exactly this HTML form: <img data-iig-instruction='{\"prompt\":\"A concise visual description of the scene\",\"style\":\"optional visual style\",\"aspect_ratio\":\"16:9\",\"image_size\":\"1K\"}' src=\"[IMG:GEN]\">. Keep the data-iig-instruction value valid JSON, use single quotes around that JSON attribute, encode apostrophes inside JSON strings as \\u0027, and put the image at the exact point in your reply where it belongs. Do not output an image tag unless an image is useful; limit to 3 images per reply. Never use code fences for the tag."
            : string.Empty;

    private string BuildEffectiveSystemPrompt() => BuildPromptParts().System;

    [RelayCommand]
    private void ToggleHtmlPromptEditor() => IsHtmlPromptEditorExpanded = !IsHtmlPromptEditorExpanded;

    [RelayCommand]
    private void ToggleCharacterPromptEditor() => IsCharacterPromptEditorExpanded = !IsCharacterPromptEditorExpanded;

    [RelayCommand]
    private void TogglePostHistoryEditor() => IsPostHistoryEditorExpanded = !IsPostHistoryEditorExpanded;

    [RelayCommand]
    private void ResetActiveHtmlPrompt()
    {
        ActiveHtmlPromptText = HtmlGenerationMode switch
        {
            "Минимум" => GenerationSettings.DefaultHtmlPromptMinimum,
            "Обычно" => GenerationSettings.DefaultHtmlPromptNormal,
            "Максимум" => GenerationSettings.DefaultHtmlPromptMaximum,
            "Постоянно" => GenerationSettings.DefaultHtmlPromptAlways,
            _ => GenerationSettings.DefaultHtmlPromptMinimum
        };
        StatusMessage = $"Промпт HTML ({HtmlGenerationMode}) сброшен к стандартному";
    }

    [RelayCommand]
    private void ResetCharacterPromptTemplate()
    {
        CharacterPromptTemplate = GenerationSettings.DefaultCharacterPromptTemplate;
        StatusMessage = "Шаблон карточки персонажа сброшен к стандартному";
    }

    [RelayCommand]
    private async Task OpenPromptInspectorAsync(string? initialTab = null)
    {
        int? parsedTab = int.TryParse(initialTab, out var idx) ? idx : null;
        await PromptInspector.OpenAndRefreshAsync(parsedTab);
    }

    private PromptInspectorInputSnapshot BuildPromptInspectorSnapshot()
    {
        var gen = BuildGenerationSettings(includePromptModules: true);
        var charPrompt = BuildCharacterPrompt(_currentChat);
        var htmlInstruction = BuildHtmlGenerationInstruction();
        return new PromptInspectorInputSnapshot(
            ActiveChat: _currentChat,
            ActiveProfile: BuildActiveProfile(),
            AllProfiles: Profiles.ToList(),
            GenerationSettings: gen,
            History: Messages.ToList(),
            BaseSystemPromptRaw: SystemPrompt,
            CharacterPromptText: charPrompt,
            HtmlInstructionText: htmlInstruction,
            IsHtmlEnabled: IsHtmlGenerationEnabled,
            HtmlMode: HtmlGenerationMode,
            PostHistoryInstructionRaw: PostHistoryInstruction,
            PostHistoryRole: PostHistoryRole,
            PostHistoryDepth: Math.Clamp(PostHistoryDepth, 0, 50),
            ActivePromptModulesCount: PromptModules.Count(m => m.IsEnabled),
            TotalPromptModulesCount: PromptModules.Count,
            ActivePersonaName: ActivePersonaName);
    }

    public async Task ImportPromptPresetAsync(string path)
    {
        try
        {
            var result = SillyTavernPresetImporter.Import(path);
            var baseName = result.Preset.Name;
            var name = baseName;
            for (var i = 2; GenerationPresets.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)); i++)
                name = $"{baseName} ({i})";
            result.Preset.Name = name;

            foreach (var module in PromptModules.ToList())
                await _db.DeletePromptModuleAsync(module.Id);
            PromptModules.Clear();
            foreach (var module in result.Modules)
            {
                await _db.SavePromptModuleAsync(module);
                PromptModules.Add(module);
            }

            await _db.SaveGenerationPresetAsync(result.Preset);
            GenerationPresets.Add(result.Preset);
            SelectedGenerationPreset = result.Preset;

            _promptStateManager.Initialize(PromptModules.Cast<IPromptItem>());
            PromptWorkspace.RefreshItems();
            UpdateContextStats();
            StatusMessage = $"Пресет «{name}» импортирован: модулей {result.Modules.Count}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось импортировать пресет: {ex.Message}";
        }
    }

    public async Task ExportPromptPresetAsync(string path)
    {
        try
        {
            var ordered = PromptModules
                .OrderBy(m => m.SortOrder)
                .ThenBy(m => m.Id)
                .ToList();

            var preHistory = ordered.Where(m => m.InjectionPosition != 3).ToList();
            var postHistory = ordered.Where(m => m.InjectionPosition == 3).ToList();

            var promptsList = new List<object>();
            var orderList = new List<object>();

            void AddModuleEntry(PromptModule module)
            {
                var id = $"prompt_{module.Id}";
                promptsList.Add(new
                {
                    identifier = id,
                    name = module.Name,
                    role = module.Role,
                    content = module.Content,
                    injection_position = module.InjectionPosition,
                    injection_depth = module.InjectionDepth,
                    system_prompt = false,
                    marker = false
                });

                orderList.Add(new
                {
                    identifier = id,
                    enabled = module.IsEnabled
                });
            }

            foreach (var module in preHistory)
                AddModuleEntry(module);

            promptsList.Add(new
            {
                identifier = "chatHistory",
                name = "Chat History",
                role = "system",
                content = string.Empty,
                injection_position = 0,
                injection_depth = 0,
                system_prompt = true,
                marker = true
            });
            orderList.Add(new
            {
                identifier = "chatHistory",
                enabled = true
            });

            foreach (var module in postHistory)
                AddModuleEntry(module);

            using var logitBiasDoc = ParseLogitBiasJsonForExport(LogitBiasData);
            var exportObj = new
            {
                name = string.IsNullOrWhiteSpace(GenerationPresetName) ? "AlbaSpace-Preset" : GenerationPresetName.Trim(),
                temperature = Temperature,
                top_p = TopP,
                frequency_penalty = FrequencyPenalty,
                presence_penalty = PresencePenalty,
                openai_max_tokens = (int)MaxTokens,
                openai_max_context = ContextLimit,
                uncap_context = UncapContext,
                swipes = SwipesPerGeneration,
                stream = StreamResponse,
                seed = Seed,
                character_name_wrap = CharacterNameInsertion,
                continue_postfix = ContinuePostfix,
                continue_prefill = ContinuePrefill,
                merge_system_messages = MergeSystemMessages,
                enable_tools = EnableTools,
                interleaved_thinking = InterleavedThinking,
                send_inline_media = SendInlineMedia,
                inline_image_quality = InlineImageQuality,
                request_reasoning = RequestReasoning,
                reasoning_effort = ReasoningEffort,
                verbosity = Verbosity,
                logit_bias_preset = LogitBiasPreset,
                logit_bias = logitBiasDoc.RootElement,
                prompts = promptsList,
                prompt_order = new[]
                {
                    new
                    {
                        character_id = 0,
                        order = orderList
                    }
                }
            };

            var json = JsonSerializer.Serialize(exportObj, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(path, json);
            StatusMessage = $"Пресет успешно экспортирован: {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось экспортировать пресет: {ex.Message}";
        }
    }

    private static JsonDocument ParseLogitBiasJsonForExport(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                return JsonDocument.Parse(raw, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                });
            }
            catch
            {
            }
        }

        return JsonDocument.Parse("[]");
    }

    private Dictionary<string, bool> GetPromptStateRequests() => PromptModules
        .Cast<IPromptItem>()
        .ToDictionary(item =>
        {
            var metadata = _promptMetadataProvider.GetMetadata(item);
            return string.IsNullOrWhiteSpace(metadata.LogicalKey) ? item.LogicalKey : metadata.LogicalKey.Trim();
        }, item => item.IsEnabled, StringComparer.OrdinalIgnoreCase);

    private string GetPromptLogicalKey(IPromptItem item)
    {
        var metadata = _promptMetadataProvider.GetMetadata(item);
        return string.IsNullOrWhiteSpace(metadata.LogicalKey) ? item.LogicalKey : metadata.LogicalKey.Trim();
    }

    public async Task SetPromptBranchEnabledAsync(string logicalKey, bool enabled)
    {
        var hierarchy = PromptHierarchy.Build(PromptModules.Cast<IPromptItem>(), _promptMetadataProvider);
        _promptStateManager.SetBranchEnabled(PromptModules.Cast<IPromptItem>(), hierarchy, logicalKey, enabled);
        foreach (var module in PromptModules)
            await _db.SavePromptModuleAsync(module);
        UpdateContextStats();
    }

    public async Task MovePromptBranchAsync(string logicalKey, int destinationIndex)
    {
        var hierarchy = PromptHierarchy.Build(PromptModules.Cast<IPromptItem>(), _promptMetadataProvider);
        var orderedItems = hierarchy.MoveBranch(logicalKey, destinationIndex).Cast<PromptModule>().ToArray();
        PromptModules.Clear();
        foreach (var item in orderedItems)
            PromptModules.Add(item);
        foreach (var module in PromptModules)
            await _db.SavePromptModuleAsync(module);
        SortPromptModules();
    }

    public PromptConfigurationSnapshot CapturePromptSnapshot() =>
        PromptSnapshotService.Capture(PromptModules.Cast<IPromptItem>(), _promptMetadataProvider);

    public async Task<PromptSnapshotApplyReport> ApplyPromptSnapshotAsync(PromptConfigurationSnapshot snapshot)
    {
        var report = PromptSnapshotService.Apply(
            snapshot, PromptModules.Cast<IPromptItem>(), _promptMetadataProvider, _promptStateManager);
        foreach (var module in PromptModules)
            await _db.SavePromptModuleAsync(module);
        UpdateContextStats();
        return report;
    }

    private void SortPromptModules()
    {
        var sorted = PromptModules
            .OrderBy(module => module.SortOrder)
            .ThenBy(module => module.Id)
            .ToList();

        PromptModules.Clear();
        foreach (var module in sorted)
            PromptModules.Add(module);

        OnPropertyChanged(nameof(HasPromptModules));
    }

    private string NormalizeHtmlGenerationMode(string? mode, int aggressiveness)
    {
        if (!string.IsNullOrWhiteSpace(mode))
        {
            if (HtmlGenerationModes.Contains(mode))
                return mode;

            // Обратная совместимость со старыми значениями в SQLite
            switch (mode.Trim())
            {
                case "Свободный":
                    return "Обычно";
                case "Максимальный":
                    return "Максимум";
                case "Повсеместно":
                    return "Постоянно";
            }
        }

        return aggressiveness switch
        {
            <= 25 => "Минимум",
            <= 55 => "Обычно",
            <= 85 => "Максимум",
            _ => "Постоянно"
        };
    }

    private static int GetHtmlAggressivenessValue(string mode) => mode switch
    {
        "Минимум" => 10,
        "Обычно" => 40,
        "Максимум" => 70,
        "Постоянно" => 100,
        _ => 10
    };

    [RelayCommand]
    private void ApplyPreset(string? presetName)
    {
        if (string.IsNullOrEmpty(presetName)) return;
        ActivePresetName = presetName;

        switch (presetName)
        {
            case "Roleplay":
                Temperature = 0.90;
                MaxTokens = 512;
                break;
            case "Creative":
                Temperature = 1.15;
                MaxTokens = 1024;
                break;
            case "Precise":
                Temperature = 0.25;
                MaxTokens = 1024;
                break;
            case "Balanced":
                Temperature = 0.70;
                MaxTokens = 1024;
                break;
        }

        StatusMessage = $"Применён пресет: {presetName}";
    }


    [RelayCommand]
    private void NewGenerationPreset()
    {
        SelectedGenerationPreset = null;
        GenerationPresetName = string.Empty;
        StatusMessage = "Создание нового пресета (заполните параметры и нажмите Сохранить)";
    }

    [RelayCommand]
    private void UnlinkGenerationPreset()
    {
        SelectedGenerationPreset = null;
        ActivePresetName = "Пользовательский";
        GenerationPresetName = string.Empty;
        StatusMessage = "Пресет отвязан (используются текущие параметры)";
    }

    [RelayCommand]
    private async Task DeleteGenerationPresetAsync()
    {
        if (SelectedGenerationPreset is null)
        {
            StatusMessage = "Выберите пресет для удаления";
            return;
        }

        var preset = SelectedGenerationPreset;
        try
        {
            await _db.DeleteGenerationPresetAsync(preset.Id);
            GenerationPresets.Remove(preset);
            SelectedGenerationPreset = GenerationPresets.FirstOrDefault();
            StatusMessage = $"Пресет «{preset.Name}» удалён";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось удалить пресет: {ex.Message}";
        }
    }

    [RelayCommand]
    private Task RenameGenerationPresetAsync() => RenameGenerationPresetCoreAsync();

    private async Task<bool> RenameGenerationPresetCoreAsync()
    {
        var current = SelectedGenerationPreset;
        if (current is null)
        {
            StatusMessage = "Выберите пресет для переименования";
            return false;
        }

        var newName = GenerationPresetName.Trim();
        if (string.IsNullOrWhiteSpace(newName))
        {
            StatusMessage = "Введите новое имя пресета";
            return false;
        }

        var isDuplicate = GenerationPresets.Any(p =>
            !ReferenceEquals(p, current) &&
            (current.Id <= 0 || p.Id != current.Id) &&
            string.Equals(p.Name.Trim(), newName, StringComparison.OrdinalIgnoreCase));
        if (isDuplicate)
        {
            StatusMessage = $"Пресет с именем «{newName}» уже существует";
            return false;
        }

        var renamed = new GenerationPreset
        {
            Id = current.Id,
            Name = newName,
            Temperature = current.Temperature,
            MaxTokens = current.MaxTokens,
            MaxContextTokens = current.MaxContextTokens,
            EnableMediaSending = current.EnableMediaSending,
            AllowModelMedia = current.AllowModelMedia,
            EnableHtmlGeneration = current.EnableHtmlGeneration,
            HtmlAggressiveness = current.HtmlAggressiveness,
            HtmlGenerationMode = current.HtmlGenerationMode,
            SystemPrompt = current.SystemPrompt,
            TopP = current.TopP,
            FrequencyPenalty = current.FrequencyPenalty,
            PresencePenalty = current.PresencePenalty,
            UncapContext = current.UncapContext,
            SwipesPerGeneration = current.SwipesPerGeneration,
            StreamResponse = current.StreamResponse,
            Seed = current.Seed,
            CharacterNameInsertion = current.CharacterNameInsertion,
            ContinuePostfix = current.ContinuePostfix,
            ContinuePrefill = current.ContinuePrefill,
            MergeSystemMessages = current.MergeSystemMessages,
            EnableTools = current.EnableTools,
            InterleavedThinking = current.InterleavedThinking,
            SendInlineMedia = current.SendInlineMedia,
            InlineImageQuality = current.InlineImageQuality,
            RequestReasoning = current.RequestReasoning,
            ReasoningEffort = current.ReasoningEffort,
            Verbosity = current.Verbosity,
            LogitBiasPreset = current.LogitBiasPreset,
            LogitBiasData = current.LogitBiasData
        };

        try
        {
            await _db.SaveGenerationPresetAsync(renamed);
            var index = GenerationPresets.IndexOf(current);
            if (index >= 0)
            {
                GenerationPresets[index] = renamed;
            }
            SelectedGenerationPreset = renamed;
            ActivePresetName = newName;
            StatusMessage = $"Пресет переименован в «{newName}»";
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось переименовать пресет: {ex.Message}";
            return false;
        }
    }

    [RelayCommand]
    private async Task DuplicateGenerationPresetAsync()
    {
        var baseName = string.IsNullOrWhiteSpace(GenerationPresetName) ? "Пресет (копия)" : $"{GenerationPresetName} (копия)";
        GenerationPresetName = baseName;
        SelectedGenerationPreset = null;
        await SaveGenerationPresetAsync();
    }

    [RelayCommand]
    private void SelectGenerationTab(string? tabIndex)
    {
        if (int.TryParse(tabIndex, out var idx))
            SelectedGenerationTab = Math.Clamp(idx, 0, 4);
    }

    [RelayCommand]
    private void BeginRenameGenerationPreset()
    {
        if (SelectedGenerationPreset is null)
        {
            StatusMessage = "Выберите пресет для переименования";
            return;
        }

        IsCreatingPresetName = false;
        GenerationPresetName = SelectedGenerationPreset.Name;
        IsPresetNameEditorOpen = true;
    }

    [RelayCommand]
    private void BeginCreateGenerationPreset()
    {
        IsCreatingPresetName = true;
        GenerationPresetName = SelectedGenerationPreset is null
            ? "Новый пресет"
            : $"{SelectedGenerationPreset.Name} (копия)";
        IsPresetNameEditorOpen = true;
    }

    [RelayCommand]
    private void CancelPresetNameEditor()
    {
        IsPresetNameEditorOpen = false;
        if (SelectedGenerationPreset is not null)
            GenerationPresetName = SelectedGenerationPreset.Name;
    }

    [RelayCommand]
    private async Task ConfirmPresetNameEditorAsync()
    {
        var trimmed = GenerationPresetName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            StatusMessage = "Укажите название пресета";
            return;
        }

        GenerationPresetName = trimmed;
        if (IsCreatingPresetName)
        {
            SelectedGenerationPreset = null;
            await SaveGenerationPresetAsync();
            IsPresetNameEditorOpen = false;
        }
        else
        {
            if (await RenameGenerationPresetCoreAsync())
                IsPresetNameEditorOpen = false;
        }
    }

    [RelayCommand]
    private void ToggleLogitBiasEditor() => IsLogitBiasEditorExpanded = !IsLogitBiasEditorExpanded;

    [RelayCommand]
    private async Task SaveGenerationPresetAsync()
    {
        var name = GenerationPresetName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            if (SelectedGenerationPreset is not null)
            {
                name = SelectedGenerationPreset.Name.Trim();
                GenerationPresetName = name;
            }
            else
            {
                IsCreatingPresetName = true;
                GenerationPresetName = "Новый пресет";
                IsPresetNameEditorOpen = true;
                return;
            }
        }

        var selected = SelectedGenerationPreset ?? GenerationPresets.FirstOrDefault(
            preset => string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase));
        var preset = new GenerationPreset
        {
            Id = selected?.Id ?? 0,
            Name = name,
            Temperature = Temperature,
            MaxTokens = Math.Clamp((int)MaxTokens, 0, 2_000_000),
            MaxContextTokens = ContextLimit,
            UncapContext = UncapContext,
            SwipesPerGeneration = Math.Max(1, SwipesPerGeneration),
            StreamResponse = StreamResponse,
            TopP = TopP,
            FrequencyPenalty = FrequencyPenalty,
            PresencePenalty = PresencePenalty,
            Seed = Seed,
            CharacterNameInsertion = CharacterNameInsertion,
            ContinuePostfix = ContinuePostfix,
            ContinuePrefill = ContinuePrefill,
            MergeSystemMessages = MergeSystemMessages,
            EnableTools = EnableTools,
            InterleavedThinking = InterleavedThinking,
            SendInlineMedia = SendInlineMedia,
            InlineImageQuality = InlineImageQuality,
            RequestReasoning = RequestReasoning,
            ReasoningEffort = ReasoningEffort,
            Verbosity = Verbosity,
            LogitBiasPreset = LogitBiasPreset,
            LogitBiasData = string.IsNullOrWhiteSpace(LogitBiasData) ? "[]" : LogitBiasData.Trim(),
            EnableMediaSending = IsMediaSendingEnabled,
            AllowModelMedia = AllowModelMedia,
            EnableHtmlGeneration = IsHtmlGenerationEnabled,
            HtmlAggressiveness = (int)Math.Clamp(HtmlAggressiveness, 0, 100),
            HtmlGenerationMode = HtmlGenerationMode,
            SystemPrompt = SystemPrompt.Trim()
        };

        try
        {
            await _db.SaveGenerationPresetAsync(preset);
            if (selected is null)
            {
                GenerationPresets.Add(preset);
            }
            else
            {
                var index = GenerationPresets.IndexOf(selected);
                if (index >= 0)
                    GenerationPresets[index] = preset;
            }

            SelectedGenerationPreset = preset;
            StatusMessage = $"Пресет «{preset.Name}» сохранён";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось сохранить пресет: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task AddPromptSectionAsync()
    {
        var module = new PromptModule
        {
            Name = "# Новая секция",
            Content = "<!-- prompt:role=container; level=1; icon=▣; color=#51A9E8; description=Секция для группировки промптов -->",
            IsEnabled = true,
            SortOrder = PromptModules.Count == 0 ? 0 : PromptModules.Max(item => item.SortOrder) + 1
        };

        try
        {
            await _db.SavePromptModuleAsync(module);
            PromptModules.Add(module);
            _promptStateManager.Initialize(PromptModules.Cast<IPromptItem>());
            PromptWorkspace.RefreshItems();
            PromptWorkspace.ViewMode = PromptWorkspaceViewMode.CategoryTray;
            PromptWorkspace.SelectedCategory = PromptWorkspace.RootSections
                .FirstOrDefault(section => string.Equals(section.LogicalKey, module.LogicalKey, StringComparison.OrdinalIgnoreCase));
            UpdateContextStats();
            StatusMessage = "Создана новая секция промптов";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось создать секцию промптов: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task AddPromptModuleAsync()
    {
        var existing = PromptModules.OrderBy(item => item.SortOrder).ThenBy(item => item.Id).ToList();
        var previousOrders = existing.ToDictionary(item => item, item => item.SortOrder);
        var selectedSection = PromptWorkspace.SelectedCategory?.TreeNode;
        var hierarchy = PromptHierarchy.Build(existing.Cast<IPromptItem>(), _promptMetadataProvider);
        var insertionIndex = existing.Count;
        var level = 1;

        if (selectedSection is not null)
        {
            var section = hierarchy.Roots.FirstOrDefault(node =>
                string.Equals(node.LogicalKey, selectedSection.LogicalKey, StringComparison.OrdinalIgnoreCase));
            if (section is not null)
            {
                level = Math.Min(6, section.Level + 1);
                var sectionItems = section.DescendantsAndSelf().Select(node => node.Item).ToHashSet();
                insertionIndex = existing.FindLastIndex(item => sectionItems.Contains(item)) + 1;
            }
        }

        var module = new PromptModule
        {
            Name = level == 1 && selectedSection is null
                ? $"Новый промпт {PromptModules.Count + 1}"
                : $"{new string('#', level)} Новый промпт",
            IsEnabled = true
        };
        existing.Insert(insertionIndex, module);
        for (var index = 0; index < existing.Count; index++)
            existing[index].SortOrder = index;

        try
        {
            await _db.SavePromptModuleAsync(module);
            PromptModules.Add(module);
            await _db.SavePromptModulesAsync(existing.Where(item => !ReferenceEquals(item, module)));
            _promptStateManager.Initialize(PromptModules.Cast<IPromptItem>());
            SortPromptModules();
            PromptWorkspace.RefreshItems();
            PromptWorkspace.SelectedNode = PromptWorkspace.VisibleNodes
                .FirstOrDefault(node => string.Equals(node.LogicalKey, module.LogicalKey, StringComparison.OrdinalIgnoreCase));
            UpdateContextStats();
            StatusMessage = "Добавлен новый промпт в выбранную секцию";
        }
        catch (Exception ex)
        {
            var cleanupFailure = string.Empty;
            if (module.Id > 0)
            {
                PromptModules.Remove(module);
                try
                {
                    await _db.DeletePromptModuleAsync(module.Id);
                }
                catch (Exception cleanupException)
                {
                    cleanupFailure = $" Не удалось удалить незавершённую запись: {cleanupException.Message}";
                }
            }
            foreach (var pair in previousOrders)
                pair.Key.SortOrder = pair.Value;
            SortPromptModules();
            PromptWorkspace.RefreshItems();
            StatusMessage = $"Не удалось добавить промпт: {ex.Message}{cleanupFailure}";
        }
    }

    [RelayCommand]
    private async Task SavePromptModuleAsync(PromptModule? module)
    {
        if (module is null) return;
        PromptStateChangeReport? stateChanges = null;

        var index = PromptModules.IndexOf(module);
        module.Name = string.IsNullOrWhiteSpace(module.Name)
            ? $"Модуль {Math.Max(1, index + 1)}"
            : module.Name.Trim();
        module.Content = module.Content?.Trim() ?? string.Empty;
        module.SortOrder = Math.Max(0, module.SortOrder);

        try
        {
            var metadata = _promptMetadataProvider.GetMetadata(module);
            var logicalKey = string.IsNullOrWhiteSpace(metadata.LogicalKey) ? module.LogicalKey : metadata.LogicalKey.Trim();
            if (metadata.Role == PromptItemRole.Container
                && _promptStateManager.GetCommittedState(logicalKey, module.IsEnabled) != module.IsEnabled)
            {
                var hierarchy = PromptHierarchy.Build(PromptModules.Cast<IPromptItem>(), _promptMetadataProvider);
                stateChanges = _promptStateManager.SetBranchEnabled(
                    PromptModules.Cast<IPromptItem>(), hierarchy, logicalKey, module.IsEnabled);
            }
            else
            {
                stateChanges = _promptStateManager.ApplyDesiredStates(
                    PromptModules.Cast<IPromptItem>(), GetPromptStateRequests());
            }

            await _db.SavePromptModulesAsync(PromptModules);
            PromptWorkspace.RefreshItems();
            SortPromptModules();
            UpdateContextStats();
            StatusMessage = $"Блок «{module.Name}» сохранён";
        }
        catch (Exception ex)
        {
            if (stateChanges is not null)
            {
                _promptStateManager.Rollback(stateChanges, PromptModules.Cast<IPromptItem>());
                PromptWorkspace.RefreshItems();
            }
            else
                _promptStateManager.RestoreCommittedStates();
            StatusMessage = $"Не удалось сохранить блок промпта: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task DeletePromptModuleAsync(PromptModule? module)
    {
        if (module is null) return;

        try
        {
            var logicalKey = GetPromptLogicalKey(module);
            var dependents = PromptModules
                .Where(candidate => !ReferenceEquals(candidate, module))
                .Where(candidate =>
                {
                    var metadata = _promptMetadataProvider.GetMetadata(candidate);
                    return metadata.Requires.Contains(logicalKey, StringComparer.OrdinalIgnoreCase)
                        || metadata.ConflictsWith.Contains(logicalKey, StringComparer.OrdinalIgnoreCase);
                })
                .Select(candidate => candidate.Name)
                .ToArray();
            if (dependents.Length > 0)
            {
                StatusMessage = $"Нельзя удалить блок «{module.Name}»: на него ссылаются правила блоков {string.Join(", ", dependents)}.";
                return;
            }

            await _db.DeletePromptModuleAsync(module.Id);
            PromptModules.Remove(module);
            for (var index = 0; index < PromptModules.Count; index++)
            {
                PromptModules[index].SortOrder = index;
                await _db.SavePromptModuleAsync(PromptModules[index]);
            }

            SortPromptModules();
            _promptStateManager.Initialize(PromptModules.Cast<IPromptItem>());
            _promptStateManager.ApplyDesiredStates(
                PromptModules.Cast<IPromptItem>(), GetPromptStateRequests());
            PromptWorkspace.RefreshItems();
            UpdateContextStats();
            StatusMessage = "Блок промпта удалён";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось удалить блок промпта: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SaveGenerationSettingsAsync()
    {
        try
        {
            await _db.SaveGenerationSettingsAsync(BuildGenerationSettings());
            if (_currentChat is not null)
            {
                await _db.UpdateChatDetailsAsync(_currentChat);
            }
            StatusMessage = "Параметры сохранены";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка сохранения генерации: {ex.Message}";
        }
    }


    private GenerationSettings BuildGenerationSettings(bool includePromptModules = false)
    {
        var parts = includePromptModules ? BuildPromptParts() : (System: SystemPrompt.Trim(), Injections: new List<PromptInjection>());
        var preset = SelectedGenerationPreset;
        return new GenerationSettings
        {
            TopP = TopP,
            FrequencyPenalty = FrequencyPenalty,
            PresencePenalty = PresencePenalty,
            UncapContext = UncapContext,
            SwipesPerGeneration = Math.Max(1, SwipesPerGeneration),
            StreamResponse = StreamResponse,
            Seed = Seed,
            CharacterNameInsertion = CharacterNameInsertion,
            ContinuePostfix = ContinuePostfix,
            ContinuePrefill = ContinuePrefill,
            MergeSystemMessages = MergeSystemMessages,
            EnableTools = EnableTools,
            InterleavedThinking = InterleavedThinking,
            SendInlineMedia = SendInlineMedia,
            InlineImageQuality = InlineImageQuality,
            RequestReasoning = RequestReasoning,
            ReasoningEffort = ReasoningEffort,
            Verbosity = Verbosity,
            LogitBiasPreset = LogitBiasPreset,
            LogitBiasData = string.IsNullOrWhiteSpace(LogitBiasData) ? "[]" : LogitBiasData.Trim(),
            Injections = parts.Injections,
            Temperature = Temperature,
            MaxTokens = Math.Clamp((int)MaxTokens, 0, 2_000_000),
            MaxContextTokens = ContextLimit,
            EnableMediaSending = IsMediaSendingEnabled,
            AllowModelMedia = AllowModelMedia,
            EnableInlineImageGeneration = EnableInlineImageGeneration,
            ImageGenerationProvider = ImageGenerationProvider,
            ImageGenerationBaseUrl = ImageGenerationBaseUrl,
            ImageGenerationRawEndpoint = ImageGenerationRawEndpoint,
            ImageGenerationApiKey = ImageGenerationApiKey,
            ImageGenerationModel = ImageGenerationModel,
            ImageGenerationSize = ImageGenerationSize,
            ImageGenerationQuality = ImageGenerationQuality,
            ImageGenerationAspectRatio = ImageGenerationAspectRatio,
            ImageGenerationImageSize = ImageGenerationImageSize,
            ImageGenerationNegativePrompt = ImageGenerationNegativePrompt,
            ImageGenerationSteps = Math.Clamp(ImageGenerationSteps, 1, 150),
            ImageGenerationSampler = ImageGenerationSampler,
            ImageGenerationGuidanceScale = Math.Clamp(ImageGenerationGuidanceScale, 0, 50),
            ImageGenerationGuidanceRescale = Math.Clamp(ImageGenerationGuidanceRescale, 0, 1),
            ImageGenerationPollIntervalSeconds = Math.Clamp(ImageGenerationPollIntervalSeconds, 1, 30),
            ImageGenerationPollTimeoutSeconds = Math.Clamp(ImageGenerationPollTimeoutSeconds, 30, 900),
            OfferStartupMessageTranslation = OfferStartupMessageTranslation,
            StartupTranslationProvider = "Google Translate",
            MainCharacterName = _mainCharacterName,
            MacroContext = CurrentChatMacroContext,
            EnableHtmlGeneration = IsHtmlGenerationEnabled,
            HtmlAggressiveness = GetHtmlAggressivenessValue(HtmlGenerationMode),
            HtmlGenerationMode = HtmlGenerationMode,
            SystemPrompt = parts.System,
            UserAvatarPath = UserAvatarPath,
            BackgroundImagePath = BackgroundImagePath,
            UserInterfaceFontFamily = UserInterfaceFontFamily,
            CharacterPromptTemplate = CharacterPromptTemplate,
            HtmlPromptMinimum = HtmlPromptMinimum,
            HtmlPromptNormal = HtmlPromptNormal,
            HtmlPromptMaximum = HtmlPromptMaximum,
            HtmlPromptAlways = HtmlPromptAlways,
            PostHistoryInstruction = PostHistoryInstruction,
            PostHistoryRole = PostHistoryRole,
            PostHistoryDepth = Math.Clamp(PostHistoryDepth, 0, 50),
            DescriptionExpansionPrompt = _descriptionExpansionPrompt,
            FirstMessageExpansionPrompt = _firstMessageExpansionPrompt
        };
    }
}
