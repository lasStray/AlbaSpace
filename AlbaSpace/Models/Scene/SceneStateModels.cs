using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.Models;

/// <summary>
/// Модульные переключатели «Сводки текущей сцены» (в стиле Horae + RPG-система).
/// Выключенный модуль занимает 0 токенов в контексте LLM.
/// </summary>
public sealed class SceneModuleSettings
{
    public bool IsSceneInjectionEnabled { get; set; } = true;
    public bool EnableTimelineTracking { get; set; } = true;
    public bool EnableCostumeAndStateLock { get; set; } = true;
    public bool EnableNpcAndReputation { get; set; } = true;
    public bool EnableInventoryTracking { get; set; } = true;
    public bool EnableCurrencyTracking { get; set; } = false;
    public bool EnableRpgMechanics { get; set; } = false;
    public bool EnableSkillsTracking { get; set; } = false;
    public bool EnableAgendaAndQuests { get; set; } = true;
    public bool AutoSyncSceneWithChat { get; set; } = true;

    /// <summary>Роль сообщения при инъекции сводки сцены: system, user или assistant.</summary>
    public string InjectionRole { get; set; } = "system";

    /// <summary>0 = в системный промпт, 1 = на глубину в истории, 2 = перед историей, 3 = в конец истории.</summary>
    public int InjectionPosition { get; set; } = 1;

    /// <summary>Глубина вставки сводки сцены от конца диалога.</summary>
    public int InjectionDepth { get; set; } = 2;

    /// <summary>Редактируемый шаблон обёртки сводки сцены ({{scene_body}}, {{char}}, {{user}}).</summary>
    public string SceneInjectionWrapperTemplate { get; set; } = DefaultSceneInjectionWrapperTemplate;

    /// <summary>Редактируемый Change-Driven + Anti-Paraphrase промпт для AI-синхронизации сцены и RPG-данных.</summary>
    public string SceneSyncSystemPrompt { get; set; } = DefaultSceneSyncSystemPrompt;

    public const string DefaultSceneInjectionWrapperTemplate = """
        <current_scene_state>
        Актуальное состояние текущей сцены и мира (строго соблюдай локацию, время, одежду присутствующих, инвентарь и статусы; не выводи технические теги в ответе):
        {{scene_body}}
        </current_scene_state>
        """;

    public const string DefaultSceneSyncSystemPrompt = """
        Ты — Change-Driven трекер состояния ролевой сцены (вдохновлённый Horae и RPG-леджером).
        Проанализируй новые реплики (УЧИТЫВАЯ и действия пользователя, и ответ персонажа — Anti-Paraphrase!) и верни СТРОГО валидный JSON без markdown-обёрток.
        Главный принцип: возвращай ТОЛЬКО то, что реально изменилось или появилось впервые; не выдумывай и не меняй одежду/предметы без причины!
        Формат JSON:
        {
          "in_world_date": "Внутриигровая дата (если известна или изменилась)",
          "in_world_time": "Время суток / часы",
          "day_delta": 0,
          "location": "Многоуровневая локация через · (напр. Таверна·Общий зал)",
          "atmosphere": "Атмосфера и погода/освещение",
          "scene_summary": "Краткая конкретная сводка текущей сцены (2-3 предложения, без абстракций)",
          "characters": [
            { "name": "Имя", "is_present": true, "costume": "Текущая одежда", "physical_state": "Здоровье/травмы/поза", "mood": "Настроение" }
          ],
          "npcs": [
            { "name": "Имя NPC", "appearance": "Внешность", "personality": "Характер", "faction": "Фракция", "affection": 10, "status": "Жив", "is_present": true, "notes": "Заметка" }
          ],
          "reputations": [
            { "faction": "Название фракции", "value": 15, "rank": "Нейтрально/Союзник", "notes": "Причина изменения" }
          ],
          "items_upsert": [
            { "name": "Предмет", "quantity": 1, "importance": 1, "owner": "Владелец", "location": "Где лежит/надет", "description": "Внешность и назначение" }
          ],
          "items_remove": ["Название потраченного или потерянного предмета"],
          "currencies_delta": [
            { "name": "Золото", "delta": -50, "reason": "Оплата карты" }
          ],
          "rpg_delta": {
            "hp_delta": 0,
            "mp_delta": 0,
            "stamina_delta": 0,
            "exp_delta": 0,
            "status_effects": "Текущие баффы/травмы/состояния (если изменились)"
          },
          "skills_upsert": [
            { "name": "Навык", "level": "Ур. 2", "category": "Бой/Социум/Магия/Ремесло", "description": "Описание" }
          ],
          "agenda_add": [
            { "title": "Обещание, квест или сюжетный крючок", "category": "Квест|Обещание|Крючок|Цель", "due_hint": "Срок/условие" }
          ],
          "agenda_complete": ["Фрагмент названия выполненной или закрытой задачи"]
        }
        Уровни importance для предметов: 0 = Обычный, 1 = Важный, 2 = Ключевой (сюжетный).
        Пиши на языке диалога (обычно русский).
        """;

