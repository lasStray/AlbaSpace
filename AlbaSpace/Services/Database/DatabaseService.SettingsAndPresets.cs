using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public partial class DatabaseService
{
    // --- Настройки генерации ---

    public async Task<GenerationSettings> GetGenerationSettingsAsync()
    {
        await using var connection = await OpenConnectionAsync();
        return await connection.QueryFirstAsync<GenerationSettings>(
            "SELECT * FROM GenerationSettings WHERE Id = 1;");
    }

    public async Task SaveGenerationSettingsAsync(GenerationSettings settings)
    {
        await using var connection = await OpenConnectionAsync();
        settings.Id = 1;

        await connection.ExecuteAsync("""
            UPDATE GenerationSettings
            SET Temperature = @Temperature,
                MaxTokens = @MaxTokens,
                MaxContextTokens = @MaxContextTokens,
                EnableMediaSending = @EnableMediaSending,
                AllowModelMedia = @AllowModelMedia,
                EnableHtmlGeneration = @EnableHtmlGeneration,
                HtmlAggressiveness = @HtmlAggressiveness,
                HtmlGenerationMode = @HtmlGenerationMode,
                SystemPrompt = @SystemPrompt,
                UserAvatarPath = @UserAvatarPath,
                BackgroundImagePath = @BackgroundImagePath,
                UserInterfaceFontFamily = @UserInterfaceFontFamily,
                OfferStartupMessageTranslation = @OfferStartupMessageTranslation,
                StartupTranslationProvider = @StartupTranslationProvider,
                MainCharacterName = @MainCharacterName,
                TopP = @TopP,
                FrequencyPenalty = @FrequencyPenalty,
                PresencePenalty = @PresencePenalty,
                UncapContext = @UncapContext,
                SwipesPerGeneration = @SwipesPerGeneration,
                StreamResponse = @StreamResponse,
                Seed = @Seed,
                CharacterNameInsertion = @CharacterNameInsertion,
                ContinuePostfix = @ContinuePostfix,
                ContinuePrefill = @ContinuePrefill,
                MergeSystemMessages = @MergeSystemMessages,
                EnableTools = @EnableTools,
                InterleavedThinking = @InterleavedThinking,
                SendInlineMedia = @SendInlineMedia,
                InlineImageQuality = @InlineImageQuality,
                RequestReasoning = @RequestReasoning,
                ReasoningEffort = @ReasoningEffort,
                Verbosity = @Verbosity,
                LogitBiasPreset = @LogitBiasPreset,
                LogitBiasData = @LogitBiasData,
                CharacterPromptTemplate = @CharacterPromptTemplate,
                HtmlPromptMinimum = @HtmlPromptMinimum,
                HtmlPromptNormal = @HtmlPromptNormal,
                HtmlPromptMaximum = @HtmlPromptMaximum,
                HtmlPromptAlways = @HtmlPromptAlways,
                PostHistoryInstruction = @PostHistoryInstruction,
                PostHistoryRole = @PostHistoryRole,
                PostHistoryDepth = @PostHistoryDepth,
                DescriptionExpansionPrompt = @DescriptionExpansionPrompt,
                FirstMessageExpansionPrompt = @FirstMessageExpansionPrompt,
                ImageGenerationProvider = @ImageGenerationProvider,
                ImageGenerationBaseUrl = @ImageGenerationBaseUrl,
                ImageGenerationRawEndpoint = @ImageGenerationRawEndpoint,
                ImageGenerationApiKey = @ImageGenerationApiKey,
                ImageGenerationModel = @ImageGenerationModel,
                ImageGenerationSize = @ImageGenerationSize,
                ImageGenerationQuality = @ImageGenerationQuality,
                EnableInlineImageGeneration = @EnableInlineImageGeneration,
                ImageGenerationAspectRatio = @ImageGenerationAspectRatio,
                ImageGenerationImageSize = @ImageGenerationImageSize,
                ImageGenerationNegativePrompt = @ImageGenerationNegativePrompt,
                ImageGenerationSteps = @ImageGenerationSteps,
                ImageGenerationSampler = @ImageGenerationSampler,
                ImageGenerationGuidanceScale = @ImageGenerationGuidanceScale,
                ImageGenerationGuidanceRescale = @ImageGenerationGuidanceRescale,
                ImageGenerationPollIntervalSeconds = @ImageGenerationPollIntervalSeconds,
                ImageGenerationPollTimeoutSeconds = @ImageGenerationPollTimeoutSeconds
            WHERE Id = @Id;
            """, settings);
    }

    public async Task<List<GenerationPreset>> GetGenerationPresetsAsync()
    {
        await using var connection = await OpenConnectionAsync();
        var presets = await connection.QueryAsync<GenerationPreset>("""
            SELECT * FROM GenerationPresets
            ORDER BY Name COLLATE NOCASE;
            """);
        return presets.ToList();
    }

    public async Task SaveGenerationPresetAsync(GenerationPreset preset)
    {
        await using var connection = await OpenConnectionAsync();
        if (preset.Id <= 0)
        {
            preset.Id = await connection.ExecuteScalarAsync<int>("""
                INSERT INTO GenerationPresets
                    (Name, Temperature, MaxTokens, MaxContextTokens, EnableMediaSending, AllowModelMedia,
                     EnableHtmlGeneration, HtmlAggressiveness, HtmlGenerationMode, SystemPrompt,
                     TopP, FrequencyPenalty, PresencePenalty, UncapContext, SwipesPerGeneration, StreamResponse,
                     Seed, CharacterNameInsertion, ContinuePostfix, ContinuePrefill, MergeSystemMessages,
                     EnableTools, InterleavedThinking, SendInlineMedia, InlineImageQuality, RequestReasoning,
                     ReasoningEffort, Verbosity, LogitBiasPreset, LogitBiasData)
                VALUES
                    (@Name, @Temperature, @MaxTokens, @MaxContextTokens, @EnableMediaSending, @AllowModelMedia,
                     @EnableHtmlGeneration, @HtmlAggressiveness, @HtmlGenerationMode, @SystemPrompt,
                     @TopP, @FrequencyPenalty, @PresencePenalty, @UncapContext, @SwipesPerGeneration, @StreamResponse,
                     @Seed, @CharacterNameInsertion, @ContinuePostfix, @ContinuePrefill, @MergeSystemMessages,
                     @EnableTools, @InterleavedThinking, @SendInlineMedia, @InlineImageQuality, @RequestReasoning,
                     @ReasoningEffort, @Verbosity, @LogitBiasPreset, @LogitBiasData);
                SELECT last_insert_rowid();
                """, preset);
            return;
        }

        await connection.ExecuteAsync("""
            UPDATE GenerationPresets
            SET Name = @Name,
                Temperature = @Temperature,
                MaxTokens = @MaxTokens,
                MaxContextTokens = @MaxContextTokens,
                EnableMediaSending = @EnableMediaSending,
                AllowModelMedia = @AllowModelMedia,
                EnableHtmlGeneration = @EnableHtmlGeneration,
                HtmlAggressiveness = @HtmlAggressiveness,
                HtmlGenerationMode = @HtmlGenerationMode,
                SystemPrompt = @SystemPrompt,
                TopP = @TopP,
                FrequencyPenalty = @FrequencyPenalty,
                PresencePenalty = @PresencePenalty,
                UncapContext = @UncapContext,
                SwipesPerGeneration = @SwipesPerGeneration,
                StreamResponse = @StreamResponse,
                Seed = @Seed,
                CharacterNameInsertion = @CharacterNameInsertion,
                ContinuePostfix = @ContinuePostfix,
                ContinuePrefill = @ContinuePrefill,
                MergeSystemMessages = @MergeSystemMessages,
                EnableTools = @EnableTools,
                InterleavedThinking = @InterleavedThinking,
                SendInlineMedia = @SendInlineMedia,
                InlineImageQuality = @InlineImageQuality,
                RequestReasoning = @RequestReasoning,
                ReasoningEffort = @ReasoningEffort,
                Verbosity = @Verbosity,
                LogitBiasPreset = @LogitBiasPreset,
                LogitBiasData = @LogitBiasData
            WHERE Id = @Id;
            """, preset);
    }

    public async Task DeleteGenerationPresetAsync(int presetId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("DELETE FROM GenerationPresets WHERE Id = @Id;", new { Id = presetId });
    }

    public async Task<List<PromptModule>> GetPromptModulesAsync()
    {
        await using var connection = await OpenConnectionAsync();
        var modules = await connection.QueryAsync<PromptModule>("""
            SELECT Id, Name, Content, IsEnabled, SortOrder, Role, InjectionPosition, InjectionDepth
            FROM PromptModules
            ORDER BY SortOrder, Id;
            """);
        return modules.ToList();
    }

    public async Task SavePromptModuleAsync(PromptModule module)
    {
        await using var connection = await OpenConnectionAsync();
        if (module.Id <= 0)
        {
            module.Id = await connection.ExecuteScalarAsync<int>("""
                INSERT INTO PromptModules (Name, Content, IsEnabled, SortOrder, Role, InjectionPosition, InjectionDepth)
                VALUES (@Name, @Content, @IsEnabled, @SortOrder, @Role, @InjectionPosition, @InjectionDepth);
                SELECT last_insert_rowid();
                """, module);
            return;
        }

        await connection.ExecuteAsync("""
            UPDATE PromptModules
            SET Name = @Name,
                Content = @Content,
                IsEnabled = @IsEnabled,
                SortOrder = @SortOrder,
                Role = @Role,
                InjectionPosition = @InjectionPosition,
                InjectionDepth = @InjectionDepth
            WHERE Id = @Id;
            """, module);
    }

    public async Task SavePromptModulesAsync(IEnumerable<PromptModule> modules)
    {
        await using var connection = await OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        foreach (var module in modules)
        {
            await connection.ExecuteAsync("""
                UPDATE PromptModules
                SET Name = @Name,
                    Content = @Content,
                    IsEnabled = @IsEnabled,
                    SortOrder = @SortOrder,
                    Role = @Role,
                    InjectionPosition = @InjectionPosition,
                    InjectionDepth = @InjectionDepth
                WHERE Id = @Id;
                """, module, transaction);
        }
        await transaction.CommitAsync();
    }

    public async Task DeletePromptModuleAsync(int moduleId)
    {
        await using var connection = await OpenConnectionAsync();
        await connection.ExecuteAsync("DELETE FROM PromptModules WHERE Id = @Id;", new { Id = moduleId });
    }
}
