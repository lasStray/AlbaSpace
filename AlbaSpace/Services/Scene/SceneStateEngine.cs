using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

/// <summary>
/// Модульный движок «Сводки текущей сцены» (вдохновлённый Horae + RPG-леджер + Continuity Guard AlbaSpace).
/// Выключенный модуль не тратит НИ ОДНОГО токена в итоговом промпте.
/// Костюмы (Costume Lock) и состояния инжектятся строго для персонажей, присутствующих в сцене.
/// </summary>
public sealed class SceneStateEngine
{
    private static readonly JsonSerializerOptions ParseOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly DatabaseService _db;
    private readonly LlmClientService _llm;

    public SceneStateEngine(DatabaseService db, LlmClientService llm)
    {
        _db = db;
        _llm = llm;
    }

    public SceneContextBuildResult BuildSceneContext(
        Chat chat,
        ChatSceneState state,
        ChatMemoryState? memoryState = null,
        bool enableContinuityGuard = true,
        string userName = "Игрок")
    {
        var warnings = enableContinuityGuard
            ? RunContinuityGuard(state, memoryState)
            : new List<string>();

        if (!state.Modules.IsSceneInjectionEnabled)
        {
            return new SceneContextBuildResult
            {
                InjectionRole = state.Modules.GetEffectiveRole(),
                InjectionPosition = Math.Clamp(state.Modules.InjectionPosition, 0, 3),
                InjectionDepth = Math.Clamp(state.Modules.InjectionDepth, 0, 24),
                ContinuityWarnings = warnings
            };
        }

        var activeModules = new List<string>();
        var sb = new StringBuilder();
        var m = state.Modules;

        // 1. Таймлайн, локация и сводка сцены (0 токенов, если выключено)
        if (m.EnableTimelineTracking)
        {
            var lines = new List<string>();
            var timeMeta = new List<string>();
            if (state.CurrentDayNumber > 0)
                timeMeta.Add($"День {state.CurrentDayNumber}");
            if (!string.IsNullOrWhiteSpace(state.CurrentInWorldDate))
                timeMeta.Add(state.CurrentInWorldDate.Trim());
            if (!string.IsNullOrWhiteSpace(state.CurrentInWorldTime))
                timeMeta.Add(state.CurrentInWorldTime.Trim());

            if (timeMeta.Count > 0)
                lines.Add($"Время: {string.Join(" · ", timeMeta)}");
            if (!string.IsNullOrWhiteSpace(state.CurrentLocation))
                lines.Add($"Локация: {state.CurrentLocation.Trim()}");
            if (!string.IsNullOrWhiteSpace(state.CurrentAtmosphere))
                lines.Add($"Атмосфера/погода: {state.CurrentAtmosphere.Trim()}");
            if (!string.IsNullOrWhiteSpace(state.SceneSummary))
                lines.Add($"Сводка сцены: {state.SceneSummary.Trim()}");

            if (lines.Count > 0)
            {
                activeModules.Add("Таймлайн и Локация");
                sb.AppendLine("[ТАЙМЛАЙН И ЛОКАЦИЯ]");
                foreach (var l in lines) sb.AppendLine(l);
                sb.AppendLine();
            }
        }

        // 2. Персонажи и Costume Lock — инжектим ТОЛЬКО присутствующих в сцене (экономия токенов Horae)
        if (m.EnableCostumeAndStateLock)
        {
            var presentChars = state.Characters
                .Where(c => c.IsPresent && !string.IsNullOrWhiteSpace(c.Name))
                .ToList();
            if (presentChars.Count > 0)
            {
                activeModules.Add("Персонажи и Одежда");
                sb.AppendLine("[ПРИСУТСТВУЮЩИЕ ПЕРСОНАЖИ / COSTUME LOCK]");
                foreach (var ch in presentChars)
                {
                    var parts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(ch.Costume)) parts.Add($"одежда: {ch.Costume.Trim()}");
                    if (!string.IsNullOrWhiteSpace(ch.PhysicalState)) parts.Add($"состояние: {ch.PhysicalState.Trim()}");
                    if (!string.IsNullOrWhiteSpace(ch.Mood)) parts.Add($"настроение: {ch.Mood.Trim()}");
                    if (!string.IsNullOrWhiteSpace(ch.Notes)) parts.Add(ch.Notes.Trim());
                    sb.AppendLine(parts.Count > 0
                        ? $"- {ch.Name.Trim()}: {string.Join("; ", parts)}"
                        : $"- {ch.Name.Trim()} (в сцене)");
                }
                sb.AppendLine();
            }
        }

