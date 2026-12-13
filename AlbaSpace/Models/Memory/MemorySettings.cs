using System;

namespace AlbaSpace.Models;

/// <summary>
/// Глобальные настройки Блока Памяти со сбалансированными значениями из коробки.
/// Обеспечивают связность длинных ролевых чатов и экономию токенов без ручной настройки.
/// </summary>
public sealed class MemorySettings
{
    public int Id { get; set; } = 1;

    /// <summary>Главный переключатель Блока Памяти (включён из коробки).</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Количество последних сообщений, передаваемых дословно как рабочая (обычная) память.</summary>
    public int WorkingMemoryMessages { get; set; } = 16;

    /// <summary>Сжимать/оптимизировать историю старше окна рабочей памяти, когда уже есть суммаризация.</summary>
    public bool EnableHistoryWindowCompression { get; set; } = true;

    /// <summary>Уровень программного сжатия для старых сообщений и сжатых версий воспоминаний.</summary>
    public CompressionLevel CompressionLevel { get; set; } = CompressionLevel.Balanced;

    /// <summary>Общий бюджет токенов на инъекцию памяти (краткосрочная + RAG + кейворды + Data-Bank + дорожная карта).</summary>
    public int MemoryTokenBudget { get; set; } = 1800;

    /// <summary>Глубина вставки блока памяти в историю (сообщений от конца; 4 даёт сильное внимание без поломки системного кэша).</summary>
    public int InjectionDepth { get; set; } = 4;

    /// <summary>Автоматически обновлять краткосрочную/долгосрочную память и дорожную карту после новых сообщений.</summary>
    public bool AutoSummarizeEnabled { get; set; } = true;

    /// <summary>Порог накопления необработанных сообщений для запуска автосаммари (8 сообщений = 4 обмена репликами).</summary>
    public int AutoSummarizeEveryMessages { get; set; } = 8;

    /// <summary>Режим саммаризатора: дешёвый выделенный профиль, текущий профиль или только локальное программное сжатие.</summary>
    public SummarizerProviderMode SummarizerMode { get; set; } = SummarizerProviderMode.ActiveChatProfile;

    /// <summary>ID выбранного профиля подключения для дешёвой модели саммаризации (0 = активный профиль).</summary>
    public int SummarizerProfileId { get; set; }

    /// <summary>Опциональное переопределение имени модели (например, gemini-2.0-flash-lite, gpt-4o-mini, deepseek-chat).</summary>
    public string SummarizerModelOverride { get; set; } = string.Empty;

    /// <summary>Режим векторизации: встроенный локальный гибридный (работает из коробки офлайн) или API /embeddings.</summary>
    public EmbeddingProviderMode EmbeddingMode { get; set; } = EmbeddingProviderMode.LocalHybrid;

    /// <summary>ID профиля подключения для API эмбеддингов (0 = активный профиль).</summary>
    public int EmbeddingProfileId { get; set; }

    /// <summary>Имя модели эмбеддингов для OpenAI-совместимого API (например, text-embedding-3-small).</summary>
    public string EmbeddingModelOverride { get; set; } = "text-embedding-3-small";

    /// <summary>Максимум воспоминаний из долгосрочной памяти за один запрос.</summary>
    public int TopKMemories { get; set; } = 6;

    /// <summary>Максимум чанков из Data-Bank за один запрос.</summary>
    public int TopKDataBankChunks { get; set; } = 3;

    /// <summary>Минимальный порог релевантности (0.05..0.95) для попадания в RAG-выборку.</summary>
    public double MinRelevanceScore { get; set; } = 0.22;

    /// <summary>Сколько последних сообщений сканировать системой кейвордов по умолчанию.</summary>
    public int KeywordScanDepth { get; set; } = 6;

    /// <summary>Включить 2-проходную ассоциативную активацию кейвордов (память активирует связанную память и Data-Bank).</summary>
    public bool EnableRecursiveKeywords { get; set; } = true;

    /// <summary>Включить кривую забывания Эббингауза (редко вспоминаемые мелочи уступают важным и частым фактам).</summary>
    public bool EnableForgettingCurve { get; set; } = true;

    /// <summary>Период полураспада свежести воспоминаний в днях для расчёта затухания.</summary>
    public double ForgettingHalfLifeDays { get; set; } = 14.0;

    /// <summary>Включать хронологическую дорожную карту событий и перемещений в контекст модели.</summary>
    public bool IncludeRoadmapInContext { get; set; } = true;

    /// <summary>Максимум последних узлов дорожной карты (ключевые вехи включаются всегда).</summary>
    public int MaxRoadmapNodesInContext { get; set; } = 10;

