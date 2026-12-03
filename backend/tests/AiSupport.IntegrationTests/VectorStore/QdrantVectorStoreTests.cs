using AiSupport.Api.AI;
using AiSupport.Api.AI.VectorStore;
using AiSupport.Api.Common.Configuration;
using AiSupport.Api.Common.Tenancy;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace AiSupport.IntegrationTests.VectorStore;

// IVectorStore against a real Qdrant container. Vectors come from the bag-of-words fake embedder, so texts sharing
// words are "close". Every test uses fresh business ids, so tests never see each other's points.
public sealed class QdrantVectorStoreTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private ChunkVector Chunk(Guid assistantId, Guid documentId, int index, string text) =>
        new(Guid.CreateVersion7(), assistantId, documentId, index, api.FakeEmbeddings.Embed(text));

    private async Task<T> AsTenantAsync<T>(Guid businessId, Func<IVectorStore, Task<T>> action)
    {
        await using var scope = api.CreateTenantScope(businessId);
        return await action(scope.ServiceProvider.GetRequiredService<IVectorStore>());
    }

    private Task AsTenantAsync(Guid businessId, Func<IVectorStore, Task> action) =>
        AsTenantAsync(businessId, async store => { await action(store); return true; });

    private float[] Query(string text) => api.FakeEmbeddings.Embed(text);

    [Fact]
    public async Task Collection_is_created_with_the_embedding_size_cosine_distance_and_payload_indexes()
    {
        await AsTenantAsync(Guid.NewGuid(), store => store.CountAsync(null, _ct));   // first use creates it

        var client = api.Services.GetRequiredService<QdrantClient>();
        var info = await client.GetCollectionInfoAsync("document_chunks", _ct);
        Assert.Equal(768ul, info.Config.Params.VectorsConfig.Params.Size);
        Assert.Equal(Distance.Cosine, info.Config.Params.VectorsConfig.Params.Distance);
        Assert.Equal(PayloadSchemaType.Uuid, info.PayloadSchema[VectorPayload.BusinessId].DataType);
        Assert.True(info.PayloadSchema[VectorPayload.BusinessId].Params.UuidIndexParams.IsTenant);
        Assert.Contains(VectorPayload.AssistantId, info.PayloadSchema.Keys);
        Assert.Contains(VectorPayload.DocumentId, info.PayloadSchema.Keys);
    }

    [Fact]
    public async Task Search_returns_the_closest_chunks_first_with_their_metadata()
    {
        var business = Guid.NewGuid();
        var assistant = Guid.NewGuid();
        var document = Guid.NewGuid();
        var refund = Chunk(assistant, document, 1, "Refunds are paid within 5 business days to the original card.");
        await AsTenantAsync(business, store => store.UpsertAsync([
            Chunk(assistant, document, 0, "We ship to Canada and the United States."),
            refund,
            Chunk(assistant, document, 2, "Our store opens at 9am on weekdays."),
        ], _ct));

        var hits = await AsTenantAsync(business, store =>
            store.SearchAsync(Query("when are refunds paid"), new VectorSearchOptions(null, Limit: 2), _ct));

        Assert.Equal(2, hits.Count);
        Assert.Equal(new VectorSearchHit(refund.ChunkId, assistant, document, 1, hits[0].Score), hits[0]);
        Assert.True(hits[0].Score > hits[1].Score);
    }

    [Fact]
    public async Task A_business_never_finds_another_business_chunks()
    {
        var (businessA, businessB) = (Guid.NewGuid(), Guid.NewGuid());
        const string text = "Secret supplier price list for winter boots.";
        await AsTenantAsync(businessA, store => store.UpsertAsync([Chunk(Guid.NewGuid(), Guid.NewGuid(), 0, text)], _ct));

        // B searches with the EXACT same text (a perfect match) and still finds nothing of A's.
        var hitsB = await AsTenantAsync(businessB, store => store.SearchAsync(Query(text), new VectorSearchOptions(null), _ct));
        var hitsA = await AsTenantAsync(businessA, store => store.SearchAsync(Query(text), new VectorSearchOptions(null), _ct));

        Assert.Empty(hitsB);
        Assert.Single(hitsA);
        Assert.Equal(1f, hitsA[0].Score, 3);   // identical vectors: cosine similarity 1
    }

    [Fact]
    public async Task Search_can_be_limited_to_one_assistant()
    {
        var business = Guid.NewGuid();
        var (sales, support) = (Guid.NewGuid(), Guid.NewGuid());
        await AsTenantAsync(business, store => store.UpsertAsync([
            Chunk(sales, Guid.NewGuid(), 0, "Returns are accepted within 30 days."),
            Chunk(support, Guid.NewGuid(), 0, "Returns need the original receipt."),
        ], _ct));

        var hits = await AsTenantAsync(business, store =>
            store.SearchAsync(Query("returns"), new VectorSearchOptions(support), _ct));

        Assert.Equal(support, Assert.Single(hits).AssistantId);
    }

    [Fact]
    public async Task MinScore_drops_weak_matches()
    {
        var business = Guid.NewGuid();
        var assistant = Guid.NewGuid();
        var giftCards = Chunk(assistant, Guid.NewGuid(), 0, "Gift cards never expire.");
        await AsTenantAsync(business, store => store.UpsertAsync([
            giftCards,
            Chunk(assistant, Guid.NewGuid(), 0, "Parking is free behind the store."),
        ], _ct));

        var hits = await AsTenantAsync(business, store =>
            store.SearchAsync(Query("do gift cards expire"), new VectorSearchOptions(null, MinScore: 0.5f), _ct));

        var hit = Assert.Single(hits);
        Assert.Equal(giftCards.ChunkId, hit.ChunkId);
        Assert.True(hit.Score >= 0.5f);
    }

    [Fact]
    public async Task Upserting_the_same_chunk_id_replaces_it()
    {
        var business = Guid.NewGuid();
        var chunk = Chunk(Guid.NewGuid(), Guid.NewGuid(), 0, "Old text about sizes.");
        await AsTenantAsync(business, store => store.UpsertAsync([chunk], _ct));

        await AsTenantAsync(business, store => store.UpsertAsync([chunk with { Vector = Query("New text about colours.") }], _ct));

        Assert.Equal(1, await AsTenantAsync(business, store => store.CountAsync(chunk.DocumentId, _ct)));
        var hit = Assert.Single(await AsTenantAsync(business, store =>
            store.SearchAsync(Query("New text about colours."), new VectorSearchOptions(null), _ct)));
        Assert.Equal(1f, hit.Score, 3);
    }

    [Fact]
    public async Task Deleting_a_document_removes_only_its_chunks_and_only_for_the_owner()
    {
        var (owner, other) = (Guid.NewGuid(), Guid.NewGuid());
        var assistant = Guid.NewGuid();
        var (doomed, kept) = (Guid.NewGuid(), Guid.NewGuid());
        await AsTenantAsync(owner, store => store.UpsertAsync([
            Chunk(assistant, doomed, 0, "a b c"), Chunk(assistant, doomed, 1, "d e f"), Chunk(assistant, kept, 0, "g h i"),
        ], _ct));

        await AsTenantAsync(other, store => store.DeleteDocumentAsync(doomed, _ct));   // not theirs: no effect
        Assert.Equal(2, await AsTenantAsync(owner, store => store.CountAsync(doomed, _ct)));

        await AsTenantAsync(owner, store => store.DeleteDocumentAsync(doomed, _ct));
        Assert.Equal(0, await AsTenantAsync(owner, store => store.CountAsync(doomed, _ct)));
        Assert.Equal(1, await AsTenantAsync(owner, store => store.CountAsync(null, _ct)));
    }

    [Fact]
    public async Task Deleting_an_assistant_removes_all_its_chunks()
    {
        var business = Guid.NewGuid();
        var (gone, stays) = (Guid.NewGuid(), Guid.NewGuid());
        await AsTenantAsync(business, store => store.UpsertAsync([
            Chunk(gone, Guid.NewGuid(), 0, "x"), Chunk(gone, Guid.NewGuid(), 0, "y"), Chunk(stays, Guid.NewGuid(), 0, "z"),
        ], _ct));

        await AsTenantAsync(business, store => store.DeleteAssistantAsync(gone, _ct));

        var remaining = await AsTenantAsync(business, store => store.SearchAsync(Query("x y z"), new VectorSearchOptions(null), _ct));
        Assert.Equal(stays, Assert.Single(remaining).AssistantId);
    }

    [Fact]
    public async Task Without_a_tenant_the_store_refuses_to_work()
    {
        await using var scope = api.Services.CreateAsyncScope();   // no RunAs, no HTTP user
        var store = scope.ServiceProvider.GetRequiredService<IVectorStore>();

        await Assert.ThrowsAsync<TenantViolationException>(() =>
            store.SearchAsync(Query("anything"), new VectorSearchOptions(null), _ct));
        await Assert.ThrowsAsync<TenantViolationException>(() => store.DeleteDocumentAsync(Guid.NewGuid(), _ct));
    }

    [Fact]
    public async Task A_collection_built_for_another_vector_size_is_reported_clearly()
    {
        var client = api.Services.GetRequiredService<QdrantClient>();
        var name = $"wrong_size_{Guid.NewGuid():N}";
        await client.CreateCollectionAsync(name, new VectorParams { Size = 384, Distance = Distance.Cosine }, cancellationToken: _ct);
        var initializer = new QdrantCollectionInitializer(client,
            Options.Create(new QdrantSettings { CollectionName = name }),
            Options.Create(new AiSettings { ChatModel = "c", EmbeddingModel = "e", EmbeddingDimensions = 768 }),
            NullLogger<QdrantCollectionInitializer>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => initializer.EnsureAsync(_ct));

        Assert.Contains("size 384", ex.Message);
        Assert.Contains("Ai:EmbeddingDimensions is 768", ex.Message);
        await client.DeleteCollectionAsync(name, cancellationToken: _ct);
    }

    [Fact]
    public async Task Qdrant_being_down_becomes_AiUnavailableException()
    {
        using var deadClient = new QdrantClient("127.0.0.1", port: 1);
        var initializer = new QdrantCollectionInitializer(deadClient,
            Options.Create(new QdrantSettings()),
            Options.Create(new AiSettings { ChatModel = "c", EmbeddingModel = "e" }),
            NullLogger<QdrantCollectionInitializer>.Instance);
        var store = new QdrantVectorStore(deadClient, initializer, new FixedTenant(Guid.NewGuid()));

        var ex = await Assert.ThrowsAsync<AiUnavailableException>(() =>
            store.SearchAsync(Query("anything"), new VectorSearchOptions(null), _ct));

        Assert.Contains("Qdrant", ex.Message);
    }

    private sealed class FixedTenant(Guid businessId) : ITenantContext
    {
        public Guid? BusinessId => businessId;
    }
}
