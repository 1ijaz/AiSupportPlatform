using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AiSupport.Api.Common.Health;

// The default /health response is just the word "Healthy" or "Unhealthy".
// This writer returns JSON with the status of EACH dependency, so you can see at a
// glance which part of the stack is down, e.g. "postgres: Healthy, qdrant: Unhealthy".
// Later, "ollama" joins this list (Phase 4).
public static class HealthResponseWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static Task WriteJson(HttpContext context, HealthReport report)
    {
        // Error details (exception messages) only in Development: in production, health
        // endpoints are often public, and messages can reveal hostnames or config.
        var showDetails = context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment();

        var body = new
        {
            status = report.Status.ToString(),
            totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds),
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString(),
                durationMs = Math.Round(entry.Value.Duration.TotalMilliseconds),
                description = entry.Value.Description,
                error = showDetails ? entry.Value.Exception?.Message : null,
            }),
        };

        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(JsonSerializer.Serialize(body, JsonOptions));
    }
}
