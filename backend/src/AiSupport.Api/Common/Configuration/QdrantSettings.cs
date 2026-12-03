using System.ComponentModel.DataAnnotations;

namespace AiSupport.Api.Common.Configuration;

// Where to find Qdrant, our vector database (see docker-compose.yml).
// Bound from the "Qdrant" section in appsettings.json (options pattern, like CorsSettings).
//
// Qdrant exposes two APIs on two ports:
//   • REST (HttpPort 6333): simple JSON over HTTP, used here for the health check, plus the web dashboard.
//   • gRPC (GrpcPort 6334): binary protocol, faster for bulk vector upserts/searches; the
//     Qdrant.Client .NET package uses it in Phase 6.
public sealed class QdrantSettings
{
    public const string SectionName = "Qdrant";

    [Required]
    public string Host { get; init; } = "localhost";

    [Range(1, 65535)]
    public int HttpPort { get; init; } = 6333;

    [Range(1, 65535)]
    public int GrpcPort { get; init; } = 6334;

    // Not set locally (Qdrant runs without auth in Docker). Would come from user-secrets
    // or an environment variable for a secured/cloud Qdrant, never from appsettings.json.
    public string? ApiKey { get; init; }

    // The one collection holding every business's chunk vectors (tenants are separated by a payload filter).
    [Required, RegularExpression("^[a-z0-9_]+$")]
    public string CollectionName { get; init; } = "document_chunks";

    public Uri HttpUri => new($"http://{Host}:{HttpPort}");
}
