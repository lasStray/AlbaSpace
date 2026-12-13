using AlbaSpace.Models;
using AlbaSpace.Services;

namespace AlbaSpace.Tests;

public sealed class LlmRoadmapTests
{
    [Fact]
    public void BuildChatRequestPreviewKeepsLatestUserMessageWhenContextIsTrimmed()
    {
        var profile = new ConnectionProfile
        {
            Name = "Test",
            BaseUrl = "https://example.invalid/v1",
            ApiKey = "test",
            ModelName = "test-model"
        };
        var settings = new GenerationSettings
        {
            MaxContextTokens = 1,
            SystemPrompt = "system",
            SwipesPerGeneration = 3,
            StreamResponse = true,
            Seed = 42
        };
        settings.MacroContext = new ChatMacroContext();
        var history = new List<Message>
        {
            new() { Role = MessageRole.User, Content = new string('u', 1000), SequenceNumber = 1 },
            new() { Role = MessageRole.Assistant, Content = new string('a', 1000), SequenceNumber = 2 },
            new() { Role = MessageRole.User, Content = "Последний вопрос", SequenceNumber = 3 }
        };

        var preview = new LlmClientService().BuildChatRequestPreview(profile, settings, history);

        Assert.Contains(preview.Messages, message => message.Content.Contains("Последний вопрос"));
        Assert.Equal(3, preview.VariantsCount);
        Assert.Equal(42, preview.Seed);
        Assert.False(string.IsNullOrWhiteSpace(preview.RawJson));
    }

    [Fact]
    public void BuildChatRequestPreviewUsesNegativeSeedWhenRandomSeedIsSelected()
    {
        var profile = new ConnectionProfile
        {
            BaseUrl = "https://example.invalid/v1",
            ApiKey = "test",
            ModelName = "test-model"
        };
        var settings = new GenerationSettings { Seed = -1, SwipesPerGeneration = 1 };
        settings.MacroContext = new ChatMacroContext();

        var preview = new LlmClientService().BuildChatRequestPreview(
            profile,
            settings,
            new List<Message> { new() { Role = MessageRole.User, Content = "Привет" } });

        Assert.Null(preview.Seed);
    }
}
