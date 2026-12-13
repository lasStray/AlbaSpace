# Архитектура (текущая и целевая)

## Текущая архитектура

AlbaSpace построен по паттерну **MVVM** без внешнего DI-контейнера:

1. **Точка входа (`App.axaml.cs`):** создаёт `MainWindow` с `MainWindowViewModel`, который инстанцирует сервисы (`DatabaseService`, `LlmClientService`, `HumanMemoryEngine`, `GoogleTranslateService`, `PromptMetadataCommentProvider`).
2. **Состояние приложения (`MainWindowViewModel`):**
   - Разделён на 10 `partial`-файлов (`State`, `SettingsState`, `Navigation`, `Chats`, `Messages`, `Characters`, `Personas`, `Connections`, `Greetings`, `PromptsAndPresets`, `TabsAndPalette`).
   - Держит дочерние ViewModel для сложных разделов: `PromptWorkspaceViewModel`, `MemoryWorkspaceViewModel`, `CharacterConstructorViewModel`, `PersonaEditorViewModel`.
3. **Слой промптов (`Services/Prompts`):**
   - **Единый источник истины — «Архив промптов»** (`PromptModules` + `PromptWorkspaceViewModel`). Дублирующая система быстрого/служебного редактирования удалена.
   - Метаданные узлов (роль `container/switch/resolver/prompt`, уровень заголовка, теги, `requires`, `conflictsWith`, `PickOne`-группы) хранятся в HTML-комментариях `<!-- prompt:... -->` внутри `Content` и парсятся `PromptMetadataCommentProvider`.
   - `PromptHierarchy` строит дерево, `PromptStateManager` валидирует зависимости и откатывает недопустимые переключения, `PromptCompiler` собирает итоговый системный промпт, `SillyTavernMacroProcessor` и `ChatMacroProcessor` подставляют макросы.
   - Для HTML-генерации подготовлен хук-плейсхолдер `BuildHtmlGenerationInstructionPlaceholder()` в `MainWindowViewModel.PromptsAndPresets.cs`.
4. **Когнитивный слой памяти (`Services/Memory` + `HumanMemoryEngine`):**
   - **Трёхуровневая модель памяти (из коробки):**
     - **Рабочая память (Working Memory):** последние `WorkingMemoryMessages` (по умолчанию 16) реплик идут в контекст без потерь; более ранние сообщения сжимаются программно (`ProgrammaticTextCompressor`) или вытесняются в пользу структурированной памяти.
     - **Краткосрочная память (STM / Scene State):** `ChatMemoryState` хранит живое саммари сцены, текущую локацию, игровое время и состав участников.
     - **Долгосрочная память (LTM) и Data-Bank:** записи `MemoryEntry` (с кривой забывания Эббингауза `DecayStrength`, важностью, закреплением и усилением при каждом вспоминании) и документы `DataBankDocument` / `DataBankChunk` (область действия Чат / Персонаж / Глобально).
   - **Гибридный векторный RAG (`MemoryRetrievalEngine` + `MemoryEmbeddingService`):** 5-сигнальный скоринг (векторный косинус, лексическое пересечение BM25-типа, движок кейвордов, важность × Эббингауз, буст текущей локации) + 2-проходной рекурсивный ассоциативный каскад кейвордов. По умолчанию работает полностью офлайн через 256-мерный RU/EN-векторизатор (`local-hybrid-256`) с нулевой стоимостью API; опционально подключается внешний `/embeddings` API.
   - **Ультра-гибкий движок кейвордов (`KeywordRuleEngine`):** поддерживает `OR (, |)`, `AND (& +)`, `NOT (! -)`, маски `*`, точные фразы `"..."`, регулярные выражения `/regex/i`, вероятность `@N%`, вес `^W`, глубину сканирования `~D`, `CooldownTurns` и `StickyTurns`, а также автоизвлечение ключевых слов.
   - **Автосаммари через дешёвую модель API и Дорожная карта сюжета (`MemorySummarizerService` + `PlotRoadmapNode`):** фоновая консолидация (потокобезопасная, с `SemaphoreSlim` на чат) после каждых N сообщений извлекает саммари, новые факты и хронологические узлы маршрута (`LocationFrom → LocationTo`, последствия, ключевые вехи) через выделенный дешёвый профиль/модель (например `gpt-4o-mini` / `gemini-2.0-flash-lite`) с автоматическим откатом на локальный экстрактивный движок при отсутствии сети/ошибке API.
   - Интегрировано в `SendMessageAsync`, `RegenerateMessageAsync`, `GenerateNewVariantAsync` и `ClearChatAsync` в `MainWindowViewModel.Messages.cs` в виде `<memory_context>`-инъекции на заданной глубине.
5. **Слой LLM (`LlmClientService`):**
   - Отправляет REST-запросы `POST /chat/completions` (основная генерация с `CancellationToken` и `n > 1`, а также лёгкий `SendRawCompletionAsync` для суммаризатора), `POST /embeddings` (векторизация памяти/Data-Bank) и `GET /models`.
   - Выполняет обрезку истории под `MaxContextTokens` и вставку `PromptInjection` по позициям (до истории, на глубину `Depth`, в конец истории).
6. **Единая система перетаскиваемых и масштабируемых окон (`DraggableResizableModalHelper` + `WindowLayoutStore`):**
   - Все модальные окна (`SectionDrawerWindow`, `GenerationSettingsWindow`, `SettingsWindow`, `PromptEditorWindow`, `PersonaEditorWindow`, `CharacterConstructorAdvancedOverlayView`, `CharacterTopOverlayView`, `AlternateGreetingsOverlayView`, `CommandPaletteOverlayView`, `DeleteChatDialogView`, `StartupTranslationDialogView`), плавающий предпросмотр аватара (`FloatingAvatarPreviewView`) и главное окно (`MainWindow`) поддерживают перетаскивание и изменение размера.
   - `DraggableResizableModalHelper` подключает к любому модальному `Border` перетаскивание за шапку (`TranslateTransform`), ресайз за нижний правый уголок 1:1 с фиксацией левого верхнего угла, ограничение по границам вьюпорта и сброс геометрии по двойному клику на шапку.
   - `WindowLayoutStore` автоматически сохраняет конечные размеры, смещения и состояние окон в `%LocalApplicationData%/AlbaSpace/window-layouts.json` и восстанавливает их при последующих запусках.

## Целевая архитектура (план эволюции)

- **Декомпозиция `MainWindowViewModel`:** вынести независимые VM (`GenerationSettingsViewModel`, `ChatSessionViewModel`, `ConnectionsViewModel`, `NavigationShellViewModel`) и лёгкий DI (`Microsoft.Extensions.DependencyInjection`).
- **Конвейер формирования запроса (`PromptRequestPipeline`):** отдельный тестируемый сервис, который собирает сообщения с учётом `MergeSystemMessages`, `CharacterNameInsertion`, `ContinuePrefill`, `ContinuePostfix`, активных Lorebook-записей, HTML-инструкций и вложений (мультимедиа).
- **Потоковая генерация (SSE) и отмена (`CancellationTokenSource`):** стриминг токенов в реальном времени с кнопкой «Стоп» и корректной обработкой `n > 1` (сохранение всех вариантов ответа как свайпов).
- **Устранение статического глобального состояния:** перевести `SillyTavernMacroProcessor.Context` и `ChatMacroProcessor` на контекстный объект запроса (`MacroExecutionContext`) ради потокобезопасности.
