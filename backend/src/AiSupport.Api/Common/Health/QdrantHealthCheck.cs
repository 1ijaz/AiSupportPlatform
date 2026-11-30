using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AiSupport.Api.Common.Health;

// Probes Qdrant's built-in readiness endpoint (GET /readyz on the REST port).
// "Ready" means Qdrant has loaded its collections and can serve vector searches,
// which is exactly what the RAG chat (Phase 7) needs before answering a customer.
//
// HttpClient comes from IHttpClientFactory (named client "qdrant", configured in Program.cs).
// The factory pools connections. Creating `new HttpClient()` per call can exhaust sockets.
public sealed class QdrantHealthCheck(IHttpClientFactory httpClientFactory) : IHealthCheck
{
    public const string HttpClientName = "qdrant";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync("/readyz", cancellationToken);

            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy("Qdrant is ready.")
                : HealthCheckResult.Unhealthy($"Qdrant responded with HTTP {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return HealthCheckResult.Unhealthy("Qdrant is not reachable. Is the Docker container running?", ex);
        }
    }
}