    public string GetEffectiveRole() => InjectionRole?.Trim().ToLowerInvariant() switch
    {
        "user" => "user",
        "assistant" => "assistant",
        _ => "system"
    };

    public string GetEffectiveWrapperTemplate() =>
        string.IsNullOrWhiteSpace(SceneInjectionWrapperTemplate)
            ? DefaultSceneInjectionWrapperTemplate
            : SceneInjectionWrapperTemplate.Trim();

    public string GetEffectiveSyncSystemPrompt() =>
        string.IsNullOrWhiteSpace(SceneSyncSystemPrompt)
            ? DefaultSceneSyncSystemPrompt
            : SceneSyncSystemPrompt.Trim();
}

/// <summary>Персонаж в текущей сцене: блокировка костюма (Costume Lock) и физического состояния.</summary>
public partial class SceneCharacterState : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private bool _isPresent = true;
    [ObservableProperty] private string _costume = string.Empty;
    [ObservableProperty] private string _physicalState = "В норме";
    [ObservableProperty] private string _mood = string.Empty;
    [ObservableProperty] private string _notes = string.Empty;

    [JsonIgnore] public string PresenceLabel => IsPresent ? "В сцене" : "Отсутствует";
    partial void OnIsPresentChanged(bool value) => OnPropertyChanged(nameof(PresenceLabel));
}

/// <summary>Профиль второстепенного персонажа (NPC) и его текущее отношение.</summary>
public partial class SceneNpcRecord : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _appearance = string.Empty;
    [ObservableProperty] private string _personality = string.Empty;
    [ObservableProperty] private string _faction = string.Empty;
    [ObservableProperty] private int _affection;
    [ObservableProperty] private string _status = "Жив";
    [ObservableProperty] private bool _isPresent;
    [ObservableProperty] private string _notes = string.Empty;

    [JsonIgnore] public string AffectionLabel => Affection > 0 ? $"+{Affection}" : Affection.ToString();
    partial void OnAffectionChanged(int value) => OnPropertyChanged(nameof(AffectionLabel));
}

/// <summary>Репутация игрока/группы у фракции или организации.</summary>
public partial class SceneFactionReputation : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [ObservableProperty] private string _faction = string.Empty;
    [ObservableProperty] private int _value;
    [ObservableProperty] private string _rank = "Нейтрально";
    [ObservableProperty] private string _notes = string.Empty;

    [JsonIgnore] public string ValueLabel => Value > 0 ? $"+{Value}" : Value.ToString();
    partial void OnValueChanged(int value) => OnPropertyChanged(nameof(ValueLabel));
}

/// <summary>Предмет инвентаря или ключевой сюжетный артефакт (3 уровня важности как в Horae).</summary>
public partial class SceneInventoryItem : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private int _quantity = 1;
    /// <summary>0 = Обычный (item), 1 = Важный (item!), 2 = Ключевой (item!!).</summary>
    [ObservableProperty] private int _importance;
    [ObservableProperty] private string _owner = string.Empty;
    [ObservableProperty] private string _location = string.Empty;
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private bool _isConsumedOrLost;

    [JsonIgnore]
    public string ImportanceLabel => Importance switch
    {
        2 => "Ключевой",
        1 => "Важный",
        _ => "Обычный"
    };

    [JsonIgnore]
    public string ImportanceTag => Importance switch
    {
        2 => "!!",
        1 => "!",
        _ => ""
    };

    partial void OnImportanceChanged(int value)
    {
        OnPropertyChanged(nameof(ImportanceLabel));
        OnPropertyChanged(nameof(ImportanceTag));
    }
}

/// <summary>Валюта / кошелёк персонажа.</summary>
public partial class SceneCurrencyWallet : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [ObservableProperty] private string _name = "Золото";
    [ObservableProperty] private decimal _amount;
    [ObservableProperty] private string _symbol = "зол.";
    [ObservableProperty] private string _notes = string.Empty;

    [JsonIgnore] public string FormattedAmount => $"{Amount:0.##} {Symbol}".Trim();
    partial void OnAmountChanged(decimal value) => OnPropertyChanged(nameof(FormattedAmount));
    partial void OnSymbolChanged(string value) => OnPropertyChanged(nameof(FormattedAmount));
}

