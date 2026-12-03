using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using AiSupport.Api.AI.Embeddings;
using AiSupport.Api.AI.VectorStore;
using AiSupport.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.KnowledgeBase.Search;

// SEMANTIC SEARCH over an assistant's knowledge base: the "R" of RAG, on its own so it can be tested and tuned
// before an AI model writes answers from it (Phase 7).
//
//   question ──embed (as a QUERY)──► vector ──Qdrant: nearest chunks of this business + assistant──► chunk ids + scores
//            ──PostgreSQL: chunk text + file name (tenant filter again)──► ranked results
//
// Unlike keyword search, "Can I send my shoes back?" finds "Unworn shoes can be returned within 30 days".
public interface IKnowledgeSearchService
{
    // null = assistant not found (or another business's).
    Task<KnowledgeSearchResponse?> SearchAsync(Guid assistantId, KnowledgeSearchRequest request, CancellationToken cancellationToken);
}

public sealed class KnowledgeSearchService(AppDbContext db, ITextEmbedder embedder, IVectorStore vectors)
    : IKnowledgeSearchService
{
    public async Task<KnowledgeSearchResponse?> SearchAsync(
        Guid assistantId, KnowledgeSearchRequest request, CancellationToken cancellationToken)
    {
        if (!await db.Assistants.AnyAsync(a => a.Id == assistantId, cancellationToken))
            return null;

        var stopwatch = Stopwatch.StartNew();
        var queryVector = await embedder.EmbedQueryAsync(request.Query, cancellationToken);
        var hits = await vectors.SearchAsync(queryVector, new VectorSearchOptions(assistantId, request.Limit), cancellationToken);

        // Load the text for the hits. The tenant filter applies again here (defence in depth), and a hit without a row
        // (vectors orphaned by a failed cleanup, or a reprocess in flight) simply drops out.
        var ids = hits.Select(h => h.ChunkId).ToList();
        var rows = await db.DocumentChunks
            .Where(c => ids.Contains(c.Id))
            .Join(db.Documents, c => c.DocumentId, d => d.Id, (c, d) => new { c.Id, c.DocumentId, d.FileName, c.Index, c.Text })
            .ToDictionaryAsync(r => r.Id, cancellationToken);

        var results = hits
            .Where(h => rows.ContainsKey(h.ChunkId))
            .Select(h =>
            {
                var row = rows[h.ChunkId];
                return new KnowledgeSearchResult(row.Id, row.DocumentId, row.FileName, row.Index, MathF.Round(h.Score, 4), row.Text);
            })
            .ToList();

        return new KnowledgeSearchResponse(request.Query, stopwatch.ElapsedMilliseconds, results);
    }
}

public sealed record KnowledgeSearchRequest(
    [Required(ErrorMessage = "Query is required.")]
    [StringLength(500, ErrorMessage = "Query can be at most {1} characters.")]
    string Query,

    [Range(1, 20, ErrorMessage = "Limit must be between {1} and {2}.")]
    int Limit = 5);

// Score = cosine similarity between the question and the chunk (higher = closer in meaning).
public sealed record KnowledgeSearchResult(
    Guid ChunkId, Guid DocumentId, string FileName, int ChunkIndex, float Score, string Text);

public sealed record KnowledgeSearchResponse(string Query, long DurationMs, IReadOnlyList<KnowledgeSearchResult> Results);
