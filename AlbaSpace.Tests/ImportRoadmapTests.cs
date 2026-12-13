using AlbaSpace.Services;

namespace AlbaSpace.Tests;

public sealed class ImportRoadmapTests
{
    [Fact]
    public async Task SillyTavernPresetImporterReadsGenerationAndPromptFields()
    {
        var path = Path.Combine(Path.GetTempPath(), $"albaspace-preset-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, """
        {
          "temperature": 0.75,
          "stream": true,
          "swipes": 3,
          "seed": 42,
          "prompts": [
            { "identifier": "main", "name": "Основной", "role": "system", "content": "Будь точен" }
          ],
          "prompt_order": [
            { "character_id": 100, "order": [ { "identifier": "main", "enabled": true } ] }
          ]
        }
        """);

        try
        {
            var result = SillyTavernPresetImporter.Import(path);

            Assert.Equal(0.75, result.Preset.Temperature);
            Assert.True(result.Preset.StreamResponse);
            Assert.Equal(3, result.Preset.SwipesPerGeneration);
            Assert.Equal(42, result.Preset.Seed);
            Assert.Contains(result.Modules, module => module.Name == "Основной" && module.IsEnabled);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SillyTavernPresetImporterRejectsMissingPromptsArray()
    {
        var path = Path.Combine(Path.GetTempPath(), $"albaspace-preset-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{\"temperature\":0.6}");

        try
        {
            Assert.Throws<InvalidDataException>(() => SillyTavernPresetImporter.Import(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
