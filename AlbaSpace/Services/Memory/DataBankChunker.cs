using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

/// <summary>Разбивает документы Data-Bank на перекрывающиеся смысловые чанки, строит векторы и автокейворды.</summary>
public sealed class DataBankChunker
{
    private static readonly Regex ParagraphSplitRegex = new(@"\r?\n\s*\r?\n", RegexOptions.Compiled);
    private static readonly Regex SentenceSplitRegex = new(@"(?<=[\.\!\?])\s+", RegexOptions.Compiled);

    private readonly MemoryEmbeddingService _embeddings;

    public DataBankChunker(MemoryEmbeddingService embeddings)
    {
        _embeddings = embeddings;
    }

    public async Task<List<DataBankChunk>> BuildChunksAsync(
        DataBankDocument document,
        MemorySettings settings,
        ConnectionProfile? embeddingProfile,
        CancellationToken cancellationToken = default)
    {
        var chunkSize = Math.Clamp(settings.DataBankChunkSize, 200, 2400);
        var overlap = Math.Clamp(settings.DataBankChunkOverlap, 0, chunkSize / 2);
        var rawChunks = SplitText(document.Content, chunkSize, overlap);
        var result = new List<DataBankChunk>(rawChunks.Count);

        for (var i = 0; i < rawChunks.Count; i++)
        {
            var chunkText = rawChunks[i];
            var autoKw = KeywordRuleEngine.ExtractAutoKeywords(chunkText, 5);
            var combinedKeywords = string.IsNullOrWhiteSpace(document.Keywords)
                ? autoKw
                : (string.IsNullOrWhiteSpace(autoKw) ? document.Keywords.Trim() : $"{document.Keywords.Trim()}, {autoKw}");

            var indexInput = $"{document.Title}\n{chunkText}";
            var (vec, modelId) = await _embeddings.ComputeEmbeddingAsync(
                indexInput, settings, embeddingProfile, cancellationToken);

            result.Add(new DataBankChunk
            {
                DocumentId = document.Id,
                ChunkIndex = i,
                Content = chunkText,
                CompressedContent = ProgrammaticTextCompressor.Compress(chunkText, settings.CompressionLevel),
                Keywords = combinedKeywords,
                EmbeddingModel = modelId,
                EmbeddingBlob = MemoryEmbeddingService.SerializeVector(vec)
            });
        }

        return result;
    }

    public static List<string> SplitText(string? content, int chunkSize, int overlap)
    {
        var chunks = new List<string>();
        if (string.IsNullOrWhiteSpace(content))
            return chunks;

        var normalized = content.Trim();
        if (normalized.Length <= chunkSize)
        {
            chunks.Add(normalized);
            return chunks;
        }

        var units = new List<string>();
        foreach (var para in ParagraphSplitRegex.Split(normalized))
        {
            var trimmedPara = para.Trim();
            if (trimmedPara.Length == 0)
                continue;

            if (trimmedPara.Length <= chunkSize)
            {
                units.Add(trimmedPara);
                continue;
            }

            foreach (var sentence in SentenceSplitRegex.Split(trimmedPara))
            {
                var trimmedSent = sentence.Trim();
                if (trimmedSent.Length > 0)
                    units.Add(trimmedSent);
            }
        }

        var current = string.Empty;
        foreach (var unit in units)
        {
            if (unit.Length > chunkSize)
            {
                if (current.Length > 0)
                {
                    chunks.Add(current.Trim());
                    current = string.Empty;
                }

                var step = Math.Max(80, chunkSize - overlap);
                for (var pos = 0; pos < unit.Length; pos += step)
                {
                    var len = Math.Min(chunkSize, unit.Length - pos);
                    chunks.Add(unit.Substring(pos, len).Trim());
                    if (pos + len >= unit.Length)
                        break;
                }
                continue;
            }

            if (current.Length == 0)
            {
                current = unit;
            }
            else if (current.Length + 1 + unit.Length <= chunkSize)
            {
                current = current + "\n" + unit;
            }
            else
            {
                chunks.Add(current.Trim());
                var tail = overlap > 0 && current.Length > overlap
                    ? current[^overlap..].TrimStart()
                    : string.Empty;
                current = tail.Length > 0 ? tail + "\n" + unit : unit;
            }
        }

        if (current.Length > 0)
            chunks.Add(current.Trim());

        return chunks.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
    }
}
