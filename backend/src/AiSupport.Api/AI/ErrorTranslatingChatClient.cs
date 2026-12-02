using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using OllamaSharp.Models.Exceptions;

namespace AiSupport.Api.AI;

// A piece of IChatClient MIDDLEWARE. Microsoft.Extensions.AI builds a pipeline of chat clients, each
// wrapping the next (like ASP.NET Core middleware): logging → error translation → Ollama.
// This one turns provider-specific failures into AiUnavailableException, so everything above it is
// provider-neutral. It's the only class outside AiServiceRegistration that knows the word "Ollama".
public sealed class ErrorTranslatingChatClient(IChatClient innerClient) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (Exception ex) when (Translate(ex, cancellationToken) is { } translated)
        {
            throw translated;
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // C# doesn't allow "yield return" inside a try block that has a catch, so we drive the
        // enumerator by hand: only MoveNextAsync (where the network work happens) is inside the try.
        await using var enumerator = base.GetStreamingResponseAsync(messages, options, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            try
            {
                if (!await enumerator.MoveNextAsync())
                    yield break;
            }
            catch (Exception ex) when (Translate(ex, cancellationToken) is { } translated)
            {
                throw translated;
            }

            yield return enumerator.Current;
        }
    }

    private static AiUnavailableException? Translate(Exception ex, CancellationToken cancellationToken) => ex switch
    {
        // The caller cancelled (user pressed Stop / closed the tab): not an AI failure, let it through.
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
