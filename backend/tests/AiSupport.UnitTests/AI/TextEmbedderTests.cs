using AiSupport.Api.AI;
using AiSupport.Api.AI.Embeddings;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AiSupport.UnitTests.AI;

public sealed class TextEmbedderTests
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // Records every request; returns vectors whose first number is the input's position across all calls.
    private sealed class RecordingGenerator(int dimensions, int dropResults = 0) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public List<List<string>> Calls { get; } = [];

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
        {
            var inputs = values.ToList();
            var offset = Calls.Sum(c => c.Count);
            Calls.Add(inputs);
            var vectors = inputs.Skip(dropResults).Select((_, i) =>
            {
                var v = new float[dimensions];
                v[0] = offset + i;
                return new Embedding<float>(v);
            });
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(vectors));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static TextEmbedder Embedder(IEmbeddingGenerator<string, Embedding<float>> generator, int dimensions = 8) =>
        new(generator, Options.Create(new AiSettings
        {
            ChatModel = "chat",
            EmbeddingModel = "embed",
            EmbeddingDimensions = dimensions,
            EmbeddingDocumentPrefix = "search_document: ",
            EmbeddingQueryPrefix = "search_query: ",
        }));

    [Fact]
    public async Task Documents_and_queries_get_their_own_task_prefix()
    {
        var generator = new RecordingGenerator(8);
        var embedder = Embedder(generator);

        await embedder.EmbedDocumentsAsync(["Returns within 30 days."], _ct);
        await embedder.EmbedQueryAsync("Can I return shoes?", _ct);

        Assert.Equal("search_document: Returns within 30 days.", Assert.Single(generator.Calls[0]));
        Assert.Equal("search_query: Can I return shoes?", Assert.Single(generator.Calls[1]));
    }

    [Fact]
    public async Task Many_texts_are_sent_in_batches_and_come_back_in_order()
    {
        var generator = new RecordingGenerator(8);
        var texts = Enumerable.Range(0, 40).Select(i => $"chunk {i}").ToList();

        var vectors = await Embedder(generator).EmbedDocumentsAsync(texts, _ct);

        Assert.Equal([16, 16, 8], generator.Calls.Select(c => c.Count));
        Assert.Equal(Enumerable.Range(0, 40).Select(i => (float)i), vectors.Select(v => v.Span[0]));
    }

    [Fact]
    public async Task No_texts_means_no_calls()
    {
        var generator = new RecordingGenerator(8);

        Assert.Empty(await Embedder(generator).EmbedDocumentsAsync([], _ct));
        Assert.Empty(generator.Calls);
    }

    [Fact]
    public async Task Vectors_of_an_unexpected_size_are_rejected()
    {
        var embedder = Embedder(new RecordingGenerator(dimensions: 384), dimensions: 768);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => embedder.EmbedQueryAsync("hi", _ct));

        Assert.Contains("384-dimensional", ex.Message);
        Assert.Contains("Ai:EmbeddingDimensions is 768", ex.Message);
    }

    [Fact]
    public async Task A_missing_embedding_is_rejected()
    {
        var embedder = Embedder(new RecordingGenerator(8, dropResults: 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() => embedder.EmbedDocumentsAsync(["a", "b"], _ct));
    }
}
