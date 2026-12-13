using AlbaSpace.Models;
using AlbaSpace.Services;

namespace AlbaSpace.Tests;

public sealed class PromptRoadmapTests
{
    [Fact]
    public void HierarchyRejectsDuplicateLogicalKeys()
    {
        var provider = new PromptMetadataCommentProvider();
        var modules = new[]
        {
            new PromptModule { Id = 1, Name = "# Первый", Content = "<!-- prompt:key=shared; level=1 -->Первый", SortOrder = 0 },
            new PromptModule { Id = 2, Name = "# Второй", Content = "<!-- prompt:key=shared; level=1 -->Второй", SortOrder = 1 }
        };

        Assert.Throws<InvalidOperationException>(() => PromptHierarchy.Build(modules, provider));
    }

    [Fact]
    public void CompilerSubstitutesContextAndSelectedPlaceholders()
    {
        var provider = new PromptMetadataCommentProvider();
        var modules = new[]
        {
            new PromptModule
            {
                Id = 1,
                Name = "# Режим",
                Content = "<!-- prompt:key=mode; role=switch; level=1; set.tone=Выразительно -->",
                SortOrder = 0,
                Role = "system",
                InjectionPosition = 0
            },
            new PromptModule
            {
                Id = 2,
                Name = "# Текст",
                Content = "<!-- prompt:key=voice; role=text; level=2 -->{{context:tone}} {{selected:voice}}",
                SortOrder = 1,
                Role = "system",
                InjectionPosition = 0
            }
        };

        var result = new PromptCompiler(provider).Compile(modules, "Базовый промпт");

        Assert.Contains("Базовый промпт", result.Text);
        Assert.Contains("Выразительно", result.Text);
        Assert.True(result.Context.TryGetValue("tone", out var tone));
        Assert.Equal("Выразительно", tone);
    }

    [Fact]
    public void PromptStateManagerRestoresCommittedStateAfterRollback()
    {
        var provider = new PromptMetadataCommentProvider();
        var modules = new[]
        {
            new PromptModule { Id = 1, Name = "A", Content = "<!-- prompt:key=a -->A", IsEnabled = true, SortOrder = 0 },
            new PromptModule { Id = 2, Name = "B", Content = "<!-- prompt:key=b -->B", IsEnabled = true, SortOrder = 1 }
        };
        var manager = new PromptStateManager(provider);
        manager.Initialize(modules);

        var report = manager.ApplyDesiredStates(modules, new Dictionary<string, bool> { ["a"] = false });
        Assert.False(modules[0].IsEnabled);

        manager.Rollback(report, modules);

        Assert.True(modules[0].IsEnabled);
    }
}
