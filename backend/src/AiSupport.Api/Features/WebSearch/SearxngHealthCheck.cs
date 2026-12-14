using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AiSupport.Api.Features.WebSearch;

// SearXNG answers GET /healthz with 200 "OK" when it's up. Registered as DEGRADED on failure (like Ollama): without web
// search, everything else still works; assistants that search the web just say the search is unavailable.
public sealed class SearxngHealthCheck(IHttpClientFactory httpClientFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient(SearxngWebSearchClient.HttpClientName);
            using var response = await client.GetAsync("healthz", cancellationToken);
            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy("SearXNG is ready.")
                : HealthCheckResult.Degraded($"SearXNG responded with HTTP {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return HealthCheckResult.Degraded("SearXNG is not reachable (docker compose up -d). Web search is unavailable.", ex);
        }
    }
}