        // 3. NPC и Репутация фракций
        if (m.EnableNpcAndReputation)
        {
            var presentNpcs = state.Npcs.Where(n => n.IsPresent && !string.IsNullOrWhiteSpace(n.Name)).ToList();
            var reps = state.Reputations.Where(r => !string.IsNullOrWhiteSpace(r.Faction)).ToList();
            if (presentNpcs.Count > 0 || reps.Count > 0)
            {
                activeModules.Add("NPC и Репутация");
                if (presentNpcs.Count > 0)
                {
                    sb.AppendLine("[ПРИСУТСТВУЮЩИЕ NPC]");
                    foreach (var npc in presentNpcs)
                    {
                        var meta = new List<string> { $"отношение {npc.AffectionLabel}" };
                        if (!string.IsNullOrWhiteSpace(npc.Status)) meta.Add(npc.Status.Trim());
                        if (!string.IsNullOrWhiteSpace(npc.Faction)) meta.Add($"фракция: {npc.Faction.Trim()}");
                        if (!string.IsNullOrWhiteSpace(npc.Appearance)) meta.Add(npc.Appearance.Trim());
                        if (!string.IsNullOrWhiteSpace(npc.Personality)) meta.Add(npc.Personality.Trim());
                        sb.AppendLine($"- {npc.Name.Trim()} ({string.Join(", ", meta)})");
                    }
                    sb.AppendLine();
                }

                if (reps.Count > 0)
                {
                    sb.AppendLine("[РЕПУТАЦИЯ У ФРАКЦИЙ]");
                    foreach (var rep in reps)
                    {
                        var note = string.IsNullOrWhiteSpace(rep.Notes) ? "" : $" — {rep.Notes.Trim()}";
                        sb.AppendLine($"- {rep.Faction.Trim()}: {rep.ValueLabel} ({rep.Rank}){note}");
                    }
                    sb.AppendLine();
                }
            }
        }

        // 4. Инвентарь (3 уровня важности Horae: item / item! / item!!)
        if (m.EnableInventoryTracking)
        {
            var activeItems = state.Inventory
                .Where(i => !i.IsConsumedOrLost && !string.IsNullOrWhiteSpace(i.Name) && i.Quantity > 0)
                .OrderByDescending(i => i.Importance)
                .ThenBy(i => i.Name)
                .ToList();
            if (activeItems.Count > 0)
            {
                activeModules.Add("Инвентарь");
                sb.AppendLine("[ИНВЕНТАРЬ И КЛЮЧЕВЫЕ ПРЕДМЕТЫ]");
                foreach (var item in activeItems)
                {
                    var qty = item.Quantity > 1 ? $" x{item.Quantity}" : "";
                    var meta = new List<string>();
                    if (!string.IsNullOrWhiteSpace(item.Owner)) meta.Add($"владелец: {item.Owner.Trim()}");
                    if (!string.IsNullOrWhiteSpace(item.Location)) meta.Add($"где: {item.Location.Trim()}");
                    if (!string.IsNullOrWhiteSpace(item.Description)) meta.Add(item.Description.Trim());
                    sb.AppendLine(meta.Count > 0
                        ? $"- {item.Name.Trim()}{item.ImportanceTag}{qty} ({string.Join("; ", meta)})"
                        : $"- {item.Name.Trim()}{item.ImportanceTag}{qty}");
                }
                sb.AppendLine();
            }
        }

        // 5. Деньги / Кошельки
        if (m.EnableCurrencyTracking)
        {
            var wallets = state.Currencies.Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToList();
            if (wallets.Count > 0)
            {
                activeModules.Add("Деньги");
                sb.AppendLine("[ФИНАНСЫ И КОШЕЛЬКИ]");
                sb.AppendLine(string.Join(" | ", wallets.Select(w => $"{w.Name.Trim()}: {w.FormattedAmount}")));
                sb.AppendLine();
            }
        }

        // 6. RPG-механики (HP / MP / Выносливость / Уровень / Характеристики / Статусы)
        if (m.EnableRpgMechanics)
        {
            activeModules.Add("RPG-характеристики");
            var r = state.RpgStats;
            sb.AppendLine("[RPG-СТАТУС]");
            sb.AppendLine($"Уровень {r.Level} (XP {r.Experience}/{r.ExperienceToNext}) · HP {r.Hp}/{r.MaxHp} · MP {r.Mp}/{r.MaxMp} · Выносливость {r.Stamina}/{r.MaxStamina}");
            sb.AppendLine($"Атрибуты: СИЛ {r.Strength}, ЛОВ {r.Agility}, ИНТ {r.Intelligence}, ХАР {r.Charisma}, УДЧ {r.Luck}");
            if (!string.IsNullOrWhiteSpace(r.StatusEffects))
                sb.AppendLine($"Активные эффекты/состояния: {r.StatusEffects.Trim()}");
            if (!string.IsNullOrWhiteSpace(r.CustomAttributes))
                sb.AppendLine($"Доп. параметры: {r.CustomAttributes.Trim()}");
            sb.AppendLine();
        }

        // 7. Навыки и умения
        if (m.EnableSkillsTracking)
        {
            var skills = state.Skills.Where(s => !string.IsNullOrWhiteSpace(s.Name)).ToList();
            if (skills.Count > 0)
            {
                activeModules.Add("Навыки");
                sb.AppendLine("[НАВЫКИ И УМЕНИЯ]");
                foreach (var sk in skills)
                {
                    var desc = string.IsNullOrWhiteSpace(sk.Description) ? "" : $" — {sk.Description.Trim()}";
                    sb.AppendLine($"- {sk.Name.Trim()} [{sk.Level}] ({sk.Category}){desc}");
                }
                sb.AppendLine();
            }
        }