/// <summary>Модульный RPG-лист персонажа (HP/MP/Выносливость/Уровень/Атрибуты/Эффекты).</summary>
public sealed class SceneRpgStats
{
    public int Level { get; set; } = 1;
    public int Experience { get; set; }
    public int ExperienceToNext { get; set; } = 100;
    public int Hp { get; set; } = 100;
    public int MaxHp { get; set; } = 100;
    public int Mp { get; set; } = 50;
    public int MaxMp { get; set; } = 50;
    public int Stamina { get; set; } = 100;
    public int MaxStamina { get; set; } = 100;
    public int Strength { get; set; } = 10;
    public int Agility { get; set; } = 10;
    public int Intelligence { get; set; } = 10;
    public int Charisma { get; set; } = 10;
    public int Luck { get; set; } = 10;
    public string StatusEffects { get; set; } = string.Empty;
    public string CustomAttributes { get; set; } = string.Empty;
}

/// <summary>Навык, умение или заклинание персонажа.</summary>
public partial class SceneSkillEntry : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _level = "Ур. 1";
    [ObservableProperty] private string _category = "Общее";
    [ObservableProperty] private string _description = string.Empty;
}

/// <summary>Активный квест, обещание или сюжетный крючок (Agenda / Chekhov's Gun).</summary>
public partial class SceneAgendaItem : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _category = "Обещание";
    [ObservableProperty] private string _dueHint = string.Empty;
    [ObservableProperty] private bool _isCompleted;
    [ObservableProperty] private string _notes = string.Empty;

    [JsonIgnore] public string StatusLabel => IsCompleted ? "Выполнено" : "Активно";
    partial void OnIsCompletedChanged(bool value) => OnPropertyChanged(nameof(StatusLabel));
}

/// <summary>Полный персистентный документ «Сводки текущей сцены» для конкретного чата.</summary>
public sealed class ChatSceneState
{
    public int ChatId { get; set; }
    public string CurrentInWorldDate { get; set; } = string.Empty;
    public string CurrentInWorldTime { get; set; } = string.Empty;
    public int CurrentDayNumber { get; set; } = 1;
    public string CurrentLocation { get; set; } = string.Empty;
    public string CurrentAtmosphere { get; set; } = string.Empty;
    public string SceneSummary { get; set; } = string.Empty;
    public int LastSyncedSeq { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public SceneModuleSettings Modules { get; set; } = new();
    public List<SceneCharacterState> Characters { get; set; } = new();
    public List<SceneNpcRecord> Npcs { get; set; } = new();
    public List<SceneFactionReputation> Reputations { get; set; } = new();
    public List<SceneInventoryItem> Inventory { get; set; } = new();
    public List<SceneCurrencyWallet> Currencies { get; set; } = new();
    public SceneRpgStats RpgStats { get; set; } = new();
    public List<SceneSkillEntry> Skills { get; set; } = new();
    public List<SceneAgendaItem> Agenda { get; set; } = new();

    /// <summary>Чёрный список отклонённых WREC-предложений (чтобы AI не предлагал их повторно).</summary>
    public List<string> RejectedSuggestionKeys { get; set; } = new();
}

/// <summary>Результат сборки контекста «Сводки текущей сцены» для инъекции в LLM и Инспектора промпта.</summary>
public sealed class SceneContextBuildResult
{
    public string CompiledSceneBlock { get; init; } = string.Empty;
    public string InjectionRole { get; init; } = "system";
    public int InjectionPosition { get; init; } = 1;
    public int InjectionDepth { get; init; } = 2;
    public int EstimatedTokens { get; init; }
    public List<string> ActiveModuleNames { get; init; } = new();
    public List<string> ContinuityWarnings { get; init; } = new();
    public bool HasContent => !string.IsNullOrWhiteSpace(CompiledSceneBlock);
}

/// <summary>Предложение WREC по созданию или обновлению (Update-by-ID) записи памяти/лора.</summary>
public partial class MemorySuggestionItem : ObservableObject
{
    public string SuggestionKey { get; init; } = string.Empty;
    public int? TargetMemoryId { get; init; }
    public MemoryTier Tier { get; set; } = MemoryTier.LongTerm;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _content = string.Empty;
    [ObservableProperty] private string _keywords = string.Empty;
    [ObservableProperty] private string _location = string.Empty;
    [ObservableProperty] private double _importance = 0.72;
    [ObservableProperty] private string _rationale = string.Empty;

    public bool IsUpdate => TargetMemoryId is > 0;
    public string ActionBadge => IsUpdate ? $"Обновить #{TargetMemoryId}" : "Новая запись";
}

/// <summary>Вариант сюжетного действия от «Режиссёра развилок» (Roadway).</summary>
public sealed class RoadwayOptionItem
{
    public int Index { get; init; }
    public string DomainTag { get; init; } = "Действие";
    public string Title { get; init; } = string.Empty;
    public string ActionText { get; init; } = string.Empty;
    public string HeaderLabel => $"{Index}. [{DomainTag}] {Title}";
}
