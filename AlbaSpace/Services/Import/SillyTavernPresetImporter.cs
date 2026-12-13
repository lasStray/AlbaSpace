using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public sealed record SillyTavernPresetImportResult(GenerationPreset Preset, List<PromptModule> Modules);

/// <summary>Импорт chat-completion пресетов SillyTavern.</summary>
public static class SillyTavernPresetImporter
{
    public static SillyTavernPresetImportResult Import(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("prompts", out var promptsEl)
            || promptsEl.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Файл не похож на пресет SillyTavern (нет массива prompts).");

        var prompts = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var allIds = new List<string>();
        foreach (var p in promptsEl.EnumerateArray())
        {
            var id = Str(p, "identifier");
            if (string.IsNullOrEmpty(id) || prompts.ContainsKey(id)) continue;
            prompts[id] = p;
            allIds.Add(id);
        }

        var ordered = new List<(string Id, bool Enabled)>();
        if (root.TryGetProperty("prompt_order", out var orderEl) && orderEl.ValueKind == JsonValueKind.Array)
        {
            JsonElement? best = null;
            long bestChar = long.MinValue;
            foreach (var set in orderEl.EnumerateArray())
            {
                if (!set.TryGetProperty("order", out _)) continue;
                var cid = set.TryGetProperty("character_id", out var c) && c.TryGetInt64(out var v) ? v : 0;
                if (cid >= bestChar) { bestChar = cid; best = set; }
            }

            if (best is { } chosen)
            {
                foreach (var entry in chosen.GetProperty("order").EnumerateArray())
                {
                    var id = Str(entry, "identifier");
                    var enabled = !entry.TryGetProperty("enabled", out var en) || en.ValueKind != JsonValueKind.False;
                    if (prompts.ContainsKey(id)) ordered.Add((id, enabled));
                }
            }
        }

        var inOrder = ordered.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in allIds.Where(id => !inOrder.Contains(id)))
            ordered.Add((id, false));

        var modules = new List<PromptModule>
        {
            new()
            {
                Name = "# Не распределено",
                Content = "<!-- prompt:role=container; level=1; icon=▣; color=#51A9E8; description=Импортированные промпты без распределения -->",
                IsEnabled = true,
                SortOrder = 0
            }
        };
        var afterHistory = false;
        foreach (var (id, enabled) in ordered)
        {
            var p = prompts[id];
            if (p.TryGetProperty("marker", out var m) && m.ValueKind == JsonValueKind.True)
            {
                if (id == "chatHistory") afterHistory = true;
                continue;
            }

            var name = Str(p, "name");
            var role = Str(p, "role").ToLowerInvariant();
            if (role is not ("user" or "assistant")) role = "system";
            // 0 — в общий system, 1 — на глубину, 2 — перед историей, 3 — после истории (prefill)
            int position;
            if (p.TryGetProperty("injection_position", out var posEl) && posEl.TryGetInt32(out var rawPos) && rawPos is >= 0 and <= 3)
            {
                position = rawPos;
            }
            else
            {
                position = afterHistory ? 3 : (role != "system" ? 2 : 0);
            }

            var depth = position == 1 ? (int)Num(p, "injection_depth", 4) : 0;
            modules.Add(new PromptModule
            {
                Name = string.IsNullOrWhiteSpace(name) ? id : name.Trim(),
                Content = "<!-- prompt:level=2 -->\n" + Str(p, "content"),
                IsEnabled = enabled,
                SortOrder = modules.Count,
                Role = role,
                InjectionPosition = position,
                InjectionDepth = depth
            });
        }

        string logitBiasData = "[]";
        if (root.TryGetProperty("logit_bias", out var lbEl))
        {
            logitBiasData = lbEl.GetRawText();
        }

        var preset = new GenerationPreset
        {
            Name = Path.GetFileNameWithoutExtension(path),
            Temperature = Num(root, "temperature", 0.60),
            MaxTokens = (int)Num(root, "openai_max_tokens", Num(root, "max_tokens", 8192)),
            MaxContextTokens = (int)Num(root, "openai_max_context", Num(root, "max_context", 200000)),
            UncapContext = Bool(root, "uncap_context", true),
            SwipesPerGeneration = (int)Num(root, "swipes", Num(root, "n", 1)),
            StreamResponse = Bool(root, "stream", Bool(root, "streaming", false)),
            TopP = Num(root, "top_p", 0.90),
            FrequencyPenalty = Num(root, "frequency_penalty", 0.0),
            PresencePenalty = Num(root, "presence_penalty", 0.0),
            Seed = (long)Num(root, "seed", -1),
            CharacterNameInsertion = Str(root, "character_name_wrap", "(По умолчанию)"),
            ContinuePostfix = Str(root, "continue_postfix", "(Пробел)"),
            ContinuePrefill = Bool(root, "continue_prefill", false),
            MergeSystemMessages = Bool(root, "merge_system_messages", true),
            EnableTools = Bool(root, "enable_tools", false),
            InterleavedThinking = Str(root, "interleaved_thinking", "С момента последнего сообщения пользователя"),
            SendInlineMedia = Bool(root, "send_inline_media", false),
            InlineImageQuality = Str(root, "inline_image_quality", "Автоопределение"),
            RequestReasoning = Bool(root, "request_reasoning", false),
            ReasoningEffort = Str(root, "reasoning_effort", "Авто"),
            Verbosity = Str(root, "verbosity", "Auto"),
            LogitBiasData = logitBiasData
        };
        return new SillyTavernPresetImportResult(preset, modules);
    }

    private static string Str(JsonElement e, string name, string fallback = "") =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? (v.GetString() ?? fallback) : fallback;

    private static double Num(JsonElement e, string name, double fallback) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : fallback;

    private static bool Bool(JsonElement e, string name, bool fallback) =>
        e.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : fallback;
}
