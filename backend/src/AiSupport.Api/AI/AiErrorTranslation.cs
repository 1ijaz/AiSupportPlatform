using OllamaSharp.Models.Exceptions;

namespace AiSupport.Api.AI;

// Shared by the chat and embedding middlewares: maps provider-specific failures to AiUnavailableException,
// or returns null for "not an AI failure, let it through". The only place that knows Ollama's exception types.
public static class AiErrorTranslation
{
    public static AiUnavailableException? Translate(Exception ex, CancellationToken cancellationToken) => ex switch
    {
        // The caller cancelled (user pressed Stop / closed the tab / app shutting down): not an AI failure.
        OperationCanceledException when cancellationToken.IsCancellationRequested => null,
        // HttpClient.Timeout elapsed (it surfaces as a TaskCanceledException without our token being cancelled).
        OperationCanceledException => new AiUnavailableException("The AI model took too long to answer.", ex),
        // Nothing listening on the Ollama port, DNS failure, connection reset...
        HttpRequestException => new AiUnavailableException("The AI service is not reachable. Is Ollama running?", ex),
        // Ollama answered with an error, e.g. "model 'x' not found, try pulling it first".
        OllamaException or ResponseError => new AiUnavailableException($"The AI service returned an error: {ex.Message}", ex),
        _ => null,
    };
}
