using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using AiSupport.Api.AI;
using Microsoft.Extensions.AI;

namespace AiSupport.Api.Features.Chat;

// Streams a model's reply as SERVER-SENT EVENTS (SSE): one long HTTP response (Content-Type: text/event-stream) in which
// the server writes small "data: {...}" events as tokens are generated. Shared by the playground and the public chat;
// each decides what its events look like (the public one hides model names, token counts and internal errors).
public static class ChatStreaming
{
    public static async Task<IResult> ToServerSentEventsAsync<TEvent>(
        IAsyncEnumerable<ChatResponseUpdate> stream, ChatEventFactory<TEvent> events, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var updates = stream.GetAsyncEnumerator(cancellationToken);

        // Wait for the FIRST update before committing to a 200 response. If Ollama is down or the model is
        // missing, AiUnavailableException is thrown HERE, while we can still answer 503 with ProblemDetails.
        // Once the first event is written, the status code is fixed at 200 and errors must travel as events.
        bool hasFirst;
        try
        {
            hasFirst = await updates.MoveNextAsync();
        }
        catch
        {
            await updates.DisposeAsync();
            throw;
        }

        return TypedResults.ServerSentEvents(Events(updates, hasFirst, events, stopwatch, cancellationToken));
    }

    private static async IAsyncEnumerable<SseItem<TEvent>> Events<TEvent>(
        IAsyncEnumerator<ChatResponseUpdate> updates, bool hasCurrent, ChatEventFactory<TEvent> events, Stopwatch stopwatch,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var _ = updates;
        string? model = null;
        UsageDetails? usage = null;
        var text = new StringBuilder();   // the whole answer, for the done event (citations)

        while (hasCurrent)
        {
            var update = updates.Current;
            model ??= update.ModelId;
            foreach (var u in update.Contents.OfType<UsageContent>())
                usage = u.Details;   // the final update carries the token counts

            if (!string.IsNullOrEmpty(update.Text))
            {
                text.Append(update.Text);
                yield return new SseItem<TEvent>(events.Delta(update.Text));
            }

            string? error = null;
            try
            {
                hasCurrent = await updates.MoveNextAsync();
            }
            catch (AiUnavailableException ex)
            {
                error = ex.Message;
                hasCurrent = false;
            }

            if (error is not null)
            {
                yield return new SseItem<TEvent>(events.Error(error));
                yield break;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        yield return new SseItem<TEvent>(events.Done(new ChatStreamSummary(
            model, stopwatch.ElapsedMilliseconds, usage?.InputTokenCount, usage?.OutputTokenCount, text.ToString())));
    }
}

// How one endpoint turns stream moments into its own event payloads.
public sealed record ChatEventFactory<TEvent>(
    Func<string, TEvent> Delta, Func<string, TEvent> Error, Func<ChatStreamSummary, TEvent> Done);

public sealed record ChatStreamSummary(string? Model, long DurationMs, long? InputTokens, long? OutputTokens, string Text);