    /// <summary>Размер чанка для Data-Bank в символах.</summary>
    public int DataBankChunkSize { get; set; } = 650;

    /// <summary>Перекрытие соседних чанков Data-Bank в символах.</summary>
    public int DataBankChunkOverlap { get; set; } = 120;

    // --- Настройки промптов и инжекта Блока Памяти ---

    /// <summary>Роль сообщения при инъекции памяти в основной чат: system, user или assistant.</summary>
    public string InjectionRole { get; set; } = "system";

    /// <summary>Позиция инъекции памяти: 0 = в системный промпт, 1 = на глубину в истории, 2 = перед историей, 3 = в конец истории.</summary>
    public int InjectionPosition { get; set; } = 1;

    /// <summary>Температура для вызова модели автосаммари.</summary>
    public double SummarizerTemperature { get; set; } = 0.2;

    /// <summary>Лимит выходных токенов для модели автосаммари.</summary>
    public int SummarizerMaxTokens { get; set; } = 1100;

    /// <summary>Системный промпт для модели автосаммаризации и извлечения фактов/дорожной карты.</summary>
    public string SummarizerSystemPrompt { get; set; } = DefaultSummarizerSystemPrompt;

    /// <summary>Шаблон пользовательского промпта для модели автосаммари ({{char}}, {{user}}, {{location}}, {{previous_summary}}, {{messages}}).</summary>
    public string SummarizerUserPromptTemplate { get; set; } = DefaultSummarizerUserPromptTemplate;

    /// <summary>Шаблон обёртки итогового блока памяти при инъекции в основной чат ({{memory_body}}, {{char}}, {{user}}).</summary>
    public string MemoryInjectionWrapperTemplate { get; set; } = DefaultMemoryInjectionWrapperTemplate;

    /// <summary>Заголовок секции краткосрочной памяти и текущей сцены.</summary>
    public string SceneSectionHeader { get; set; } = DefaultSceneSectionHeader;

    /// <summary>Заголовок секции хронологической дорожной карты.</summary>
    public string RoadmapSectionHeader { get; set; } = DefaultRoadmapSectionHeader;

    /// <summary>Заголовок секции долгосрочной памяти и фактов.</summary>
    public string LongTermSectionHeader { get; set; } = DefaultLongTermSectionHeader;

    /// <summary>Заголовок секции справочных знаний Data-Bank.</summary>
    public string DataBankSectionHeader { get; set; } = DefaultDataBankSectionHeader;

    // --- Продвинутые механики (Horae + NemoLore + Qvink + ReMemory + VectorStorage + WREC + Roadway) ---

    /// <summary>Multi-Query RAG Planner (Horae): переписывать сцену в несколько разнонаправленных запросов без местоимений.</summary>
    public bool EnableMultiQueryRag { get; set; } = true;

    /// <summary>Количество разнонаправленных поисковых запросов RAG (3–5).</summary>
    public int MultiQueryCount { get; set; } = 4;

    /// <summary>Использовать ходовое старение по числу сообщений (NemoLore) вместо реальных календарных дней.</summary>
    public bool UseTurnBasedAging { get; set; } = true;

    /// <summary>Льготный период старения (сообщений без штрафа за давность).</summary>
    public int AgingGraceMessages { get; set; } = 80;

    /// <summary>Скорость снижения веса на каждый интервал после льготного периода (0.01..0.30).</summary>
    public double AgingRatePerInterval { get; set; } = 0.08;

    /// <summary>Минимальный «пол» веса старых воспоминаний (0.10..0.90).</summary>
    public double AgingFloor { get; set; } = 0.35;

    /// <summary>Авто-повышение особо важных записей в несгораемое Ядро памяти (NemoLore Core Promotion).</summary>
    public bool EnableAutoCorePromotion { get; set; } = true;

    /// <summary>Минимум сообщений в чате, после которого запускается авто-промоушен в Ядро.</summary>
    public int CorePromotionMinMessages { get; set; } = 20;

    /// <summary>Порог важности (0.50..1.00) для авто-промоушена в Ядро памяти.</summary>
    public double CorePromotionImportanceThreshold { get; set; } = 0.90;

    /// <summary>Авто-консолидация мелких фактов об одной сущности в единую плотную запись (NemoLore).</summary>
    public bool EnableAutoConsolidation { get; set; } = true;

    /// <summary>Сколько мелких записей об одной сущности нужно для авто-схлопывания.</summary>
    public int ConsolidationMinRecords { get; set; } = 6;

