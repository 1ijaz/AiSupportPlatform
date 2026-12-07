using System.ComponentModel.DataAnnotations;
using AiSupport.Api.AI.Embeddings;
using AiSupport.Api.AI.VectorStore;
using AiSupport.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.AI.Retrieval;

// RETRIEVAL, the "R" of RAG (Retrieval-Augmented Generation): before the model answers, find the few pieces of the
// business's documents most likely to contain the answer, so they can be pasted into the prompt (7.2).
//
//   question ─embed as QUERY─► vector ─Qdrant: nearest chunks (this business, this assistant)─► top-k hits
//            ─drop hits below MinScore─► load their text from PostgreSQL (tenant filter again; orphans drop out)
//
// Two knobs, both measured on the sample evaluation set (samples/knowledge-base/eval-questions.json) rather than guessed:
//   TopK      how many chunks go into the prompt. More = better chance the answer is included, but a longer prompt
//             (slower on a CPU) and more irrelevant text for a small model to be distracted by.
//   MinScore  the similarity below which a chunk is treated as unrelated. Too low: off-topic text gets in and the
//             model may "answer" from it. Too high: real answers phrased differently get dropped.
//             Measured (tools/evaluate-rag.mjs): right chunks scored 0.55-0.86, but unanswerable questions still found
//             chunks at 0.52-0.71 ("Do you have a store in London?" matches the stores paragraph). No threshold
//             separates them, so MinScore (0.5) only drops clearly unrelated text; saying "I don't know" is the
//             prompt's job (7.2).
public sealed class RetrievalSettings
{
    public const string SectionName = "Ai:Retrieval";

    [Range(1, 20)]
    public int TopK { get; init; } = 4;

    [Range(0.0, 1.0)]
    public float MinScore { get; init; } = 0.5f;
}

// One retrieved piece of a document, with what's needed to quote it and to cite it.
public sealed record RetrievedChunk(Guid ChunkId, Guid DocumentId, string FileName, int ChunkIndex, float Score, string Text);

public interface IKnowledgeRetriever
{
    // What the assistant uses: the configured TopK, minus everything below MinScore. Can be empty ("nothing relevant").
    Task<IReadOnlyList<RetrievedChunk>> RetrieveAsync(Guid assistantId, string question, CancellationToken cancellationToken);

    // Raw search for debugging (Test search): any limit, optional minimum score.
    Task<IReadOnlyList<RetrievedChunk>> SearchAsync(
        Guid assistantId, string question, int limit, float? minScore, CancellationToken cancellationToken);

    RetrievalSettings Settings { get; }
}

// Scoped (uses the DbContext and the tenant-scoped vector store). Doesn't check that the assistant exists or belongs to
// the tenant: callers have done that; and even if they hadn't, both stores are filtered by the current business.
public sealed class KnowledgeRetriever(
    AppDbContext db, ITextEmbedder embedder, IVectorStore vectors, IOptions<RetrievalSettings> options) : IKnowledgeRetriever
{
    public RetrievalSettings Settings => options.Value;

    public Task<IReadOnlyList<RetrievedChunk>> RetrieveAsync(Guid assistantId, string question, CancellationToken cancellationToken) =>
        SearchAsync(assistantId, question, Settings.TopK, Settings.MinScore, cancellationToken);

    public async Task<IReadOnlyList<RetrievedChunk>> SearchAsync(
        Guid assistantId, string question, int limit, float? minScore, CancellationToken cancellationToken)
    {
        var queryVector = await embedder.EmbedQueryAsync(question, cancellationToken);
        var hits = await vectors.SearchAsync(queryVector, new VectorSearchOptions(assistantId, limit, minScore), cancellationToken);
        if (hits.Count == 0)
            return [];

        // The text lives in PostgreSQL. A hit without a row (vectors orphaned by a failed cleanup, or a reprocess in
        // flight) simply drops out.
        var ids = hits.Select(h => h.ChunkId).ToList();
        var rows = await db.DocumentChunks
            .Where(c => ids.Contains(c.Id))
            .Join(db.Documents, c => c.DocumentId, d => d.Id, (c, d) => new { c.Id, c.DocumentId, d.FileName, c.Index, c.Text })
            .ToDictionaryAsync(r => r.Id, cancellationToken);

        return hits
            .Where(h => rows.ContainsKey(h.ChunkId))
            .Select(h =>
            {
                var row = rows[h.ChunkId];
                return new RetrievedChunk(row.Id, row.DocumentId, row.FileName, row.Index, h.Score, row.Text);
            })
            .ToList();   // Qdrant already returns best first
    }
}
