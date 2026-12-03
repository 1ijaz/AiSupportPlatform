using AiSupport.Api.Common.Configuration;
using Microsoft.Extensions.Options;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace AiSupport.Api.AI.VectorStore;

// Makes sure the collection exists, with the right vector size and payload indexes, before first use.
// Lazy (on first use) rather than at startup, so the API still starts, and serves everything not needing search,
// while the Qdrant container is down. After the first success it's a cheap boolean check.
public sealed class QdrantCollectionInitializer(
    QdrantClient client, IOptions<QdrantSettings> qdrantOptions, IOptions<AiSettings> aiOptions,
    ILogger<QdrantCollectionInitializer> logger)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile bool _ready;

    public string CollectionName => qdrantOptions.Value.CollectionName;

    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        if (_ready)
            return;

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_ready)
                return;

            var dimensions = (ulong)aiOptions.Value.EmbeddingDimensions;
            if (await client.CollectionExistsAsync(CollectionName, cancellationToken))
                await VerifyAsync(dimensions, cancellationToken);
            else
                await CreateAsync(dimensions, cancellationToken);

            _ready = true;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task CreateAsync(ulong dimensions, CancellationToken cancellationToken)
    {
        logger.LogInformation("Creating Qdrant collection {Collection} ({Dimensions} dimensions, cosine)", CollectionName, dimensions);

        // Distance.Cosine: Qdrant normalises vectors on insert and then uses the (cheaper) dot product.
        await client.CreateCollectionAsync(CollectionName,
            new VectorParams { Size = dimensions, Distance = Distance.Cosine }, cancellationToken: cancellationToken);

        // PAYLOAD INDEXES make filtering fast (like a database index). Without one, Qdrant checks the filter on every
        // candidate point. business_id is marked IS_TENANT: Qdrant then stores each tenant's points together, so a
        // search filtered to one business reads only that business's data.
        await client.CreatePayloadIndexAsync(CollectionName, VectorPayload.BusinessId, PayloadSchemaType.Uuid,
            new PayloadIndexParams { UuidIndexParams = new UuidIndexParams { IsTenant = true } },
            cancellationToken: cancellationToken);
        await client.CreatePayloadIndexAsync(CollectionName, VectorPayload.AssistantId, PayloadSchemaType.Uuid,
            cancellationToken: cancellationToken);
        await client.CreatePayloadIndexAsync(CollectionName, VectorPayload.DocumentId, PayloadSchemaType.Uuid,
            cancellationToken: cancellationToken);
    }

    // An existing collection built for another embedding model would hold vectors of another size: every upsert
    // would fail with a cryptic gRPC error. Say exactly what's wrong instead.
    private async Task VerifyAsync(ulong dimensions, CancellationToken cancellationToken)
    {
        var info = await client.GetCollectionInfoAsync(CollectionName, cancellationToken);
        var existing = info.Config.Params.VectorsConfig.Params;
        if (existing is null || existing.Size != dimensions || existing.Distance != Distance.Cosine)
            throw new InvalidOperationException(
                $"Qdrant collection '{CollectionName}' has vectors of size {existing?.Size} ({existing?.Distance}), but " +
                $"Ai:EmbeddingDimensions is {dimensions} (Cosine). The embedding model changed: delete the collection " +
                "(Qdrant dashboard) and reprocess the documents.");
    }
}

// Payload field names, shared by writer, filters and tests.
public static class VectorPayload
{
    public const string BusinessId = "business_id";
    public const string AssistantId = "assistant_id";
    public const string DocumentId = "document_id";
    public const string ChunkIndex = "chunk_index";
}