    /// <summary>Задержка автосаммари в сообщениях (Qvink: ждём N реплик, чтобы не тратить токены во время свайпов).</summary>
    public int SummarizationDelayMessages { get; set; } = 1;

    /// <summary>Сколько последних сообщений защищать от дублирования в RAG (VectorStorage Protect #).</summary>
    public int RagProtectRecentMessages { get; set; } = 5;

    /// <summary>Сколько последних сообщений использовать для формирования RAG-запроса (VectorStorage Query #).</summary>
    public int RagQueryRecentMessages { get; set; } = 3;

    /// <summary>Выносить Data-Bank в отдельную инъекцию со своей позицией, глубиной и шаблоном (VectorStorage).</summary>
    public bool SeparateDataBankInjection { get; set; }

    /// <summary>Роль отдельной инъекции Data-Bank.</summary>
    public string DataBankInjectionRole { get; set; } = "system";

    /// <summary>Позиция отдельной инъекции Data-Bank (0=system, 1=depth, 2=before history, 3=after history).</summary>
    public int DataBankInjectionPosition { get; set; } = 1;

    /// <summary>Глубина отдельной инъекции Data-Bank.</summary>
    public int DataBankInjectionDepth { get; set; } = 5;

    /// <summary>Шаблон отдельной инъекции Data-Bank ({{databank_body}}, {{char}}, {{user}}).</summary>
    public string DataBankInjectionWrapperTemplate { get; set; } = DefaultDataBankInjectionWrapperTemplate;

    /// <summary>Всплывающие «ностальгические» воспоминания с затуханием шанса (ReMemory Popup + Fade).</summary>
    public bool EnablePopupMemories { get; set; } = true;

    /// <summary>Базовый шанс случайного всплытия старого важного воспоминания (1..50%).</summary>
    public int PopupMemoryChancePercent { get; set; } = 10;

    /// <summary>На сколько % затухает шанс всплытия после каждого срабатывания.</summary>
    public int PopupMemoryFadePercent { get; set; } = 3;

    /// <summary>Автоматически убирать имена {{char}} и {{user}} из сгенерированных кейвордов (ReMemory allow_names=false).</summary>
    public bool StripMainNamesFromKeywords { get; set; } = true;

    /// <summary>Continuity Guard (авторская фишка AlbaSpace): проверка противоречий сцены и детектор сюжетных крючков.</summary>
    public bool EnableContinuityGuard { get; set; } = true;

    /// <summary>Редактируемый системный промпт для Multi-Query RAG Planner (Horae).</summary>
    public string RagQueryRewritePrompt { get; set; } = DefaultRagQueryRewritePrompt;

    /// <summary>Редактируемый системный промпт для WREC-ассистента предложений памяти/лора (Update-by-ID + Blacklist).</summary>
    public string WrecSuggestionsSystemPrompt { get; set; } = DefaultWrecSuggestionsSystemPrompt;

    /// <summary>Редактируемый системный промпт для «Режиссёра развилок» (Roadway).</summary>
    public string RoadwaySystemPrompt { get; set; } = DefaultRoadwaySystemPrompt;

    /// <summary>Редактируемый промпт для Impersonate выбранного варианта Roadway от лица {{user}}.</summary>
    public string RoadwayImpersonatePrompt { get; set; } = DefaultRoadwayImpersonatePrompt;

    public const string DefaultSceneSectionHeader = "[КРАТКОСРОЧНАЯ ПАМЯТЬ И ТЕКУЩАЯ СЦЕНА]";
    public const string DefaultRoadmapSectionHeader = "[ДОРОЖНАЯ КАРТА СЮЖЕТА И ПЕРЕМЕЩЕНИЙ]";
    public const string DefaultLongTermSectionHeader = "[ДОЛГОСРОЧНАЯ ПАМЯТЬ И ФАКТЫ]";
    public const string DefaultDataBankSectionHeader = "[DATA-BANK / СПРАВОЧНЫЕ ЗНАНИЯ]";

    public const string DefaultMemoryInjectionWrapperTemplate = """
        <memory_context>
        Ниже приведена актуальная память ролевой сессии (краткосрочная сцена, дорожная карта, долгосрочные факты и Data-Bank).
        Опирайся на эти данные для связности сюжета, локаций и отношений, но не цитируй технические теги в ответе.

        {{memory_body}}
        </memory_context>
        """;

    public const string DefaultDataBankInjectionWrapperTemplate = """
        <databank_reference>
        Справочные знания и выдержки из Data-Bank, релевантные текущей сцене:

        {{databank_body}}
        </databank_reference>
        """;

