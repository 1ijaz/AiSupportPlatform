using AiSupport.Api.Common.Tenancy;
using Grpc.Core;
using Qdrant.Client;
using Qdrant.Client.Grpc;
using static Qdrant.Client.Grpc.Conditions;

namespace AiSupport.Api.AI.VectorStore;

// IVectorStore on Qdrant, over gRPC (Qdrant.Client). Scoped: it belongs to one tenant (ITenantContext).
public sealed class QdrantVectorStore(
    QdrantClient client, QdrantCollectionInitializer collection, ITenantContext tenant) : IVectorStore
{
    public async Task UpsertAsync(IReadOnlyList<ChunkVector> chunks, CancellationToken cancellationToken)
    {
        if (chunks.Count == 0)
            return;

        var businessId = RequireTenant().ToString();
        var points = chunks.Select(c => new PointStruct
        {
            Id = c.ChunkId,
            Vectors = c.Vector.ToArray(),
            Payload =
            {
                [VectorPayload.BusinessId] = businessId,   // always the current tenant, never a caller-supplied value
                [VectorPayload.AssistantId] = c.AssistantId.ToString(),
                [VectorPayload.DocumentId] = c.DocumentId.ToString(),
                [VectorPayload.ChunkIndex] = c.ChunkIndex,
            },
        }).ToList();

        // wait: true = return only once the points are searchable, so "Ready" really means ready.
        await RunAsync(ct => client.UpsertAsync(collection.CollectionName, points, wait: true, cancellationToken: ct),
            cancellationToken);
    }

    public async Task<IReadOnlyList<VectorSearchHit>> SearchAsync(
        ReadOnlyMemory<float> queryVector, VectorSearchOptions options, CancellationToken cancellationToken)
    {
        var filter = TenantFilter();
        if (options.AssistantId is { } assistantId)
            filter &= MatchKeyword(VectorPayload.AssistantId, assistantId.ToString());
        var points = await RunAsync(ct => client.QueryAsync(collection.CollectionName,
            query: queryVector.ToArray(),
            filter: filter,
            scoreThreshold: options.MinScore,
            limit: (ulong)Math.Clamp(options.Limit, 1, 100),
            payloadSelector: true,
            cancellationToken: ct), cancellationToken);

        return points.Select(p => new VectorSearchHit(
            Guid.Parse(p.Id.Uuid),
            Guid.Parse(p.Payload[VectorPayload.AssistantId].StringValue),
            Guid.Parse(p.Payload[VectorPayload.DocumentId].StringValue),
            (int)p.Payload[VectorPayload.ChunkIndex].IntegerValue,
            p.Score)).ToList();
    }

    public async Task ReplaceDocumentAsync(Guid documentId, IReadOnlyList<ChunkVector> chunks, CancellationToken cancellationToken)
    {
        if (chunks.Any(c => c.DocumentId != documentId))
            throw new ArgumentException("Every chunk must belong to the document being replaced.", nameof(chunks));

        await UpsertAsync(chunks, cancellationToken);

        var stale = TenantFilter() & MatchKeyword(VectorPayload.DocumentId, documentId.ToString());
        if (chunks.Count > 0)
            stale &= !HasId(chunks.Select(c => c.ChunkId).ToList());   // everything of this document except the new points
        await DeleteAsync(stale, cancellationToken);
    }

    public Task DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken) =>
        DeleteAsync(TenantFilter() & MatchKeyword(VectorPayload.DocumentId, documentId.ToString()), cancellationToken);

    public Task DeleteAssistantAsync(Guid assistantId, CancellationToken cancellationToken) =>
        DeleteAsync(TenantFilter() & MatchKeyword(VectorPayload.AssistantId, assistantId.ToString()), cancellationToken);

    public Task<long> CountAsync(Guid? documentId, CancellationToken cancellationToken)
    {
        var filter = TenantFilter();
        if (documentId is { } id)
            filter &= MatchKeyword(VectorPayload.DocumentId, id.ToString());
        return RunAsync(async ct => (long)await client.CountAsync(collection.CollectionName, filter, exact: true,
            cancellationToken: ct), cancellationToken);
    }

    private Task DeleteAsync(Filter filter, CancellationToken cancellationToken) =>
        RunAsync(ct => client.DeleteAsync(collection.CollectionName, filter, wait: true, cancellationToken: ct),
            cancellationToken);

    // Every filter starts here: the current business, or nothing at all.
    private Filter TenantFilter() => MatchKeyword(VectorPayload.BusinessId, RequireTenant().ToString());

    private Guid RequireTenant() =>
        tenant.BusinessId ?? throw new TenantViolationException("Vector store used without a tenant.");

    // Ensures the collection, runs the call, and turns "Qdrant isn't there" into the app's 503 exception.
    private async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            await collection.EnsureAsync(cancellationToken);
            return await call(cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            throw new AiUnavailableException("The knowledge search service (Qdrant) is not reachable. Is the Docker container running?", ex);
        }
    }
}
