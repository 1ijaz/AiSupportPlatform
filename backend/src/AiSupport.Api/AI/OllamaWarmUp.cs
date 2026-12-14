using Microsoft.Extensions.Options;

namespace AiSupport.Api.AI;

// Loads the chat model into memory when the API starts, so the first customer of the day doesn't wait ~40 s for it.
// Ollama loads a model when it gets a request with no prompt, and keep_alive says how long to keep it there.
// Runs in the background and never fails startup: if Ollama isn't running yet, the first chat loads the model instead.
public sealed class OllamaWarmUp(
    IHttpClientFactory httpClientFactory, IOptions<AiSettings> options, ILogger<OllamaWarmUp> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.WarmUpOnStart)
            return;
        try
        {
            var http = httpClientFactory.CreateClient(OllamaHealthCheck.HttpClientName);
            var keepAlive = settings.KeepAliveMinutes > 0 ? $"{settings.KeepAliveMinutes}m" : "5m";
            var started = TimeProvider.System.GetTimestamp();
            using var response = await http.PostAsJsonAsync("api/generate", new { model = settings.ChatModel, keep_alive = keepAlive }, stoppingToken);
            response.EnsureSuccessStatusCode();
            logger.LogInformation("Chat model {Model} loaded in {Seconds:0.0} s (kept for {KeepAlive})",
                settings.ChatModel, TimeProvider.System.GetElapsedTime(started).TotalSeconds, keepAlive);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Couldn't preload the chat model ({Reason}); the first chat will load it.", ex.Message);
        }
    }
}
