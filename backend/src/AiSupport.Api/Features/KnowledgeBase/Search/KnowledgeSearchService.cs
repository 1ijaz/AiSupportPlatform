using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using AiSupport.Api.AI.Retrieval;
using AiSupport.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.KnowledgeBase.Search;

// SEMANTIC SEARCH over an assistant's knowledge base, as a debugging tool: "what would my assistant find for this
// question?" It shows the raw ranking (no minimum score) and marks which results the assistant would actually use
// when answering (score ≥ Ai:Retrieval:MinScore and within the top Ai:Retrieval:TopK). The retrieval itself lives in
// AI/Retrieval/KnowledgeRetriever, shared with the chat.
public interface IKnowledgeSearchService
{
    // null = assistant not found (or another business's).
    Task<KnowledgeSearchResponse?> SearchAsync(Guid assistantId, KnowledgeSearchRequest request, CancellationToken cancellationToken);
}

public sealed class KnowledgeSearchService(AppDbContext db, IKnowledgeRetriever retriever) : IKnowledgeSearchService
{
    public async Task<KnowledgeSearchResponse?> SearchAsync(
        Guid assistantId, KnowledgeSearchRequest request, CancellationToken cancellationToken)
    {
        if (!await db.Assistants.AnyAsync(a => a.Id == assistantId, cancellationToken))
            return null;

        var stopwatch = Stopwatch.StartNew();
        var chunks = await retriever.SearchAsync(assistantId, request.Query, request.Limit, minScore: null, cancellationToken);
        var settings = retriever.Settings;

        var results = chunks
            .Select((c, rank) => new KnowledgeSearchResult(
                c.ChunkId, c.DocumentId, c.FileName, c.ChunkIndex, MathF.Round(c.Score, 4), c.Text,
                UsedForAnswers: rank < settings.TopK && c.Score >= settings.MinScore))
            .ToList();

        return new KnowledgeSearchResponse(request.Query, stopwatch.ElapsedMilliseconds, settings.TopK, settings.MinScore, results);
    }
}

public sealed record KnowledgeSearchRequest(
    [Required(ErrorMessage = "Query is required.")]
    [StringLength(500, ErrorMessage = "Query can be at most {1} characters.")]
    string Query,

    [Range(1, 20, ErrorMessage = "Limit must be between {1} and {2}.")]
    int Limit = 5);

// Score = cosine similarity between the question and the chunk (higher = closer in meaning).
// UsedForAnswers = this chunk would be given to the AI when a customer asks this question.
public sealed record KnowledgeSearchResult(
    Guid ChunkId, Guid DocumentId, string FileName, int ChunkIndex, float Score, string Text, bool UsedForAnswers);

public sealed record KnowledgeSearchResponse(
    string Query, long DurationMs, int TopK, float MinScore, IReadOnlyList<KnowledgeSearchResult> Results);
