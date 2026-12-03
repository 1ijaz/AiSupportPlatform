using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace AiSupport.Api.AI;

// A piece of IChatClient MIDDLEWARE. Microsoft.Extensions.AI builds a pipeline of chat clients, each
// wrapping the next (like ASP.NET Core middleware): logging → error translation → Ollama.
// This one turns provider-specific failures into AiUnavailableException, so everything above it is
// provider-neutral. The mapping itself lives in AiErrorTranslation.
public sealed class ErrorTranslatingChatClient(IChatClient innerClient) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (Exception ex) when (AiErrorTranslation.Translate(ex, cancellationToken) is { } translated)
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
            catch (Exception ex) when (AiErrorTranslation.Translate(ex, cancellationToken) is { } translated)
            {
                throw translated;
            }

            yield return enumerator.Current;
        }
    }
}
