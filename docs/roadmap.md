# Ревью кода, риски и дорожная карта

## Результаты ревью кода

### Исправлено в последнем проходе

- ✅ **Сохранение всех вариантов при `SwipesPerGeneration > 1`** (`LlmClientService.SendChatVariantsAsync` + `DatabaseService.AddVariantsBatchAsync`).
- ✅ **Согласована логика `Seed` (`-1` = случайное зерно)** по умолчанию в моделях, миграциях, импорте SillyTavern и `LlmClientService` (`Seed >= 0`).
- ✅ **Добавлена отмена генерации (`CancellationToken` + кнопка «Стоп»)** в поле ввода чата.
- ✅ **Исправлены кнопка «Импорт» в боковой панели** (подключён реальный `CharacterCardImporter`) и **маршрут палитры команд** («Открыть пресеты генерации» → окно настроек генерации).
- ✅ **Все окна сделаны перетаскиваемыми (drag & drop) и масштабируемыми по размеру с сохранением геометрии между запусками** (`DraggableResizableModalHelper` + `WindowLayoutStore` → `window-layouts.json`, включая `MainWindow` и плавающий аватар).
- ✅ **Реализован полноценный когнитивный «Блок Памяти» из коробки** (`HumanMemoryEngine`, `MemoryRetrievalEngine`, `MemoryEmbeddingService`, `KeywordRuleEngine`, `ProgrammaticTextCompressor`, `DataBankChunker`, `MemorySummarizerService`, 6 таблиц SQLite, хронологическая дорожная карта сюжета и 6-вкладочный `MemoryBlockSectionView`).
- ✅ **Добавлены панели настройки промптов для всех инжектов и полноценный «Инспектор всего промпта»** (`PromptInspectorViewModel`, `PromptInspectorOverlayView`, `LlmClientService.BuildChatRequestPreview`): редактируемые промпты саммаризатора, обёртка и заголовки секций памяти, роль/позиция/глубина инжекта памяти, шаблон карточки персонажа с извлечением `{{personality}}`/`{{scenario}}`, редактируемые инструкции HTML для всех 4 режимов, заметка автора / post-history и живой просмотр точного `messages[]`, слоёв, токенов, RAG-трассировки, JSON и саммаризатора.

### Оставшиеся дефекты

1. **Потокобезопасность `SillyTavernMacroProcessor.Context`:** словарь `Context` и `Random Rng` всё ещё статические; при параллельной сборке контекста стоит перевести их на экземплярный контекст.

### Архитектурные замечания

- **`MainWindowViewModel` — God Object (~4000+ строк в 10 partial-файлах):** затрудняет тестирование и вводит скрытые связи между подсистемами (например, `SystemPrompt` разделяется между персоной и компилятором промптов).
- **Fire-and-forget вызовы `_ = ...Async()`:** встречаются в `MainWindowViewModel.cs`, `Navigation.cs`, `PromptNodeViewModel.cs` без единого обработчика необработанных исключений.
- **`GenerationSettingsSectionView.axaml` (~1250 строк):** полезно разбить на отдельные UserControl-вкладки (`GenBasicTabView`, `GenSamplingTabView`, `GenPromptsTabView`, `GenModelTabView`), оставив в родительском файле только каркас и общие стили.
- **Нет автотестов:** отсутствует тестовый проект (`AlbaSpace.Tests`) для критичной логики (`PromptCompiler`, `PromptHierarchy`, `PromptStateManager`, `SillyTavernPresetImporter`, `LlmClientService.TrimHistoryToContext`).

---

## Дорожная карта и идеи улучшений

### Приоритет 1 — Потоковый вывод и потокобезопасные макросы
- Реализовать **SSE-стриминг (`StreamResponse`)** в `LlmClientService` с плавным обновлением текста сообщения.
- Перевести `SillyTavernMacroProcessor.Context` на per-request словарь без глобального `static`-состояния.

### Приоритет 2 — Довести настройки генерации до реального влияния на LLM
- Подключить в `LlmClientService` и `PromptRequestPipeline`:
  - `MergeSystemMessages`, `CharacterNameInsertion`, `ContinuePrefill`, `ContinuePostfix`;
  - `RequestReasoning` + `ReasoningEffort` + отображение сворачиваемого блока «Размышления» в чате;
  - `LogitBias` (редактор пар токен/вес + передача `logit_bias` в API) и встроенный точный BPE-токенайзер;
  - **Расширенный рендерер HTML в чате:** расширить `MarkdownView` безопасным allowlist-рендерером HTML-карточек (status bars, спойлеры, таблицы) под уже работающие редактируемые HTML-промпты.
  - **Мультимедиа в чате:** добавить блоки настроек мультимедиа, вложение изображений в запрос (multimodal OpenAI `content[]`), превью вложений и опцию генерации/отображения медиа от модели.

### Приоритет 3 — Недостающие RP-подсистемы (замена заглушек)
- **Движок Lorebooks (World Info):** хранение в SQLite, триггеры по ключевым словам в последних N сообщениях (можно переиспользовать готовый `KeywordRuleEngine` из Блока Памяти), бюджет токенов и связь с `character_book` из конструктора персонажей.

### Приоритет 4 — Качество и безопасность
- Шифрование `ApiKey` средствами ОС (DPAPI / Keychain / libsecret).
- Разбиение `MainWindowViewModel` и `GenerationSettingsSectionView`, добавление `AlbaSpace.Tests` (xUnit) для промпт-движка, импортёров и обрезки контекста.