    public const string DefaultSummarizerSystemPrompt = """
        Ты — когнитивный модуль памяти для ролевой игры (объединяющий принципы Horae, NemoLore и ReMemory).
        Проанализируй фрагмент диалога (УЧИТЫВАЯ и реплики пользователя, и ответы персонажа — Anti-Paraphrase!) и верни СТРОГО валидный JSON без пояснений и без markdown-обёрток:
        {
          "short_summary": "Плотная фактическая сводка сцены (2-4 предложения). ЗАПРЕЩЕНЫ абстракции (вместо 'поторговались' пиши 'обменял 50 золотых на карту Аллена') и размытые слова вроде 'позже' без привязки ко времени.",
          "scene_state": {
            "location": "Многоуровневая локация через · (напр. Таверна·Зал)",
            "present_characters": "Кто сейчас рядом",
            "mood": "Атмосфера / тон сцены",
            "open_threads": "Активные обещания, цели и сюжетные крючки (Chekhov's Guns)"
          },
          "facts": [
            {
              "update_id": 0,
              "title": "Короткий заголовок атомарного факта (1 запись = 1 факт)",
              "entity_key": "Главная сущность/персонаж факта",
              "content": "Конкретный факт, обещание, тайна, травма или изменение состояния (previous -> new + причина)",
              "category": "long_term|episodic|fact|relationship|core",
              "importance": 0.75,
              "keywords": "ключ1, ключ2*, ключ3 & ключ4 (не включай имена главных героев без нужды)",
              "location": "Локация (если важна)"
            }
          ],
          "roadmap_events": [
            {
              "title": "Короткое название события или перемещения",
              "summary": "Что конкретно произошло (1-2 предложения с именами и деталями)",
              "event_type": "event|movement|dialogue|conflict|discovery|promise",
              "in_world_time": "Точная внутриигровая дата/время (если упоминалось)",
              "location_from": "Откуда пришли (если было перемещение)",
              "location_to": "Куда пришли / где произошло",
              "participants": "Участники",
              "consequences": "Ключевые последствия для сюжета",
              "significance": 3,
              "is_key_milestone": false
            }
          ]
        }
        Пиши на языке диалога (обычно русский). Извлекай только реальные факты из текста, не домысливай и не повторяй неизменённое.
        """;

    public const string DefaultSummarizerUserPromptTemplate = """
        Персонаж: {{char}}; Пользователь: {{user}}.
        Предыдущая известная локация: {{location}}
        Предыдущая сводка сцены: {{previous_summary}}

        Новые сообщения для обработки:
        {{messages}}
        """;

    public const string DefaultRagQueryRewritePrompt = """
        Ты — планировщик контекста памяти (Multi-Query RAG Planner) для продолжения ролевой сцены.
        Последнее сообщение игрока — это реплика или действие в RP (иногда короткое вроде «продолжай»), а не поисковый запрос.
        Определи, какие прошлые события, отношения, описания локаций, правила мира, происхождение предметов или незакрытые сюжетные крючки понадобятся модели, чтобы связно продолжить сцену.
        Верни СТРОГО валидный JSON:
        { "queries": ["короткий конкретный запрос 1 с именами без местоимений", "запрос 2", "запрос 3", "запрос 4"] }
        Правила:
        - Не используй местоимения («он», «она», «там»), всегда указывай конкретные имена и названия.
        - Покрывай разные углы: события прошлого, отношения персонажей, локация/мир, предметы и незакрытые обещания.
        - Запрашивай только то, что уже могло происходить в прошлом, не фантазируй о будущем.
        """;

    public const string DefaultWrecSuggestionsSystemPrompt = """
        Ты — аналитический ассистент-редактор базы памяти и лора (в стиле World Info Recommender).
        Изучи переписку, список уже существующих записей (с их ID) и чёрный список отклонённых тем.
        Предложи новые важные записи памяти или точечные обновления существующих (указав update_id > 0), НЕ дублируя существующие и НЕ предлагая темы из чёрного списка.
        Верни СТРОГО валидный JSON без markdown:
        {
          "suggestions": [
            {
              "update_id": 0,
              "title": "Краткое название записи",
              "category": "long_term|episodic|fact|relationship|core",
              "content": "Плотный конкретный текст записи без воды",
              "keywords": "ключ1, ключ2, ключ3",
              "location": "Локация (если применимо)",
              "importance": 0.78,
              "rationale": "Почему это важно добавить или обновить"
            }
          ]
        }
        Пиши на языке диалога. Верни от 1 до 5 действительно ценных предложений.
        """;

