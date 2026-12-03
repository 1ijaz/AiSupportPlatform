namespace AiSupport.Api.AI.VectorStore;

// A VECTOR DATABASE stores vectors and answers one question fast: "which stored vectors are closest to this one?"
// Comparing a question with every chunk one by one (as VectorMath does) is fine for 10 texts, hopeless for millions.
// Qdrant builds an HNSW graph (Hierarchical Navigable Small World): a layered "neighbours of neighbours" network
// it walks from a coarse layer down to a fine one, reaching the nearest vectors after visiting a tiny fraction of
// them. That's APPROXIMATE nearest-neighbour (ANN) search: occasionally it misses a true top match, in exchange for
// millisecond searches at scale.
//
// Each stored POINT = id + vector + PAYLOAD (a small JSON document). Ours carries business_id, assistant_id,
// document_id and chunk_index; the chunk's TEXT stays in PostgreSQL (single source of truth, and reading it there
// goes through the tenant filter a second time).
//
// TENANCY: implementations take the business from ITenantContext and apply it to EVERY call: stamped on every
// point written, required in every search/count/delete filter. Callers can't forget it, and can't pass the wrong
// one; with no tenant, every method refuses (fails closed), like the EF Core query filters.
public interface IVectorStore
{
    // Insert or replace (same ChunkId = replaced) the given chunk vectors for the current business.
    Task UpsertAsync(IReadOnlyList<ChunkVector> chunks, CancellationToken cancellationToken);

    // The current business's chunks closest to the query vector, best first.
    Task<IReadOnlyList<VectorSearchHit>> SearchAsync(
        ReadOnlyMemory<float> queryVector, VectorSearchOptions options, CancellationToken cancellationToken);

    // Makes the given chunks the document's ONLY vectors: upserts them, then deletes the document's other points.
    // In that order, a reprocessed document is never briefly unsearchable (old vectors serve until new ones exist).
    Task ReplaceDocumentAsync(Guid documentId, IReadOnlyList<ChunkVector> chunks, CancellationToken cancellationToken);

    Task DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken);

    Task DeleteAssistantAsync(Guid assistantId, CancellationToken cancellationToken);

    // Number of stored chunks for the current business, optionally for one document (diagnostics and tests).
    Task<long> CountAsync(Guid? documentId, CancellationToken cancellationToken);
}

public sealed record ChunkVector(Guid ChunkId, Guid AssistantId, Guid DocumentId, int ChunkIndex, ReadOnlyMemory<float> Vector);

// AssistantId null = search all of the business's documents. MinScore filters out weak matches (cosine similarity).
public sealed record VectorSearchOptions(Guid? AssistantId, int Limit = 5, float? MinScore = null);

public sealed record VectorSearchHit(Guid ChunkId, Guid AssistantId, Guid DocumentId, int ChunkIndex, float Score);
