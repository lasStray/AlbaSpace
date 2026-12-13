namespace AlbaSpace.Models;

/// <summary>Уровень памяти в трёхслойной когнитивной модели.</summary>
public enum MemoryTier
{
    ShortTerm = 0,
    LongTerm = 1,
    Episodic = 2,
    SemanticFact = 3,
    Relationship = 4,
    Core = 5
}

/// <summary>Область видимости записей памяти и документов Data-Bank.</summary>
public enum MemoryScope
{
    Chat = 0,
    Character = 1,
    Global = 2
}

/// <summary>Уровень программного сжатия старых сообщений и воспоминаний.</summary>
public enum CompressionLevel
{
    Off = 0,
    Light = 1,
    Balanced = 2,
    Aggressive = 3
}

/// <summary>Режим векторизации для семантического поиска (RAG).</summary>
public enum EmbeddingProviderMode
{
    LocalHybrid = 0,
    OpenAiCompatibleApi = 1
}

/// <summary>Источник модели для фоновой автосуммаризации и извлечения фактов.</summary>
public enum SummarizerProviderMode
{
    ProgrammaticOnly = 0,
    ActiveChatProfile = 1,
    DedicatedCheapProfile = 2
}

/// <summary>Тип узла хронологической дорожной карты сюжета.</summary>
public enum RoadmapEventType
{
    Event = 0,
    Movement = 1,
    Dialogue = 2,
    Conflict = 3,
    Discovery = 4,
    Promise = 5
}