    public const string DefaultRoadwaySystemPrompt = """
        Ты — креативный режиссёр-постановщик ролевой игры (в стиле Roadway).
        Проанализируй текущую сцену и предложи РОВНО 6 неожиданных, но логичных вариантов следующего действия для {{user}}.
        Варианты должны охватывать разные домены: Расследование, Диалог/Убеждение, Стелс/Интрига, Конфликт/Риск, Лор/Знания, Нестандартный ход.
        Избегай банальностей, повторов уже сделанных шагов и выхода из роли.
        Верни СТРОГО валидный JSON без markdown:
        {
          "options": [
            { "domain": "Расследование", "title": "Короткий заголовок (3-6 слов)", "action": "Конкретное действие от лица {{user}} (1-2 предложения)" }
          ]
        }
        Пиши на языке диалога (обычно русский).
        """;

    public const string DefaultRoadwayImpersonatePrompt = """
        Напиши следующую реплику строго от лица {{user}}, сохраняя стиль речи и характер {{user}} из переписки.
        Никогда не пиши реплики и действия за {{char}}.
        Возьми за основу следующее выбранное направление действия:
        {{selected_action}}
        """;

    public string GetEffectiveInjectionRole() => InjectionRole?.Trim().ToLowerInvariant() switch
    {
        "user" => "user",
        "assistant" => "assistant",
        _ => "system"
    };

    public string GetEffectiveDataBankInjectionRole() => DataBankInjectionRole?.Trim().ToLowerInvariant() switch
    {
        "user" => "user",
        "assistant" => "assistant",
        _ => "system"
    };

    public string GetEffectiveSummarizerSystemPrompt() =>
        string.IsNullOrWhiteSpace(SummarizerSystemPrompt) ? DefaultSummarizerSystemPrompt : SummarizerSystemPrompt.Trim();

    public string GetEffectiveSummarizerUserPromptTemplate() =>
        string.IsNullOrWhiteSpace(SummarizerUserPromptTemplate) ? DefaultSummarizerUserPromptTemplate : SummarizerUserPromptTemplate.Trim();

    public string GetEffectiveMemoryInjectionWrapperTemplate() =>
        string.IsNullOrWhiteSpace(MemoryInjectionWrapperTemplate) ? DefaultMemoryInjectionWrapperTemplate : MemoryInjectionWrapperTemplate.Trim();

    public string GetEffectiveDataBankInjectionWrapperTemplate() =>
        string.IsNullOrWhiteSpace(DataBankInjectionWrapperTemplate) ? DefaultDataBankInjectionWrapperTemplate : DataBankInjectionWrapperTemplate.Trim();

    public string GetEffectiveSceneSectionHeader() =>
        string.IsNullOrWhiteSpace(SceneSectionHeader) ? DefaultSceneSectionHeader : SceneSectionHeader.Trim();

    public string GetEffectiveRoadmapSectionHeader() =>
        string.IsNullOrWhiteSpace(RoadmapSectionHeader) ? DefaultRoadmapSectionHeader : RoadmapSectionHeader.Trim();

    public string GetEffectiveLongTermSectionHeader() =>
        string.IsNullOrWhiteSpace(LongTermSectionHeader) ? DefaultLongTermSectionHeader : LongTermSectionHeader.Trim();

    public string GetEffectiveDataBankSectionHeader() =>
        string.IsNullOrWhiteSpace(DataBankSectionHeader) ? DefaultDataBankSectionHeader : DataBankSectionHeader.Trim();

    public string GetEffectiveRagQueryRewritePrompt() =>
        string.IsNullOrWhiteSpace(RagQueryRewritePrompt) ? DefaultRagQueryRewritePrompt : RagQueryRewritePrompt.Trim();

    public string GetEffectiveWrecSuggestionsSystemPrompt() =>
        string.IsNullOrWhiteSpace(WrecSuggestionsSystemPrompt) ? DefaultWrecSuggestionsSystemPrompt : WrecSuggestionsSystemPrompt.Trim();

    public string GetEffectiveRoadwaySystemPrompt() =>
        string.IsNullOrWhiteSpace(RoadwaySystemPrompt) ? DefaultRoadwaySystemPrompt : RoadwaySystemPrompt.Trim();

    public string GetEffectiveRoadwayImpersonatePrompt() =>
        string.IsNullOrWhiteSpace(RoadwayImpersonatePrompt) ? DefaultRoadwayImpersonatePrompt : RoadwayImpersonatePrompt.Trim();

    public static MemorySettings CreateDefault() => new();
}
