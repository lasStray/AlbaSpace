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
    [RelayCommand]
    private void AttachMedia()
    {
        if (!IsMediaSendingEnabled)
        {
            StatusMessage = "Отправка мультимедиа отключена в настройках генерации";
            return;
        }

        StatusMessage = "Поддержка изображений и документов в запросе появится позже";
    }

    [RelayCommand]
    private void RollDice()
    {
        var roll = _rng.Next(1, 21);
        var suffix = string.IsNullOrWhiteSpace(InputText) ? "" : " ";
        InputText += $"{suffix}[🎲 d20: {roll}] ";
    }

    [RelayCommand]
    private void InsertMacro(string? macro)
    {
        if (string.IsNullOrEmpty(macro)) return;

        var token = macro switch
        {
            "char" => "{{char}}",
            "user" => "{{user}}",
            _ => macro
        };

        var suffix = string.IsNullOrEmpty(InputText) || InputText.EndsWith(' ') ? "" : " ";
        InputText += $"{suffix}{token} ";
    }

    [RelayCommand]
    private void InsertQuickText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var suffix = string.IsNullOrEmpty(InputText) || InputText.EndsWith(' ') ? "" : " ";
        InputText += $"{suffix}{text}";
    }

    [RelayCommand]
    private async Task ContinueGenerationAsync()
    {
        if (IsBusy) return;

        var lastBot = Messages.LastOrDefault(m => !m.IsUser);
        if (lastBot is not null)
        {
            await RegenerateMessageAsync(lastBot);
        }
        else
        {
            StatusMessage = "Сначала отправьте сообщение, чтобы сгенерировать ответ";
        }
    }

    public void NotifyFileDropped(string fileName)
    {
        if (!IsMediaSendingEnabled)
        {
            StatusMessage = "Отправка мультимедиа отключена в настройках генерации";
            return;
        }

        StatusMessage = $"Файл «{fileName}» добавлен (предпросмотр вложений скоро)";
    }

    [RelayCommand]
    private void BeginEditMessage(Message? message)
    {
        if (message is null || IsBusy) return;
        message.EditBuffer = message.Content;
        message.IsEditing = true;
    }

    [RelayCommand]
    private async Task SaveEditMessageAsync(Message? message)
    {
        if (message is null) return;
        var trimmed = message.EditBuffer.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;

        message.Content = trimmed;
        message.IsEditing = false;
        await _db.UpdateMessageContentAsync(message.Id, trimmed);
        UpdateSelectedChatMessageSummary();
        UpdateContextStats();
        StatusMessage = "Сообщение обновлено";
    }

    [RelayCommand]
    private void CancelEditMessage(Message? message)
    {
        if (message is null) return;
        message.IsEditing = false;
        message.EditBuffer = string.Empty;
    }

    [RelayCommand]
    private async Task TogglePinMessageAsync(Message? message)
    {
        if (message is null) return;
        message.IsPinned = !message.IsPinned;
        await _db.SetMessagePinnedAsync(message.Id, message.IsPinned);
        StatusMessage = message.IsPinned ? "Сообщение закреплено" : "Закрепление снято";
    }

    [RelayCommand]
    private async Task DeleteMessageAsync(Message? message)
    {
        if (message is null || IsBusy) return;

        await _db.DeleteMessageAsync(message.Id);
        Messages.Remove(message);
        ResetSwipeState();

        var lastMsg = Messages.LastOrDefault();
        if (lastMsg is not null && !lastMsg.IsUser && !string.IsNullOrEmpty(lastMsg.GroupId) && !lastMsg.IsGreeting)
        {
            var variants = await _db.GetVariantsAsync(lastMsg.GroupId);
            if (variants.Count > 0)
            {
                lastMsg.IsSwipeTarget = true;
                SwipeGroupId = lastMsg.GroupId;
                SwipeCount = variants.Count;
                var idx = variants.FindIndex(v => v.Id == lastMsg.Id);
                SwipePosition = idx >= 0 ? idx : 0;
            }
        }

        UpdateSelectedChatMessageSummary();
        UpdateContextStats();
        StatusMessage = "Сообщение удалено";
    }

    [RelayCommand]
    private async Task BranchFromMessageAsync(Message? message)
    {
        if (message is null || IsBusy || _currentChat is null) return;

        var idx = Messages.IndexOf(message);
        if (idx < 0) return;

        var branchTitle = $"{_currentChat.Title} (ветка)";
        var now = DateTime.UtcNow;
        var newId = await _db.CreateChatAsync(branchTitle, _currentChat.CharacterName);

        var slice = Messages.Take(idx + 1).ToList();
        var seq = 1;
        foreach (var src in slice)
        {
            await _db.AddMessageAsync(new Message
            {
                ChatId = newId,
                Role = src.Role,
                Content = src.Content,
                SequenceNumber = seq++,
                CreatedAt = src.CreatedAt,
                GroupId = src.Role == MessageRole.Assistant ? Guid.NewGuid().ToString("N") : string.Empty,
                VariantIndex = 0,
                IsPinned = src.IsPinned,
                GenerationSeconds = src.GenerationSeconds,
                MicroSummary = src.MicroSummary,
                IsMemoryPinned = src.IsMemoryPinned,
                IsExcludedFromMemory = src.IsExcludedFromMemory,
                IsHiddenFromContext = src.IsHiddenFromContext
            });
        }

        var branchChat = new Chat
        {
            Id = newId,
            Title = branchTitle,
            CreatedAt = now,
            UpdatedAt = now.ToString("O"),
            CharacterName = _currentChat.CharacterName,
            Bio = _currentChat.Bio,
            CharacterDescription = _currentChat.CharacterDescription,
            Age = _currentChat.Age,
            Sex = _currentChat.Sex,
            Gender = _currentChat.Gender,
            MainGenre = _currentChat.MainGenre,
            Tags = _currentChat.Tags,
            FirstMessage = _currentChat.FirstMessage,
            AlternateGreetings = _currentChat.AlternateGreetings,
            AvatarPath = _currentChat.AvatarPath
        };
        await _db.UpdateChatDetailsAsync(branchChat);

        Chats.Insert(0, branchChat);
        RebuildChatGroups();
        IsStartPageActive = false;
        await LoadChatAsync(branchChat);
        StatusMessage = "Создана ветка диалога";
    }

    [RelayCommand]
    private void StopGeneration()
    {
        if (!IsGenerating) return;
        try
        {
            _generationCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    [RelayCommand]
    private async Task RegenerateMessageAsync(Message? message)
    {
        if (message is null || message.IsUser || IsBusy || _currentChat is null) return;

        if (message.IsSwipeTarget && !string.IsNullOrEmpty(SwipeGroupId))
        {
            await GenerateNewVariantAsync(message);
            return;
        }

        if (string.IsNullOrWhiteSpace(BaseUrl))
        {
            StatusMessage = "Сначала укажите Base URL в настройках!";
            SelectedSettingsTab = 0;
            IsSettingsOpen = true;
            return;
        }

        IsBusy = true;
        IsGenerating = true;
        IsTyping = true;
        StatusMessage = "Перегенерация ответа...";

        using var cts = new CancellationTokenSource();
        _generationCts = cts;
        var sw = Stopwatch.StartNew();
        try
        {
            var idx = Messages.IndexOf(message);
            var history = Messages.Take(idx).ToList();
            var settings = BuildGenerationSettings(includePromptModules: true);
            settings.SwipesPerGeneration = 1;
            var preparedHistory = await PrepareMemoryAugmentedHistoryAsync(_currentChat, history, settings, cts.Token);

            var reply = await _llm.SendChatAsync(BuildActiveProfile(), settings, preparedHistory, BuildCharacterPrompt(_currentChat), cts.Token);
            sw.Stop();

            message.Content = reply;
            message.GenerationSeconds = sw.Elapsed.TotalSeconds;
            await _db.UpdateMessageContentAsync(message.Id, reply, message.GenerationSeconds);
            UpdateContextStats();
            StatusMessage = string.Empty;
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Генерация остановлена";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_generationCts, cts))
                _generationCts = null;
            IsTyping = false;
            IsGenerating = false;
            IsBusy = false;
        }
    }

    private async Task GenerateNewVariantAsync(Message inFeed)
    {
        if (_currentChat is null) return;

        if (string.IsNullOrWhiteSpace(BaseUrl))
        {
            StatusMessage = "Сначала укажите Base URL в настройках!";
            SelectedSettingsTab = 0;
            IsSettingsOpen = true;
            return;
        }

        IsBusy = true;
        IsGenerating = true;
        IsTyping = true;
        StatusMessage = "Генерация нового варианта...";

        using var cts = new CancellationTokenSource();
        _generationCts = cts;
        var sw = Stopwatch.StartNew();
        try
        {
            var feedIndex = Messages.IndexOf(inFeed);
            var history = Messages.Take(feedIndex).ToList();
            var settings = BuildGenerationSettings(includePromptModules: true);
            var preparedHistory = await PrepareMemoryAugmentedHistoryAsync(_currentChat, history, settings, cts.Token);

            var replies = await _llm.SendChatVariantsAsync(BuildActiveProfile(), settings, preparedHistory, BuildCharacterPrompt(_currentChat), cts.Token);
            sw.Stop();

            var elapsed = sw.Elapsed.TotalSeconds;
            var now = DateTime.UtcNow;
            var newVariants = replies.Select(reply => new Message
            {
                ChatId = _currentChat.Id,
                Role = MessageRole.Assistant,
                Content = reply,
                SequenceNumber = inFeed.SequenceNumber,
                CreatedAt = now,
                GroupId = SwipeGroupId,
                GenerationSeconds = elapsed
            }).ToList();

            var previousCount = SwipeCount;
            await _db.AddVariantsBatchAsync(newVariants, activeRelativeIndex: 0);

            var firstNew = newVariants[0];
            inFeed.Id = firstNew.Id;
            inFeed.Content = firstNew.Content;
            inFeed.VariantIndex = firstNew.VariantIndex;
            inFeed.GenerationSeconds = firstNew.GenerationSeconds;

            SwipeCount = previousCount + newVariants.Count;
            SwipePosition = previousCount;
            UpdateContextStats();

            var updatedAt = await _db.TouchChatAsync(_currentChat.Id);
            MoveCurrentChatToTop(updatedAt);

            StatusMessage = newVariants.Count > 1
                ? $"Сгенерировано вариантов: {newVariants.Count}"
                : string.Empty;
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Генерация остановлена";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_generationCts, cts))
                _generationCts = null;
            IsTyping = false;
            IsGenerating = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SwipeAsync(string? direction)
    {
        if (IsBusy || string.IsNullOrEmpty(SwipeGroupId) || _currentChat is null) return;

        var inFeed = Messages.LastOrDefault(m => m.GroupId == SwipeGroupId);
        if (inFeed is null) return;

        var newPos = direction == "left" ? SwipePosition - 1 : SwipePosition + 1;

        if (direction == "right" && newPos == SwipeCount)
        {
            await GenerateNewVariantAsync(inFeed);
            return;
        }

        if (newPos < 0 || newPos >= SwipeCount) return;

        var variants = await _db.GetVariantsAsync(SwipeGroupId);
        if (newPos >= variants.Count) return;

        var target = variants[newPos];
        await _db.SetActiveVariantAsync(SwipeGroupId, target.VariantIndex);

        inFeed.Content = target.Content;
        inFeed.Id = target.Id;
        inFeed.VariantIndex = target.VariantIndex;
        inFeed.GenerationSeconds = target.GenerationSeconds;
        SwipePosition = newPos;
        UpdateContextStats();
    }


    [RelayCommand]
    private async Task ClearChatAsync()
    {
        if (IsBusy || _currentChat is null) return;

        await _db.ClearMessagesAsync(_currentChat.Id);
        await _db.ClearChatMemoryAsync(_currentChat.Id);
        await _db.ClearChatSceneStateAsync(_currentChat.Id);
        Messages.Clear();
        ResetSwipeState();
        IsRoadwayPanelOpen = false;
        RoadwayOptions.Clear();
        await MemoryWorkspace.LoadForChatAsync(_currentChat);
        await SceneWorkspace.LoadForChatAsync(_currentChat);
        UpdateContextStats();
        StatusMessage = "История чата, память и сводка сцены очищены";
    }

    [RelayCommand]
    private async Task SendMessageAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(InputText))
            return;

        if (_currentChat is null)
        {
            StatusMessage = "Ошибка: чат не загрузился из базы данных.";
            return;
        }

        if (IsCharacterMuted)
        {
            StatusMessage = "Персонаж заглушён в текущей сцене (снимите Muted справа)";
            return;
        }

        if (string.IsNullOrWhiteSpace(BaseUrl))
        {
            StatusMessage = "Сначала укажите Base URL в настройках!";
            SelectedSettingsTab = 0;
            IsSettingsOpen = true;
            return;
        }

        IsStartPageActive = false;

        var userText = InputText.Trim();
        InputText = string.Empty;

        IsBusy = true;
        IsGenerating = true;
        IsTyping = true;
        StatusMessage = "Модель печатает...";

        using var cts = new CancellationTokenSource();
        _generationCts = cts;
        var sw = Stopwatch.StartNew();
        try
        {
            ResetSwipeState();

            var nextSeq = (Messages.LastOrDefault()?.SequenceNumber ?? 0) + 1;

            var userMsg = new Message
            {
                ChatId = _currentChat.Id,
                Role = MessageRole.User,
                Content = userText,
                SequenceNumber = nextSeq,
                CreatedAt = DateTime.UtcNow
            };

            await _db.AddMessageAsync(userMsg);
            Messages.Add(userMsg);
            UpdateContextStats();

            var genSettings = BuildGenerationSettings(includePromptModules: true);
            var preparedHistory = await PrepareMemoryAugmentedHistoryAsync(_currentChat, Messages.ToList(), genSettings, cts.Token);
            var replies = await _llm.SendChatVariantsAsync(BuildActiveProfile(), genSettings, preparedHistory, BuildCharacterPrompt(_currentChat), cts.Token);
            sw.Stop();

            var groupId = Guid.NewGuid().ToString("N");
            var elapsed = sw.Elapsed.TotalSeconds;
            var now = DateTime.UtcNow;

            var variants = replies.Select((reply, i) => new Message
            {
                ChatId = _currentChat.Id,
                Role = MessageRole.Assistant,
                Content = reply,
                SequenceNumber = nextSeq + 1,
                CreatedAt = now,
                GroupId = groupId,
                VariantIndex = i,
                IsSwipeTarget = i == 0,
                GenerationSeconds = elapsed
            }).ToList();

            await _db.AddVariantsBatchAsync(variants, activeRelativeIndex: 0);

            var botMsg = variants[0];
            Messages.Add(botMsg);
            UpdateContextStats();

            SwipeGroupId = groupId;
            SwipeCount = variants.Count;
            SwipePosition = 0;

            var updatedAt = await _db.TouchChatAsync(_currentChat.Id);
            MoveCurrentChatToTop(updatedAt);

            var chatForMemory = _currentChat;
            var snapshotForMemory = Messages.ToList();
            _ = RunBackgroundMemoryConsolidationAsync(chatForMemory, snapshotForMemory);

            StatusMessage = variants.Count > 1
                ? $"Сгенерировано вариантов: {variants.Count}"
                : string.Empty;
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Генерация остановлена";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_generationCts, cts))
                _generationCts = null;
            IsTyping = false;
            IsGenerating = false;
            IsBusy = false;
        }
    }

    private async Task<List<Message>> PrepareMemoryAugmentedHistoryAsync(
        Chat chat,
        List<Message> history,
        GenerationSettings settings,
        CancellationToken cancellationToken)
    {
        try
        {
            var memResult = await _memoryEngine.PrepareContextAsync(
                chat,
                history,
                Profiles.ToList(),
                BuildActiveProfile(),
                recordUsage: true,
                userName: ActivePersonaName,
                cancellationToken: cancellationToken);

            if (!string.IsNullOrWhiteSpace(memResult.CompiledMemoryBlock))
            {
                if (memResult.InjectionPosition == 0 && string.Equals(memResult.InjectionRole, "system", StringComparison.OrdinalIgnoreCase))
                {
                    settings.SystemPrompt = string.IsNullOrWhiteSpace(settings.SystemPrompt)
                        ? memResult.CompiledMemoryBlock
                        : $"{settings.SystemPrompt}{Environment.NewLine}{Environment.NewLine}{memResult.CompiledMemoryBlock}";
                }
                else
                {
                    var pos = memResult.InjectionPosition == 0 ? 2 : memResult.InjectionPosition;
                    settings.Injections.Add(new PromptInjection(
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
                    settings.SystemPrompt = string.IsNullOrWhiteSpace(settings.SystemPrompt)
                        ? memResult.SeparateDataBankBlock
                        : $"{settings.SystemPrompt}{Environment.NewLine}{Environment.NewLine}{memResult.SeparateDataBankBlock}";
                }
                else
                {
                    var pos = memResult.DataBankInjectionPosition == 0 ? 2 : memResult.DataBankInjectionPosition;
                    settings.Injections.Add(new PromptInjection(
                        Role: memResult.DataBankInjectionRole,
                        Content: memResult.SeparateDataBankBlock,
                        Position: pos,
                        Depth: memResult.DataBankInjectionDepth,
                        Source: "Data-Bank (отдельно)"));
                }
            }

            // Модульная «Сводка текущей сцены» (Horae + RPG-леджер; 0 токенов если выключено)
            var sceneState = await _db.GetChatSceneStateAsync(chat.Id);
            var memState = await _db.GetChatMemoryStateAsync(chat.Id);
            var memSettings = await _db.GetMemorySettingsAsync();
            var sceneCtx = _sceneEngine.BuildSceneContext(chat, sceneState, memState, memSettings.EnableContinuityGuard, ActivePersonaName);
            if (sceneCtx.HasContent)
            {
                if (sceneCtx.InjectionPosition == 0 &&
                    string.Equals(sceneCtx.InjectionRole, "system", StringComparison.OrdinalIgnoreCase))
                {
                    settings.SystemPrompt = string.IsNullOrWhiteSpace(settings.SystemPrompt)
                        ? sceneCtx.CompiledSceneBlock
                        : $"{settings.SystemPrompt}{Environment.NewLine}{Environment.NewLine}{sceneCtx.CompiledSceneBlock}";
                }
                else
                {
                    var pos = sceneCtx.InjectionPosition == 0 ? 2 : sceneCtx.InjectionPosition;
                    settings.Injections.Add(new PromptInjection(
                        Role: sceneCtx.InjectionRole,
                        Content: sceneCtx.CompiledSceneBlock,
                        Position: pos,
                        Depth: sceneCtx.InjectionDepth,
                        Source: "Сводка сцены и RPG"));
                }
            }

            MemoryWorkspace.ApplyLiveContextResult(memResult);
            return memResult.OptimizedHistory;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Ошибка подсистемы памяти или сцены не должна срывать основной ответ модели.
            return history;
        }
    }

    private async Task RunBackgroundMemoryConsolidationAsync(Chat chat, List<Message> messagesSnapshot)
    {
        try
        {
            var report = await _memoryEngine.ConsolidateIfNeededAsync(
                chat,
                messagesSnapshot,
                Profiles.ToList(),
                BuildActiveProfile(),
                ActivePersonaName,
                force: false);

            var sceneChanged = false;
            if (report.WasExecuted)
            {
                var updatedMemState = await _db.GetChatMemoryStateAsync(chat.Id);
                await _sceneEngine.MirrorMemoryStateToSceneAsync(chat.Id, updatedMemState);
                sceneChanged = true;
            }

            var sceneState = await _db.GetChatSceneStateAsync(chat.Id);
            if (sceneState.Modules.AutoSyncSceneWithChat && sceneState.Modules.IsSceneInjectionEnabled)
            {
                var hasNewForScene = messagesSnapshot.Any(m => m.Role != MessageRole.System && !m.IsHiddenFromContext && m.SequenceNumber > sceneState.LastSyncedSeq);
                if (hasNewForScene && (report.WasExecuted || messagesSnapshot.Count(m => m.SequenceNumber > sceneState.LastSyncedSeq) >= 4))
                {
                    await _sceneEngine.SyncSceneFromChatAsync(
                        chat,
                        sceneState,
                        messagesSnapshot,
                        Profiles.ToList(),
                        BuildActiveProfile(),
                        ActivePersonaName,
                        force: false);
                    sceneChanged = true;
                }
            }

            if ((report.WasExecuted || sceneChanged) && _currentChat?.Id == chat.Id)
            {
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (_currentChat?.Id == chat.Id)
                    {
                        await MemoryWorkspace.LoadForChatAsync(chat);
                        await SceneWorkspace.LoadForChatAsync(chat);
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Ошибка фоновой консолидации памяти/сцены: {ex}");
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!IsBusy && _currentChat?.Id == chat.Id)
                    StatusMessage = $"Ошибка фоновой памяти: {ex.Message}";
            });
        }
    }

    // --- Per-message управление памятью (Qvink / ReMemory) ---

    [RelayCommand]
    private async Task RememberMessageAsync(Message? message)
    {
        if (message is null || _currentChat is null || IsBusy) return;
        try
        {
            var entry = await _memoryEngine.CreateMemoryFromMessageAsync(
                _currentChat,
                message,
                Profiles.ToList(),
                BuildActiveProfile(),
                ActivePersonaName);

            await MemoryWorkspace.LoadForChatAsync(_currentChat);
            StatusMessage = $"Реплика #{message.SequenceNumber} сохранена в память («{entry.Title}»)";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка сохранения в память: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ToggleExcludeMessageFromMemoryAsync(Message? message)
    {
        if (message is null || _currentChat is null) return;
        message.IsExcludedFromMemory = !message.IsExcludedFromMemory;
        await _db.UpdateMessageMemoryFlagsAsync(message.Id, isExcludedFromMemory: message.IsExcludedFromMemory);
        StatusMessage = message.IsExcludedFromMemory
            ? $"Реплика #{message.SequenceNumber} исключена из саммари и RAG"
            : $"Реплика #{message.SequenceNumber} возвращена в индексацию памяти";
    }

    [RelayCommand]
    private async Task EndSceneAtMessageAsync(Message? message)
    {
        if (message is null || _currentChat is null || IsBusy) return;
        IsBusy = true;
        StatusMessage = "Сжатие завершённой сцены в долгосрочную память...";
        try
        {
            var (memory, hiddenCount) = await _memoryEngine.EndSceneAtMessageAsync(
                _currentChat,
                Messages.ToList(),
                message,
                Profiles.ToList(),
                BuildActiveProfile(),
                ActivePersonaName);

            var memState = await _db.GetChatMemoryStateAsync(_currentChat.Id);
            await _sceneEngine.MirrorMemoryStateToSceneAsync(_currentChat.Id, memState);
            await MemoryWorkspace.LoadForChatAsync(_currentChat);
            await SceneWorkspace.LoadForChatAsync(_currentChat);
            UpdateContextStats();
            StatusMessage = $"Сцена завершена: «{memory.Title}» · скрыто из контекста реплик: {hiddenCount}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка завершения сцены: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UnhideAllMessagesAsync()
    {
        if (_currentChat is null) return;
        var hidden = Messages.Where(m => m.IsHiddenFromContext).ToList();
        await _db.UnhideAllMessagesAsync(_currentChat.Id);
        foreach (var msg in hidden)
            msg.IsHiddenFromContext = false;
        UpdateContextStats();
        StatusMessage = hidden.Count > 0
            ? $"Возвращено скрытых реплик в активный контекст: {hidden.Count}"
            : "В этом чате нет скрытых реплик";
    }

    // --- Roadway: «Режиссёр развилок» (6 вариантов + Impersonate) ---

    [RelayCommand]
    private async Task GenerateRoadwayOptionsAsync()
    {
        if (_currentChat is null || IsRoadwayBusy) return;
        IsRoadwayPanelOpen = true;
        IsRoadwayBusy = true;
        RoadwayStatusLabel = "Генерирую 6 разноплановых развилок сюжета...";
        try
        {
            var sceneState = await _db.GetChatSceneStateAsync(_currentChat.Id);
            var (options, status) = await _wrecAndRoadway.GenerateRoadwayOptionsAsync(
                _currentChat,
                Messages.ToList(),
                sceneState,
                BuildActiveProfile(),
                ActivePersonaName);

            RoadwayOptions.Clear();
            foreach (var opt in options)
                RoadwayOptions.Add(opt);
            RoadwayStatusLabel = status;
        }
        catch (Exception ex)
        {
            RoadwayStatusLabel = $"Ошибка Roadway: {ex.Message}";
        }
        finally
        {
            IsRoadwayBusy = false;
        }
    }

    [RelayCommand]
    private void CloseRoadwayPanel() => IsRoadwayPanelOpen = false;

    [RelayCommand]
    private void InsertRoadwayOption(RoadwayOptionItem? option)
    {
        if (option is null) return;
        InputText = string.IsNullOrWhiteSpace(InputText)
            ? option.ActionText
            : $"{InputText.TrimEnd()}\n{option.ActionText}";
        IsRoadwayPanelOpen = false;
        StatusMessage = $"Вариант #{option.Index} вставлен в поле ввода";
    }

    [RelayCommand]
    private async Task ImpersonateRoadwayOptionAsync(RoadwayOptionItem? option)
    {
        if (option is null || _currentChat is null || IsRoadwayBusy) return;
        IsRoadwayBusy = true;
        RoadwayStatusLabel = $"Разыгрываю вариант #{option.Index} от лица {ActivePersonaName}...";
        try
        {
            var reply = await _wrecAndRoadway.ImpersonateRoadwayOptionAsync(
                _currentChat,
                Messages.ToList(),
                option,
                BuildActiveProfile(),
                ActivePersonaName);

            InputText = reply;
            IsRoadwayPanelOpen = false;
            StatusMessage = $"Реплика от лица «{ActivePersonaName}» сгенерирована в поле ввода";
        }
        catch (Exception ex)
        {
            RoadwayStatusLabel = $"Ошибка Impersonate: {ex.Message}";
        }
        finally
        {
            IsRoadwayBusy = false;
        }
    }
}
