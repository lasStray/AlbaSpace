using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

/// <summary>
/// Гибридный векторный движок для RAG:
/// 1) Из коробки работает встроенный локальный 256-мерный семантический векторизатор (RU/EN стемминг + биграммы + символьные n-граммы).
/// 2) При выборе OpenAI-совместимого API вызывает /embeddings с автоматическим fallback на локальный вектор.
/// </summary>
public sealed class MemoryEmbeddingService
{
    public const string LocalModelId = "local-hybrid-256";
    private const int LocalDimensions = 256;

    private static readonly Regex TokenRegex = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        // Русские служебные слова
        "и", "в", "во", "не", "что", "он", "на", "я", "с", "со", "как", "а", "то", "все", "она", "так", "его", "но",
        "да", "ты", "к", "у", "же", "вы", "за", "бы", "по", "только", "ее", "её", "мне", "было", "вот", "от", "меня",
        "еще", "ещё", "нет", "о", "из", "ему", "теперь", "когда", "даже", "ну", "вдруг", "ли", "если", "уже", "или",
        "ни", "быть", "был", "него", "до", "вас", "нибудь", "опять", "уж", "вам", "ведь", "там", "потом", "себя",
        "ничего", "ей", "может", "они", "тут", "где", "есть", "надо", "ней", "для", "мы", "тебя", "их", "чем", "была",
        "сам", "чтоб", "без", "будто", "чего", "раз", "тоже", "себе", "под", "будет", "ж", "тогда", "кто", "этот",
        "того", "потому", "этого", "какой", "совсем", "ним", "здесь", "этом", "один", "почти", "мой", "тем", "чтобы",
        "нее", "неё", "сейчас", "были", "куда", "зачем", "всех", "никогда", "можно", "при", "наконец", "два", "об",
        "другой", "хоть", "после", "над", "больше", "тот", "через", "эти", "нас", "про", "всего", "них", "какая",
        "много", "разве", "три", "эту", "моя", "впрочем", "хорошо", "свою", "этой", "перед", "иногда", "лучше", "чуть",
        "том", "нельзя", "такой", "им", "более", "всегда", "конечно", "всю", "между", "это", "также", "очень", "просто",
        // Английские служебные слова
        "the", "and", "for", "that", "with", "this", "from", "you", "your", "are", "was", "were", "have", "has", "had",
        "but", "not", "they", "their", "them", "she", "her", "his", "him", "its", "about", "into", "out", "just", "like",
        "then", "than", "when", "what", "where", "which", "while", "who", "will", "would", "could", "should", "there",
        "here", "been", "being", "some", "more", "very", "also", "only", "over", "back", "down", "after", "before"
    };

    private static readonly string[] RussianSuffixes =
    {
        "иями", "ями", "ами", "ого", "его", "ому", "ему", "ыми", "ими", "ость", "ение", "ание", "ться", "ется", "ются",
        "ился", "ался", "елся", "ного", "ной", "ную", "ные", "ных", "ным", "ать", "ять", "ить", "еть", "овать", "евать",
        "ий", "ый", "ой", "ая", "яя", "ое", "ее", "ые", "ие", "ов", "ев", "ей", "ам", "ям", "ах", "ях", "ом", "ем",
        "ую", "юю", "им", "ым", "их", "ых", "ал", "ял", "ил", "ел", "ла", "ло", "ли", "ет", "ут", "ют", "ит", "ат", "ят",
        "а", "я", "о", "е", "у", "ю", "ы", "и", "ь", "й"
    };

    private static readonly string[] EnglishSuffixes =
    {
        "ation", "ition", "ment", "ness", "able", "ible", "ings", "ing", "ied", "ies", "ed", "er", "es", "ly", "s"
    };

    private readonly LlmClientService _llm;

    public MemoryEmbeddingService(LlmClientService llm)
    {
        _llm = llm;
    }

    public async Task<(float[] Vector, string ModelId)> ComputeEmbeddingAsync(
        string text,
        MemorySettings settings,
        ConnectionProfile? embeddingProfile,
        CancellationToken cancellationToken = default)
    {
        if (settings.EmbeddingMode == EmbeddingProviderMode.OpenAiCompatibleApi &&
            embeddingProfile is not null &&
            !string.IsNullOrWhiteSpace(embeddingProfile.BaseUrl) &&
            !string.IsNullOrWhiteSpace(text))
        {
            try
            {
                var model = string.IsNullOrWhiteSpace(settings.EmbeddingModelOverride)
                    ? embeddingProfile.ModelName
                    : settings.EmbeddingModelOverride;
                var vectors = await _llm.GetEmbeddingsAsync(embeddingProfile, new[] { text }, model, cancellationToken);
                if (vectors.Count > 0 && vectors[0].Length >= 16)
                {
                    var normalized = NormalizeL2(vectors[0]);
                    return (normalized, $"api:{model?.Trim()}");
                }
            }
            catch
            {
                // При недоступности внешнего эндпоинта плавно откатываемся на локальный вектор.
            }
        }

        return (ComputeLocalHybridVector(text), LocalModelId);
    }

    public static float[] ComputeLocalHybridVector(string? text)
    {
        var vec = new float[LocalDimensions];
        if (string.IsNullOrWhiteSpace(text))
            return vec;

        var stems = TokenizeAndStem(text);
        if (stems.Count == 0)
            return vec;

        var termFreq = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var stem in stems)
            termFreq[stem] = termFreq.TryGetValue(stem, out var count) ? count + 1 : 1;

        // 1. Взвешенные униграммы стеммов (основная семантика и имена собственные)
        foreach (var (stem, count) in termFreq)
        {
            var tfWeight = (float)(1.0 + Math.Log(count));
            var lengthBoost = stem.Length >= 5 ? 1.25f : 1.0f;
            ProjectFeature(vec, "w:" + stem, tfWeight * lengthBoost * 1.4f);

            // 2. Символьные 3-граммы и 4-граммы для морфологии, опечаток и корней
            if (stem.Length >= 4)
            {
                var padded = $"^{stem}$";
                for (var i = 0; i <= padded.Length - 3; i++)
                    ProjectFeature(vec, "g3:" + padded.Substring(i, 3), 0.42f * tfWeight);
                for (var i = 0; i <= padded.Length - 4; i++)
                    ProjectFeature(vec, "g4:" + padded.Substring(i, 4), 0.55f * tfWeight);
            }
        }

        // 3. Биграммы соседних стеммов (сохраняют контекстные связки вроде "северная башня", "алый орден")
        for (var i = 0; i < stems.Count - 1; i++)
        {
            ProjectFeature(vec, "bi:" + stems[i] + "_" + stems[i + 1], 1.1f);
        }

        return NormalizeL2(vec);
    }

    public static double ComputeLexicalOverlap(string queryText, string targetText)
    {
        var queryTokens = TokenizeAndStem(queryText).ToHashSet(StringComparer.Ordinal);
        if (queryTokens.Count == 0)
            return 0;

        var targetTokens = TokenizeAndStem(targetText);
        if (targetTokens.Count == 0)
            return 0;

        var targetFreq = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var token in targetTokens)
            targetFreq[token] = targetFreq.TryGetValue(token, out var c) ? c + 1 : 1;

        double score = 0;
        double maxPossible = 0;
        const double k1 = 1.4;
        const double b = 0.65;
        var lengthNorm = 1.0 - b + b * Math.Min(3.0, targetTokens.Count / 36.0);

        foreach (var q in queryTokens)
        {
            var termWeight = q.Length >= 6 ? 1.35 : (q.Length >= 4 ? 1.0 : 0.65);
            maxPossible += termWeight;

            if (targetFreq.TryGetValue(q, out var tf))
            {
                var bm25Tf = (tf * (k1 + 1.0)) / (tf + k1 * lengthNorm);
                score += termWeight * Math.Min(1.0, bm25Tf / 1.45);
            }
        }

        return maxPossible <= 0 ? 0 : Math.Clamp(score / maxPossible, 0, 1);
    }

    public static double CosineSimilarity(float[]? a, float[]? b)
    {
        if (a is null || b is null || a.Length == 0 || a.Length != b.Length)
            return 0;

        double dot = 0;
        double normA = 0;
        double normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var va = a[i];
            var vb = b[i];
            dot += va * vb;
            normA += va * va;
            normB += vb * vb;
        }

        if (normA <= 1e-12 || normB <= 1e-12)
            return 0;

        return Math.Clamp(dot / Math.Sqrt(normA * normB), -1.0, 1.0);
    }

    public static byte[] SerializeVector(float[] vector)
    {
        if (vector.Length == 0)
            return Array.Empty<byte>();

        var bytes = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public static float[]? DeserializeVector(byte[]? blob)
    {
        if (blob is null || blob.Length < sizeof(float) || blob.Length % sizeof(float) != 0)
            return null;

        var floats = new float[blob.Length / sizeof(float)];
        Buffer.BlockCopy(blob, 0, floats, 0, blob.Length);
        return floats;
    }

    public static List<string> TokenizeAndStem(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
            return result;

        foreach (Match m in TokenRegex.Matches(text))
        {
            var raw = m.Value.ToLowerInvariant().Replace('ё', 'е');
            if (raw.Length < 2 || StopWords.Contains(raw))
                continue;

            var stemmed = StemWord(raw);
            if (stemmed.Length >= 2 && !StopWords.Contains(stemmed))
                result.Add(stemmed);
        }

        return result;
    }

    public static string StemWord(string lowerWord)
    {
        if (lowerWord.Length <= 3)
            return lowerWord;

        var isCyrillic = lowerWord[0] is >= 'а' and <= 'я';
        var suffixes = isCyrillic ? RussianSuffixes : EnglishSuffixes;
        foreach (var suffix in suffixes)
        {
            if (lowerWord.Length - suffix.Length >= 3 && lowerWord.EndsWith(suffix, StringComparison.Ordinal))
                return lowerWord[..^suffix.Length];
        }

        return lowerWord;
    }

    private static void ProjectFeature(float[] vec, string feature, float weight)
    {
        var h1 = Fnv1a32(feature, 2166136261u);
        var h2 = Fnv1a32(feature, 0x9E3779B9u);

        var idx1 = (int)(h1 % LocalDimensions);
        var sign1 = ((h1 >> 16) & 1) == 0 ? 1f : -1f;
        vec[idx1] += sign1 * weight;

        var idx2 = (int)(h2 % LocalDimensions);
        var sign2 = ((h2 >> 17) & 1) == 0 ? 1f : -1f;
        vec[idx2] += sign2 * weight * 0.5f;
    }

    private static uint Fnv1a32(string value, uint seed)
    {
        var hash = seed;
        foreach (var ch in value)
        {
            hash ^= ch;
            hash *= 16777619u;
        }
        return hash;
    }

    private static float[] NormalizeL2(float[] vector)
    {
        double sumSq = 0;
        for (var i = 0; i < vector.Length; i++)
            sumSq += vector[i] * vector[i];

        if (sumSq <= 1e-12)
            return vector;

        var inv = (float)(1.0 / Math.Sqrt(sumSq));
        var normalized = new float[vector.Length];
        for (var i = 0; i < vector.Length; i++)
            normalized[i] = vector[i] * inv;
        return normalized;
    }
}
