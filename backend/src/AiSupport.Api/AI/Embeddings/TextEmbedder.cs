using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.AI.Embeddings;

// EMBEDDINGS: an embedding model turns a piece of text into a fixed-length list of numbers (a vector; 768 of them
// for nomic-embed-text) such that texts with similar MEANING get vectors pointing in similar directions.
// "Can I send my shoes back?" and "Unworn shoes can be returned within 30 days" share almost no words, yet their
// vectors are close. That's what lets RAG find the right paragraph for a question.
//
// This service is our app's vocabulary on top of M.E.AI's IEmbeddingGenerator: it knows the difference between
// embedding a stored DOCUMENT chunk and a user's QUERY (task prefixes), batches requests, and checks the vector size.
public interface ITextEmbedder
{
    // Embeds chunks of documents for storage. Returns one vector per input, in the same order.
    Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedDocumentsAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken);

    // Embeds a user's question for searching.
    Task<ReadOnlyMemory<float>> EmbedQueryAsync(string text, CancellationToken cancellationToken);

    int Dimensions { get; }
}

public sealed class TextEmbedder(IEmbeddingGenerator<string, Embedding<float>> generator, IOptions<AiSettings> options)
    : ITextEmbedder
{
    // How many texts go to Ollama in one request. Bigger batches are a little faster per text, but one request
    // then takes longer, and a 300-chunk document shouldn't be a single multi-minute HTTP call.
    public const int BatchSize = 16;

    private readonly AiSettings _settings = options.Value;

    public int Dimensions => _settings.EmbeddingDimensions;

    public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedDocumentsAsync(
        IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        var vectors = new List<ReadOnlyMemory<float>>(texts.Count);
        foreach (var batch in texts.Chunk(BatchSize))
            vectors.AddRange(await GenerateAsync(batch.Select(t => _settings.EmbeddingDocumentPrefix + t).ToList(), cancellationToken));
        return vectors;
    }

    public async Task<ReadOnlyMemory<float>> EmbedQueryAsync(string text, CancellationToken cancellationToken) =>
        (await GenerateAsync([_settings.EmbeddingQueryPrefix + text], cancellationToken))[0];

    private async Task<IReadOnlyList<ReadOnlyMemory<float>>> GenerateAsync(List<string> inputs, CancellationToken cancellationToken)
    {
        var embeddings = await generator.GenerateAsync(inputs, cancellationToken: cancellationToken);

        // Fail loudly on a misconfiguration (e.g. EmbeddingModel changed without EmbeddingDimensions): storing vectors
        // of the wrong size would make the vector database reject them, or worse, compare apples with oranges.
        if (embeddings.Count != inputs.Count)
            throw new InvalidOperationException($"Asked for {inputs.Count} embeddings, received {embeddings.Count}.");
        var wrong = embeddings.FirstOrDefault(e => e.Vector.Length != Dimensions);
        if (wrong is not null)
            throw new InvalidOperationException(
                $"The embedding model returned {wrong.Vector.Length}-dimensional vectors, but Ai:EmbeddingDimensions is {Dimensions}.");

        return embeddings.Select(e => e.Vector).ToList();
    }
}