        // 8. Активные квесты, обещания и сюжетные крючки (Chekhov's Guns)
        if (m.EnableAgendaAndQuests)
        {
            var activeAgenda = state.Agenda.Where(a => !a.IsCompleted && !string.IsNullOrWhiteSpace(a.Title)).ToList();
            if (activeAgenda.Count > 0)
            {
                activeModules.Add("Квесты и Крючки");
                sb.AppendLine("[АКТИВНЫЕ КВЕСТЫ, ОБЕЩАНИЯ И СЮЖЕТНЫЕ КРЮЧКИ]");
                foreach (var ag in activeAgenda)
                {
                    var due = string.IsNullOrWhiteSpace(ag.DueHint) ? "" : $" (срок: {ag.DueHint.Trim()})";
                    sb.AppendLine($"- [{ag.Category}] {ag.Title.Trim()}{due}");
                }
                sb.AppendLine();
            }
        }

        var rawBody = sb.ToString().Trim();
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return new SceneContextBuildResult
            {
                InjectionRole = m.GetEffectiveRole(),
                InjectionPosition = Math.Clamp(m.InjectionPosition, 0, 3),
                InjectionDepth = Math.Clamp(m.InjectionDepth, 0, 24),
                ActiveModuleNames = activeModules,
                ContinuityWarnings = warnings
            };
        }

        var charLabel = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();
        var userLabel = string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim();
        var wrapper = m.GetEffectiveWrapperTemplate();
        var compiled = wrapper.Contains("{{scene_body}}", StringComparison.OrdinalIgnoreCase)
            ? wrapper.Replace("{{scene_body}}", rawBody, StringComparison.OrdinalIgnoreCase)
            : $"{wrapper}\n\n{rawBody}";
        compiled = compiled
            .Replace("{{char}}", charLabel, StringComparison.OrdinalIgnoreCase)
            .Replace("{{user}}", userLabel, StringComparison.OrdinalIgnoreCase)
            .Trim();

        return new SceneContextBuildResult
        {
            CompiledSceneBlock = compiled,
            InjectionRole = m.GetEffectiveRole(),
            InjectionPosition = Math.Clamp(m.InjectionPosition, 0, 3),
            InjectionDepth = Math.Clamp(m.InjectionDepth, 0, 24),
            EstimatedTokens = (int)Math.Ceiling(compiled.Length / 3.5),
            ActiveModuleNames = activeModules,
            ContinuityWarnings = warnings
        };
    }

    /// <summary>
    /// Continuity Guard (авторская фишка AlbaSpace): обнаруживает логические противоречия
    /// между модулями сцены, RPG-статусом и Блоком Памяти до отправки запроса в модель.
    /// </summary>
    public static List<string> RunContinuityGuard(ChatSceneState state, ChatMemoryState? memoryState)
    {
        var warnings = new List<string>();

        // 1. Мёртвый / пропавший NPC отмечен как присутствующий в сцене
        foreach (var npc in state.Npcs.Where(n => n.IsPresent))
        {
            var st = (npc.Status ?? string.Empty).ToLowerInvariant();
            if (st.Contains("мёртв") || st.Contains("мертв") || st.Contains("погиб") || st.Contains("dead"))
                warnings.Add($"Противоречие NPC: «{npc.Name}» имеет статус «{npc.Status}», но отмечен как присутствующий в сцене.");
        }

        // 2. RPG HP <= 0 без эффекта ранения/потери сознания
        if (state.Modules.EnableRpgMechanics && state.RpgStats.Hp <= 0)
        {
            var eff = (state.RpgStats.StatusEffects ?? string.Empty).ToLowerInvariant();
            if (!eff.Contains("сознан") && !eff.Contains("крит") && !eff.Contains("смерт") && !eff.Contains("поверж"))
                warnings.Add("RPG-проверка: HP равен 0, но в статусах не указана потеря сознания или критическое ранение.");
        }

        // 3. Рассинхрон локации между Сводкой сцены и Блоком Памяти
        if (memoryState is not null
            && !string.IsNullOrWhiteSpace(state.CurrentLocation)
            && !string.IsNullOrWhiteSpace(memoryState.CurrentLocation)
            && !string.Equals(state.CurrentLocation.Trim(), memoryState.CurrentLocation.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"Расхождение локации: в Сводке сцены «{state.CurrentLocation}», а в Блоке Памяти «{memoryState.CurrentLocation}». Нажмите «Сохранить» для синхронизации.");
        }

        // 4. Включён Costume Lock, но у присутствующего персонажа не заполнена одежда
        if (state.Modules.EnableCostumeAndStateLock)
        {
            var noCostume = state.Characters.Where(c => c.IsPresent && !string.IsNullOrWhiteSpace(c.Name) && string.IsNullOrWhiteSpace(c.Costume)).ToList();
            if (noCostume.Count > 0)
                warnings.Add($"Costume Lock: у присутствующих ({string.Join(", ", noCostume.Select(c => c.Name))}) не задана текущая одежда — модель может начать её менять.");
        }

        // 5. Много открытых сюжетных крючков / обещаний
        var openHooks = state.Agenda.Count(a => !a.IsCompleted);
        if (state.Modules.EnableAgendaAndQuests && openHooks >= 6)
            warnings.Add($"Сюжетные крючки: накопилось {openHooks} незакрытых квестов/обещаний — проверьте, какие уже выполнены.");

        return warnings;
    }

    /// <summary>
    /// Change-Driven синхронизация «Сводки текущей сцены» из последних реплик чата
    /// с двусторонним зеркалированием в ChatMemoryState (чтобы Блок Памяти и Сводка сцены всегда были едины).
    /// </summary>
    public async Task<(bool UsedApi, string StatusMessage)> SyncSceneFromChatAsync(
        Chat chat,
        ChatSceneState state,
        IReadOnlyList<Message> allMessages,
        IReadOnlyList<ConnectionProfile> profiles,
        ConnectionProfile? activeProfile,
        string userName,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        var dialog = allMessages
            .Where(m => m.Role != MessageRole.System && !m.IsHiddenFromContext && !string.IsNullOrWhiteSpace(m.Content))
            .OrderBy(m => m.SequenceNumber)
            .ToList();

        if (dialog.Count == 0)
            return (false, "В чате пока нет сообщений для анализа сцены.");

        var recent = force
            ? dialog.TakeLast(10).ToList()
            : dialog.Where(m => m.SequenceNumber > state.LastSyncedSeq).TakeLast(10).ToList();

        if (recent.Count == 0)
            return (false, "Новых реплик с момента последней синхронизации нет.");

        var memSettings = await _db.GetMemorySettingsAsync();
        var syncProfile = HumanMemoryEngine.ResolveSummarizerProfile(memSettings, profiles, activeProfile) ?? activeProfile;
        var charLabel = string.IsNullOrWhiteSpace(chat.CharacterName) ? "Персонаж" : chat.CharacterName.Trim();
        var userLabel = string.IsNullOrWhiteSpace(userName) ? "Игрок" : userName.Trim();

        var usedApi = false;
        string? apiError = null;
        if (syncProfile is not null && !string.IsNullOrWhiteSpace(syncProfile.BaseUrl) && memSettings.SummarizerMode != SummarizerProviderMode.ProgrammaticOnly)
        {
            try
            {
                var userPrompt = BuildSyncUserPrompt(state, recent, charLabel, userLabel);
                var modelOverride = string.IsNullOrWhiteSpace(memSettings.SummarizerModelOverride)
                    ? null
                    : memSettings.SummarizerModelOverride.Trim();

                var raw = await _llm.SendRawCompletionAsync(
                    syncProfile,
                    state.Modules.GetEffectiveSyncSystemPrompt(),
                    userPrompt,
                    temperature: 0.2,
                    maxTokens: 1100,
                    modelOverride: modelOverride,
                    cancellationToken: cancellationToken);

                var json = MemorySummarizerService.ExtractJsonObject(raw);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var dto = JsonSerializer.Deserialize<SceneSyncDto>(json, ParseOptions);
                    if (dto is not null)
                    {
                        ApplyDeltaDto(state, dto);
                        usedApi = true;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                apiError = ex.Message;
                // Плавный фолбэк на локальный экстрактор
            }
        }

        if (!usedApi)
        {
            ApplyOfflineHeuristicSync(state, recent, charLabel, userLabel);
        }

        state.LastSyncedSeq = recent[^1].SequenceNumber;
        state.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChatSceneStateAsync(state);
        await MirrorSceneToMemoryStateAsync(chat.Id, state);

        var errorNote = !usedApi && !string.IsNullOrWhiteSpace(apiError) ? $" (ошибка API: {apiError})" : "";
        return (usedApi, usedApi
            ? $"Сводка сцены обновлена через AI (по реплику #{state.LastSyncedSeq})."
            : $"Сводка сцены обновлена локально (по реплику #{state.LastSyncedSeq}){errorNote}.");
    }

    /// <summary>Синхронизирует ключевые поля сцены (локация, присутствующие, атмосфера, сводка, открытые цели) в ChatMemoryState.</summary>
    public async Task MirrorSceneToMemoryStateAsync(int chatId, ChatSceneState scene)
    {
        var memState = await _db.GetChatMemoryStateAsync(chatId);
        if (!string.IsNullOrWhiteSpace(scene.CurrentLocation))
            memState.CurrentLocation = scene.CurrentLocation.Trim();
        if (!string.IsNullOrWhiteSpace(scene.CurrentAtmosphere))
            memState.ActiveMood = scene.CurrentAtmosphere.Trim();
        if (!string.IsNullOrWhiteSpace(scene.SceneSummary))
            memState.ActiveSceneSummary = scene.SceneSummary.Trim();

        var presentNames = scene.Characters.Where(c => c.IsPresent && !string.IsNullOrWhiteSpace(c.Name)).Select(c => c.Name.Trim())
            .Concat(scene.Npcs.Where(n => n.IsPresent && !string.IsNullOrWhiteSpace(n.Name)).Select(n => n.Name.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (presentNames.Count > 0)
            memState.PresentCharacters = string.Join(", ", presentNames);

        var openAgenda = scene.Agenda.Where(a => !a.IsCompleted && !string.IsNullOrWhiteSpace(a.Title)).Select(a => a.Title.Trim()).ToList();
        if (openAgenda.Count > 0)
            memState.OpenThreads = string.Join("; ", openAgenda.Take(5));

        await _db.SaveChatMemoryStateAsync(memState);
    }

    /// <summary>Синхронизирует поля из ChatMemoryState обратно в ChatSceneState, если сцена была обновлена через Блок Памяти.</summary>
    public async Task MirrorMemoryStateToSceneAsync(int chatId, ChatMemoryState memState)
    {
        var scene = await _db.GetChatSceneStateAsync(chatId);
        var changed = false;
        if (!string.IsNullOrWhiteSpace(memState.CurrentLocation) && !string.Equals(scene.CurrentLocation, memState.CurrentLocation, StringComparison.Ordinal))
        {
            scene.CurrentLocation = memState.CurrentLocation.Trim();
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(memState.ActiveMood) && !string.Equals(scene.CurrentAtmosphere, memState.ActiveMood, StringComparison.Ordinal))
        {
            scene.CurrentAtmosphere = memState.ActiveMood.Trim();
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(memState.ActiveSceneSummary) && !string.Equals(scene.SceneSummary, memState.ActiveSceneSummary, StringComparison.Ordinal))
        {
            scene.SceneSummary = memState.ActiveSceneSummary.Trim();
            changed = true;
        }
        if (changed)
            await _db.SaveChatSceneStateAsync(scene);
    }

    private static string BuildSyncUserPrompt(ChatSceneState state, IReadOnlyList<Message> recent, string charLabel, string userLabel)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Персонаж: {charLabel}; Пользователь: {userLabel}.");
        sb.AppendLine($"Активные модули: Таймлайн={state.Modules.EnableTimelineTracking}, Одежда={state.Modules.EnableCostumeAndStateLock}, NPC/Репутация={state.Modules.EnableNpcAndReputation}, Инвентарь={state.Modules.EnableInventoryTracking}, Деньги={state.Modules.EnableCurrencyTracking}, RPG={state.Modules.EnableRpgMechanics}, Навыки={state.Modules.EnableSkillsTracking}, Квесты={state.Modules.EnableAgendaAndQuests}.");
        sb.AppendLine($"Текущее состояние: День {state.CurrentDayNumber}, Дата={state.CurrentInWorldDate}, Время={state.CurrentInWorldTime}, Локация={state.CurrentLocation}, Атмосфера={state.CurrentAtmosphere}");
        if (state.Characters.Count > 0)
            sb.AppendLine("Персонажи: " + string.Join("; ", state.Characters.Select(c => $"{c.Name} (в сцене={c.IsPresent}, одежда={c.Costume}, состояние={c.PhysicalState})")));
        if (state.Inventory.Count > 0)
            sb.AppendLine("Инвентарь: " + string.Join(", ", state.Inventory.Where(i => !i.IsConsumedOrLost).Select(i => $"{i.Name} x{i.Quantity}")));
        if (state.Currencies.Count > 0)
            sb.AppendLine("Кошельки: " + string.Join(", ", state.Currencies.Select(c => $"{c.Name}: {c.Amount}")));
        if (state.Agenda.Any(a => !a.IsCompleted))
            sb.AppendLine("Активные квесты/крючки: " + string.Join("; ", state.Agenda.Where(a => !a.IsCompleted).Select(a => a.Title)));

        sb.AppendLine();
        sb.AppendLine("Новые реплики чата:");
        foreach (var msg in recent)
        {
            var speaker = msg.IsUser ? userLabel : charLabel;
            var body = msg.Content.Length > 1000 ? msg.Content[..1000] + "…" : msg.Content;
            sb.AppendLine($"[#{msg.SequenceNumber}] {speaker}: {body}");
        }
        return sb.ToString();
    }

    private static void ApplyDeltaDto(ChatSceneState state, SceneSyncDto dto)
    {
        if (!string.IsNullOrWhiteSpace(dto.InWorldDate)) state.CurrentInWorldDate = dto.InWorldDate.Trim();
        if (!string.IsNullOrWhiteSpace(dto.InWorldTime)) state.CurrentInWorldTime = dto.InWorldTime.Trim();
        if (dto.DayDelta > 0) state.CurrentDayNumber = Math.Max(1, state.CurrentDayNumber + dto.DayDelta);
        if (!string.IsNullOrWhiteSpace(dto.Location)) state.CurrentLocation = dto.Location.Trim();
        if (!string.IsNullOrWhiteSpace(dto.Atmosphere)) state.CurrentAtmosphere = dto.Atmosphere.Trim();
        if (!string.IsNullOrWhiteSpace(dto.SceneSummary)) state.SceneSummary = dto.SceneSummary.Trim();

        if (dto.Characters is { Count: > 0 })
        {
            foreach (var ch in dto.Characters.Where(c => !string.IsNullOrWhiteSpace(c.Name)))
            {
                var existing = state.Characters.FirstOrDefault(x => string.Equals(x.Name.Trim(), ch.Name!.Trim(), StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    state.Characters.Add(new SceneCharacterState
                    {
                        Name = ch.Name!.Trim(),
                        IsPresent = ch.IsPresent ?? true,
                        Costume = ch.Costume?.Trim() ?? string.Empty,
                        PhysicalState = string.IsNullOrWhiteSpace(ch.PhysicalState) ? "В норме" : ch.PhysicalState.Trim(),
                        Mood = ch.Mood?.Trim() ?? string.Empty
                    });
                }
                else
                {
                    if (ch.IsPresent.HasValue) existing.IsPresent = ch.IsPresent.Value;
                    if (!string.IsNullOrWhiteSpace(ch.Costume)) existing.Costume = ch.Costume.Trim();
                    if (!string.IsNullOrWhiteSpace(ch.PhysicalState)) existing.PhysicalState = ch.PhysicalState.Trim();
                    if (!string.IsNullOrWhiteSpace(ch.Mood)) existing.Mood = ch.Mood.Trim();
                }
            }
        }

        if (dto.Npcs is { Count: > 0 })
        {
            foreach (var n in dto.Npcs.Where(x => !string.IsNullOrWhiteSpace(x.Name)))
            {
                var existing = state.Npcs.FirstOrDefault(x => string.Equals(x.Name.Trim(), n.Name!.Trim(), StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    state.Npcs.Add(new SceneNpcRecord
                    {
                        Name = n.Name!.Trim(),
                        Appearance = n.Appearance?.Trim() ?? string.Empty,
                        Personality = n.Personality?.Trim() ?? string.Empty,
                        Faction = n.Faction?.Trim() ?? string.Empty,
                        Affection = n.Affection ?? 0,
                        Status = string.IsNullOrWhiteSpace(n.Status) ? "Жив" : n.Status.Trim(),
                        IsPresent = n.IsPresent ?? true,
                        Notes = n.Notes?.Trim() ?? string.Empty
                    });
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(n.Appearance)) existing.Appearance = n.Appearance.Trim();
                    if (!string.IsNullOrWhiteSpace(n.Personality)) existing.Personality = n.Personality.Trim();
                    if (!string.IsNullOrWhiteSpace(n.Faction)) existing.Faction = n.Faction.Trim();
                    if (n.Affection.HasValue) existing.Affection = n.Affection.Value;
                    if (!string.IsNullOrWhiteSpace(n.Status)) existing.Status = n.Status.Trim();
                    if (n.IsPresent.HasValue) existing.IsPresent = n.IsPresent.Value;
                    if (!string.IsNullOrWhiteSpace(n.Notes)) existing.Notes = n.Notes.Trim();
                }
            }
        }

        if (dto.Reputations is { Count: > 0 })
        {
            foreach (var r in dto.Reputations.Where(x => !string.IsNullOrWhiteSpace(x.Faction)))
            {
                var existing = state.Reputations.FirstOrDefault(x => string.Equals(x.Faction.Trim(), r.Faction!.Trim(), StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    state.Reputations.Add(new SceneFactionReputation
                    {
                        Faction = r.Faction!.Trim(),
                        Value = r.Value ?? 0,
                        Rank = string.IsNullOrWhiteSpace(r.Rank) ? "Нейтрально" : r.Rank.Trim(),
                        Notes = r.Notes?.Trim() ?? string.Empty
                    });
                }
                else
                {
                    if (r.Value.HasValue) existing.Value = r.Value.Value;
                    if (!string.IsNullOrWhiteSpace(r.Rank)) existing.Rank = r.Rank.Trim();
                    if (!string.IsNullOrWhiteSpace(r.Notes)) existing.Notes = r.Notes.Trim();
                }
            }
        }

        if (dto.ItemsUpsert is { Count: > 0 })
        {
            foreach (var item in dto.ItemsUpsert.Where(x => !string.IsNullOrWhiteSpace(x.Name)))
            {
                var existing = state.Inventory.FirstOrDefault(x => string.Equals(x.Name.Trim(), item.Name!.Trim(), StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    state.Inventory.Add(new SceneInventoryItem
                    {
                        Name = item.Name!.Trim(),
                        Quantity = Math.Max(1, item.Quantity ?? 1),
                        Importance = Math.Clamp(item.Importance ?? 0, 0, 2),
                        Owner = item.Owner?.Trim() ?? string.Empty,
                        Location = item.Location?.Trim() ?? string.Empty,
                        Description = item.Description?.Trim() ?? string.Empty,
                        IsConsumedOrLost = false
                    });
                }
                else
                {
                    if (item.Quantity.HasValue) existing.Quantity = Math.Max(0, item.Quantity.Value);
                    if (item.Importance.HasValue) existing.Importance = Math.Clamp(item.Importance.Value, 0, 2);
                    if (!string.IsNullOrWhiteSpace(item.Owner)) existing.Owner = item.Owner.Trim();
                    if (!string.IsNullOrWhiteSpace(item.Location)) existing.Location = item.Location.Trim();
                    if (!string.IsNullOrWhiteSpace(item.Description)) existing.Description = item.Description.Trim();
                    existing.IsConsumedOrLost = existing.Quantity <= 0;
                }
            }
        }

        if (dto.ItemsRemove is { Count: > 0 })
        {
            foreach (var rem in dto.ItemsRemove.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                var found = state.Inventory.FirstOrDefault(x => x.Name.Contains(rem.Trim(), StringComparison.OrdinalIgnoreCase));
                if (found is not null)
                    found.IsConsumedOrLost = true;
            }
        }

        if (dto.CurrenciesDelta is { Count: > 0 })
        {
            foreach (var cd in dto.CurrenciesDelta.Where(x => !string.IsNullOrWhiteSpace(x.Name)))
            {
                var existing = state.Currencies.FirstOrDefault(x => string.Equals(x.Name.Trim(), cd.Name!.Trim(), StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    state.Currencies.Add(new SceneCurrencyWallet
                    {
                        Name = cd.Name!.Trim(),
                        Amount = Math.Max(0, cd.Delta),
                        Notes = cd.Reason?.Trim() ?? string.Empty
                    });
                }
                else
                {
                    existing.Amount = Math.Max(0, existing.Amount + cd.Delta);
                    if (!string.IsNullOrWhiteSpace(cd.Reason)) existing.Notes = cd.Reason.Trim();
                }
            }
        }

        if (dto.RpgDelta is not null)
        {
            var r = state.RpgStats;
            r.Hp = Math.Clamp(r.Hp + dto.RpgDelta.HpDelta, 0, Math.Max(1, r.MaxHp));
            r.Mp = Math.Clamp(r.Mp + dto.RpgDelta.MpDelta, 0, Math.Max(0, r.MaxMp));
            r.Stamina = Math.Clamp(r.Stamina + dto.RpgDelta.StaminaDelta, 0, Math.Max(0, r.MaxStamina));
            if (dto.RpgDelta.ExpDelta > 0)
            {
                r.Experience += dto.RpgDelta.ExpDelta;
                while (r.Experience >= Math.Max(10, r.ExperienceToNext))
                {
                    r.Experience -= Math.Max(10, r.ExperienceToNext);
                    r.Level++;
                    r.ExperienceToNext = (int)(r.ExperienceToNext * 1.4);
                }
            }
            if (!string.IsNullOrWhiteSpace(dto.RpgDelta.StatusEffects))
                r.StatusEffects = dto.RpgDelta.StatusEffects.Trim();
        }

        if (dto.SkillsUpsert is { Count: > 0 })
        {
            foreach (var sk in dto.SkillsUpsert.Where(x => !string.IsNullOrWhiteSpace(x.Name)))
            {
                var existing = state.Skills.FirstOrDefault(x => string.Equals(x.Name.Trim(), sk.Name!.Trim(), StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    state.Skills.Add(new SceneSkillEntry
                    {
                        Name = sk.Name!.Trim(),
                        Level = string.IsNullOrWhiteSpace(sk.Level) ? "Ур. 1" : sk.Level.Trim(),
                        Category = string.IsNullOrWhiteSpace(sk.Category) ? "Общее" : sk.Category.Trim(),
                        Description = sk.Description?.Trim() ?? string.Empty
                    });
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(sk.Level)) existing.Level = sk.Level.Trim();
                    if (!string.IsNullOrWhiteSpace(sk.Category)) existing.Category = sk.Category.Trim();
                    if (!string.IsNullOrWhiteSpace(sk.Description)) existing.Description = sk.Description.Trim();
                }
            }
        }

        if (dto.AgendaAdd is { Count: > 0 })
        {
            foreach (var ag in dto.AgendaAdd.Where(x => !string.IsNullOrWhiteSpace(x.Title)))
            {
                if (!state.Agenda.Any(a => a.Title.Contains(ag.Title!.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    state.Agenda.Add(new SceneAgendaItem
                    {
                        Title = ag.Title!.Trim(),
                        Category = string.IsNullOrWhiteSpace(ag.Category) ? "Квест" : ag.Category.Trim(),
                        DueHint = ag.DueHint?.Trim() ?? string.Empty
                    });
                }
            }
        }

        if (dto.AgendaComplete is { Count: > 0 })
        {
            foreach (var done in dto.AgendaComplete.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                var target = state.Agenda.FirstOrDefault(a => !a.IsCompleted && a.Title.Contains(done.Trim(), StringComparison.OrdinalIgnoreCase));
                if (target is not null)
                    target.IsCompleted = true;
            }
        }
    }

    private static void ApplyOfflineHeuristicSync(ChatSceneState state, IReadOnlyList<Message> recent, string charLabel, string userLabel)
    {
        var draft = ProgrammaticTextCompressor.BuildOfflineConsolidation(recent, charLabel, userLabel, state.CurrentLocation);
        if (!string.IsNullOrWhiteSpace(draft.LocationTo))
            state.CurrentLocation = draft.LocationTo;
        if (!string.IsNullOrWhiteSpace(draft.ShortSummary))
            state.SceneSummary = draft.ShortSummary;

        // Гарантируем, что основные герои присутствуют в списке персонажей сцены
        if (!state.Characters.Any(c => string.Equals(c.Name, charLabel, StringComparison.OrdinalIgnoreCase)))
            state.Characters.Add(new SceneCharacterState { Name = charLabel, IsPresent = true });
        if (!state.Characters.Any(c => string.Equals(c.Name, userLabel, StringComparison.OrdinalIgnoreCase)))
            state.Characters.Add(new SceneCharacterState { Name = userLabel, IsPresent = true });
    }

    private sealed class SceneSyncDto
    {
        [JsonPropertyName("in_world_date")] public string? InWorldDate { get; set; }
        [JsonPropertyName("in_world_time")] public string? InWorldTime { get; set; }
        [JsonPropertyName("day_delta")] public int DayDelta { get; set; }
        [JsonPropertyName("location")] public string? Location { get; set; }
        [JsonPropertyName("atmosphere")] public string? Atmosphere { get; set; }
        [JsonPropertyName("scene_summary")] public string? SceneSummary { get; set; }
        [JsonPropertyName("characters")] public List<CharDto>? Characters { get; set; }
        [JsonPropertyName("npcs")] public List<NpcDto>? Npcs { get; set; }
        [JsonPropertyName("reputations")] public List<RepDto>? Reputations { get; set; }
        [JsonPropertyName("items_upsert")] public List<ItemDto>? ItemsUpsert { get; set; }
        [JsonPropertyName("items_remove")] public List<string>? ItemsRemove { get; set; }
        [JsonPropertyName("currencies_delta")] public List<CurrencyDeltaDto>? CurrenciesDelta { get; set; }
        [JsonPropertyName("rpg_delta")] public RpgDeltaDto? RpgDelta { get; set; }
        [JsonPropertyName("skills_upsert")] public List<SkillDto>? SkillsUpsert { get; set; }
        [JsonPropertyName("agenda_add")] public List<AgendaDto>? AgendaAdd { get; set; }
        [JsonPropertyName("agenda_complete")] public List<string>? AgendaComplete { get; set; }
    }

    private sealed class CharDto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("is_present")] public bool? IsPresent { get; set; }
        [JsonPropertyName("costume")] public string? Costume { get; set; }
        [JsonPropertyName("physical_state")] public string? PhysicalState { get; set; }
        [JsonPropertyName("mood")] public string? Mood { get; set; }
    }

    private sealed class NpcDto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("appearance")] public string? Appearance { get; set; }
        [JsonPropertyName("personality")] public string? Personality { get; set; }
        [JsonPropertyName("faction")] public string? Faction { get; set; }
        [JsonPropertyName("affection")] public int? Affection { get; set; }
        [JsonPropertyName("status")] public string? Status { get; set; }
        [JsonPropertyName("is_present")] public bool? IsPresent { get; set; }
        [JsonPropertyName("notes")] public string? Notes { get; set; }
    }

    private sealed class RepDto
    {
        [JsonPropertyName("faction")] public string? Faction { get; set; }
        [JsonPropertyName("value")] public int? Value { get; set; }
        [JsonPropertyName("rank")] public string? Rank { get; set; }
        [JsonPropertyName("notes")] public string? Notes { get; set; }
    }

    private sealed class ItemDto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("quantity")] public int? Quantity { get; set; }
        [JsonPropertyName("importance")] public int? Importance { get; set; }
        [JsonPropertyName("owner")] public string? Owner { get; set; }
        [JsonPropertyName("location")] public string? Location { get; set; }
        [JsonPropertyName("description")] public string? Description { get; set; }
    }

    private sealed class CurrencyDeltaDto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("delta")] public decimal Delta { get; set; }
        [JsonPropertyName("reason")] public string? Reason { get; set; }
    }

    private sealed class RpgDeltaDto
    {
        [JsonPropertyName("hp_delta")] public int HpDelta { get; set; }
        [JsonPropertyName("mp_delta")] public int MpDelta { get; set; }
        [JsonPropertyName("stamina_delta")] public int StaminaDelta { get; set; }
        [JsonPropertyName("exp_delta")] public int ExpDelta { get; set; }
        [JsonPropertyName("status_effects")] public string? StatusEffects { get; set; }
    }

    private sealed class SkillDto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("level")] public string? Level { get; set; }
        [JsonPropertyName("category")] public string? Category { get; set; }
        [JsonPropertyName("description")] public string? Description { get; set; }
    }

    private sealed class AgendaDto
    {
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("category")] public string? Category { get; set; }
        [JsonPropertyName("due_hint")] public string? DueHint { get; set; }
    }
}
