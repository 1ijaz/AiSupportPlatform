using System.Net.Http.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.AI;

// Is the AI usable? Two questions, because both fail often in local development:
//   1. Is the Ollama server running?               GET /api/tags answers
//   2. Have the configured models (chat + embedding) been downloaded?   they appear in that list
// Reported as DEGRADED (not Unhealthy) when either fails: logins, assistants etc. still work without AI,
// so the app isn't "down", just missing a feature. /health still returns 200 for Degraded.
public sealed class OllamaHealthCheck(IHttpClientFactory httpClientFactory, IOptions<AiSettings> options) : IHealthCheck
{
    public const string HttpClientName = "ollama";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        string[] models = [options.Value.ChatModel, options.Value.EmbeddingModel];
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            var tags = await client.GetFromJsonAsync<TagsResponse>("/api/tags", cancellationToken);
            var installed = tags?.Models?.Select(m => m.Name).ToList() ?? [];

            // "qwen3.5:2b" matches exactly; a tag-less name like "nomic-embed-text" is stored as "nomic-embed-text:latest".
            var missing = models.Where(model => !installed.Any(name =>
                string.Equals(name, model, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, $"{model}:latest", StringComparison.OrdinalIgnoreCase))).ToList();

            return missing.Count == 0
                ? HealthCheckResult.Healthy($"Ollama is running; models {string.Join(", ", models.Select(m => $"'{m}'"))} are available.")
                : HealthCheckResult.Degraded(
                    $"Ollama is running, but {string.Join(", ", missing.Select(m => $"'{m}'"))} " +
                    $"{(missing.Count == 1 ? "isn't" : "aren't")} downloaded. " +
                    $"Run: {string.Join(" and ", missing.Select(m => $"ollama pull {m}"))}");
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
