using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using AiSupport.Api.AI;
using AiSupport.Api.AI.Embeddings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.Features.Diagnostics;

// A learning tool (6.2): send a question and a few texts, get back how similar each text is to the question.
// Try "Can I send my shoes back?" against "Unworn shoes can be returned within 30 days" and "We ship to Canada":
// the first scores far higher although it shares almost no words with the question. That gap is semantic search.
//
// Requires a signed-in user (fallback policy) because every call costs CPU time on the embedding model.
[ApiController]
[Route("api/diagnostics/similarity")]
public sealed class SimilarityController(ITextEmbedder embedder, IOptions<AiSettings> options) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<SimilarityResponse>> Compare(SimilarityRequest request, CancellationToken cancellationToken)
    {
        for (var i = 0; i < request.Texts.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(request.Texts[i]) || request.Texts[i].Length > SimilarityRequest.MaxTextLength)
                ModelState.AddModelError($"Texts[{i}]", $"Each text must be 1–{SimilarityRequest.MaxTextLength} characters.");
        }
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        var stopwatch = Stopwatch.StartNew();
        // Query and texts are embedded differently on purpose (task prefixes), exactly as search will do it.
        var query = await embedder.EmbedQueryAsync(request.Query, cancellationToken);
        var texts = await embedder.EmbedDocumentsAsync(request.Texts, cancellationToken);
        stopwatch.Stop();

        var results = request.Texts
            .Select((text, i) => new SimilarityResult(text, MathF.Round(VectorMath.CosineSimilarity(query.Span, texts[i].Span), 4)))
            .OrderByDescending(r => r.Score)
            .ToList();

        return new SimilarityResponse(
            options.Value.EmbeddingModel, embedder.Dimensions, stopwatch.ElapsedMilliseconds,
            [.. query.Span[..5].ToArray().Select(v => MathF.Round(v, 4))],
            results);
    }
}

public sealed record SimilarityRequest(
    [Required(ErrorMessage = "Query is required.")]
    [StringLength(SimilarityRequest.MaxTextLength, ErrorMessage = "Query can be at most {1} characters.")]
    string Query,

    [Required]
    [MinLength(1, ErrorMessage = "Send at least one text.")]
    [MaxLength(10, ErrorMessage = "Send at most {1} texts.")]
    IReadOnlyList<string> Texts)
{
    public const int MaxTextLength = 2000;
}

// QueryVectorPreview: the first 5 of the query's numbers, just to show what an embedding looks like.
public sealed record SimilarityResponse(
    string Model, int Dimensions, long DurationMs, IReadOnlyList<float> QueryVectorPreview, IReadOnlyList<SimilarityResult> Results);

public sealed record SimilarityResult(string Text, float Score);
