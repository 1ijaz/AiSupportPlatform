using System.Collections.Concurrent;
using AiSupport.Api.AI;
using Microsoft.Extensions.AI;

namespace AiSupport.IntegrationTests.Infrastructure;

// Stands in for the real embedding model: instant and deterministic, no Ollama needed.
//
// A "bag of words" embedding: every word is hashed to one of the 768 positions and counted, then the vector is
// normalised. Texts sharing words get similar vectors, so search tests behave sensibly ("refund" finds the refund
// chunk), although unlike a real model it knows nothing about synonyms or meaning.
// The task prefixes ("search_document: ", "search_query: ") are ignored so they don't make everything look alike.
//
// Any input containing "[fail]" → AiUnavailableException, like Ollama being down.
// Every input is recorded, so tests can check what was sent (e.g. the prefixes).
public sealed class FakeEmbeddingGenerator(int dimensions = 768) : IEmbeddingGenerator<string, Embedding<float>>
{
    public ConcurrentQueue<string> Inputs { get; } = new();

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        var inputs = values.ToList();
        foreach (var input in inputs)
            Inputs.Enqueue(input);
        if (inputs.Any(i => i.Contains("[fail]")))
            throw new AiUnavailableException("The AI service is not reachable. Is Ollama running?");

        return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(inputs.Select(i => new Embedding<float>(Embed(i)))));
    }

    public float[] Embed(string text)
    {
        var vector = new float[dimensions];
        foreach (var word in Words(text))
            vector[StableHash(word) % dimensions] += 1;

        var length = MathF.Sqrt(vector.Sum(v => v * v));
        if (length == 0)
            vector[0] = length = 1;   // no words: an arbitrary but valid unit vector
        for (var i = 0; i < vector.Length; i++)
            vector[i] /= length;
        return vector;
    }

    private static IEnumerable<string> Words(string text) =>
        text.ToLowerInvariant()
            .Split([' ', '\n', '\t', '.', ',', '?', '!', ':', ';', '(', ')', '"'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("search_document" or "search_query"));

    // string.GetHashCode() is randomised per process; tests need the same vector every run.
    private static uint StableHash(string word)
    {
        var hash = 2166136261u;   // FNV-1a
        foreach (var c in word)
            hash = (hash ^ c) * 16777619u;
        return hash;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
