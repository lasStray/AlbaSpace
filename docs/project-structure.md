# Структура проекта и правила именования

## Дерево каталогов

```text
AlbaSpace.slnx
README.md
docs/
├── project-structure.md       # Структура и конвенции
├── architecture.md            # Текущая и целевая архитектура
├── subsystems.md              # Статус подсистем: готово vs заглушки
├── data-model-and-security.md # Схема SQLite, миграции, безопасность
└── roadmap.md                 # Ревью кода и план улучшений

AlbaSpace/
├── Assets/                    # Иконки (Icons/dev, Icons/chat) и графика
├── Models/
│   ├── ChatMacroContext.cs     # Контекст {{user}}/{{char}} отдельного чата/запроса
│   ├── Characters/            # CharacterCardData
│   ├── Chats/                 # Chat, Message, MessageRole
│   ├── Connections/           # ConnectionProfile, LegacyApiSettings
│   ├── Memory/                # MemoryEnums, MemorySettings, MemoryEntry, ChatMemoryState, DataBankDocument, DataBankChunk, PlotRoadmapNode, MemoryRetrievalResult
│   ├── Prompts/               # IPromptItem, PromptModule, PromptMetadata, PromptInjection, PromptInspectionSnapshot
│   ├── Scene/                 # SceneStateModels (ChatSceneState, SceneModuleSettings, Character/NPC/Reputation/Inventory/Currency/RPG/Skill/Agenda, WREC & Roadway)
│   ├── Settings/              # GenerationSettings, GenerationPreset
│   └── Statistics/            # CharacterActivityStats, ChatMessageSummary
├── Services/
│   ├── Appearance/            # ChatAppearanceSettings, WindowLayoutStore (персистентность геометрии окон)
│   ├── Database/              # DatabaseService (partial: Schema, Migrations, Chats, Messages, Connections, SettingsAndPresets, Memory, SceneState)
│   ├── Export/                # ChatExportService (JSON, TXT, PNG)
│   ├── Import/                # CharacterCardImporter, CharacterCardExporter, SillyTavernPresetImporter
│   ├── Llm/                   # LlmClientService (OpenAI-compatible REST client + BuildChatRequestPreview для Инспектора)
│   ├── Media/                 # LocalMediaStorageService, RemoteImageCacheService
│   ├── Memory/                # HumanMemoryEngine, MemoryRetrievalEngine, MemoryEmbeddingService, KeywordRuleEngine, ProgrammaticTextCompressor, DataBankChunker, MemorySummarizerService, WrecAndRoadwayService
│   ├── Prompts/               # PromptCompiler, PromptHierarchy, PromptStateManager, PromptSnapshotService, MacroProcessors
│   ├── Scene/                 # SceneStateEngine (модульная сборка 0-токен при OFF, Change-Driven sync, Continuity Guard, зеркалирование с памятью)
│   └── Translation/           # GoogleTranslateService
├── Themes/                    # ThemeManager, WorkspaceResources.axaml, WorkspaceStyles.axaml, MoonlitTheme.axaml
├── ViewModels/
│   ├── Base/                  # ViewModelBase
│   ├── Items/                 # Лёгкие item-модели для списков, вкладок, палитры, превью и стартового экрана (HomeRecentCharacterItem)
│   ├── Main/                  # MainWindowViewModel (основной файл + 12 partial-файлов)
│   ├── Memory/                # MemoryWorkspaceViewModel (7-вкладочное рабочее пространство «Блока Памяти» + WREC + редактор промптов)
│   ├── Prompts/               # PromptWorkspaceViewModel (partial: Tree, Editor), PromptNodeViewModel, PromptInspectorViewModel
│   ├── Scene/                 # SceneWorkspaceViewModel (6-вкладочная «Сводка текущей сцены и RPG»)
│   ├── CharacterConstructorViewModel.cs
│   └── PersonaEditorViewModel.cs
└── Views/
    ├── Chat/                  # ChatWorkspaceView (с per-message памятью и панелью Roadway)
    ├── Controls/              # MarkdownView, MarkdownInlineRenderer
    ├── Helpers/               # StoragePickerHelper, OverlayNavigationHelper, DraggableResizableModalHelper
    ├── Inspector/             # CharacterInspectorView
    ├── Overlays/              # Полноэкранный стартовый экран (HomeScreenOverlayView) и модальные оверлеи (PromptInspectorOverlayView, SectionDrawerOverlayView, SettingsOverlayView, PromptEditorOverlayView и др.)
    ├── Sections/              # GenerationSettingsSectionView, PromptModulesSectionView, MemoryBlockSectionView, SceneStateSectionView, CharacterGallery, PersonaGallery, CharacterConstructor
    ├── Shell/                 # NavigationRailView, SidebarDrawerView, TopWorkspaceBarView
    └── MainWindow.axaml
```

## Правила именования

- **Views:** `*View.axaml` + code-behind `*View.axaml.cs`. Переиспользуемые модальные разделы — в `Views/Sections/`, оверлеи — в `Views/Overlays/`.
- **ViewModels:** `*ViewModel.cs`, используются атрибуты `CommunityToolkit.Mvvm` (`[ObservableProperty]`, `[RelayCommand]`).
- **Стили:** префикс `gen*` зарезервирован за изолированными стилями окна настроек генерации и «Архива промптов» (`GenerationSettingsSectionView.axaml`, `PromptModulesSectionView.axaml`), чтобы не конфликтовать с глобальными стилями `MoonlitTheme.axaml`.
- **SQLite-колонки:** `PascalCase`, миграции добавляются идемпотентно через `PRAGMA table_info(...)` в `DatabaseService.Migrations.cs`.
