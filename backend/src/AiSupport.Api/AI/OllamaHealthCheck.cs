using System.Net.Http.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.AI;

// Is the AI usable? Two questions, because both fail often in local development:
//   1. Is the Ollama server running?               GET /api/tags answers
//   2. Has the configured model been downloaded?   it appears in that list
// Reported as DEGRADED (not Unhealthy) when either fails: logins, assistants etc. still work without AI,
// so the app isn't "down", just missing a feature. /health still returns 200 for Degraded.
public sealed class OllamaHealthCheck(IHttpClientFactory httpClientFactory, IOptions<AiSettings> options) : IHealthCheck
{
    public const string HttpClientName = "ollama";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var model = options.Value.ChatModel;
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            var tags = await client.GetFromJsonAsync<TagsResponse>("/api/tags", cancellationToken);
            var installed = tags?.Models?.Select(m => m.Name).ToList() ?? [];

            // "qwen3.5:2b" matches exactly; a tag-less name like "llama3" is stored as "llama3:latest".
            var found = installed.Any(name =>
                string.Equals(name, model, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, $"{model}:latest", StringComparison.OrdinalIgnoreCase));

            return found
                ? HealthCheckResult.Healthy($"Ollama is running; model '{model}' is available.")
                : HealthCheckResult.Degraded(
                    $"Ollama is running, but model '{model}' isn't downloaded. Run: ollama pull {model}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return HealthCheckResult.Degraded("Ollama is not reachable. Start it, or check Ai:OllamaEndpoint.", ex);
        }
    }

    // Just the part of Ollama's /api/tags response we need.
    private sealed record TagsResponse(List<ModelInfo>? Models);
    private sealed record ModelInfo(string Name);
}
