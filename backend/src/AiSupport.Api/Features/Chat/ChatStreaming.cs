using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using AiSupport.Api.AI;
using AiSupport.Api.Features.Tools;
using AiSupport.Api.Features.WebSearch;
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
        TEvent? startEvent = default;
        try
        {
            hasFirst = await updates.MoveNextAsync();
            // The model has started: now it's worth saving anything (8.1: the customer's message). Still before the 200,
            // so a failure here (database down) is an ordinary error response.
            if (events.Started is not null)
                startEvent = await events.Started();
        }
        catch
        {
            await updates.DisposeAsync();
            throw;
        }

        return TypedResults.ServerSentEvents(Events(updates, hasFirst, startEvent, events, stopwatch, cancellationToken));
    }

    private static async IAsyncEnumerable<SseItem<TEvent>> Events<TEvent>(
        IAsyncEnumerator<ChatResponseUpdate> updates, bool hasCurrent, TEvent? startEvent, ChatEventFactory<TEvent> events,
        Stopwatch stopwatch, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var _ = updates;
        string? model = null;
        UsageDetails? usage = null;
        var text = new StringBuilder();   // the whole answer, for the done event (citations) and Completed
        var toolNames = new Dictionary<string, string>();   // call id → tool name, to recognise results
        var webResults = new List<System.Text.Json.JsonElement>();   // what search_web returned (13.4: links)
        // Until proven otherwise, the stream was cut short: the client disconnected (Stop, closed tab) or something threw.
        var outcome = ChatStreamOutcome.Cancelled;
        try
        {
            if (startEvent is not null)
                yield return new SseItem<TEvent>(startEvent);

            while (hasCurrent)
            {
                var update = updates.Current;
                model ??= update.ModelId;
                foreach (var u in update.Contents.OfType<UsageContent>())
                    usage = u.Details;   // the final update carries the token counts

                // Phase 9: the model asked for a tool. FunctionInvokingChatClient passes the call through to us before it
                // runs the tool, so the client can show "Checking the order…" during the wait (a tool answer takes two
                // model calls, ~15–25 s on this CPU).
                // 10.3: a call that needs approval arrives as a ToolApprovalRequestContent instead; shown the same way.
                var calls = update.Contents.OfType<FunctionCallContent>()
                    .Concat(update.Contents.OfType<ToolApprovalRequestContent>().Select(r => r.ToolCall).OfType<FunctionCallContent>())
                    .ToList();
                // 10.2: a multi-step answer can say "I'll open a ticket now." BEFORE the call and then continue after it.
                // Without a break the two parts run together ("now.I've opened…"), so the stream inserts a paragraph.
                if (calls.Count > 0 && text.Length > 0 && !char.IsWhiteSpace(text[^1]))
                {
                    text.Append("\n\n");
                    yield return new SseItem<TEvent>(events.Delta("\n\n"));
                }
                if (events.Tool is not null)
                    foreach (var call in calls)
                        yield return new SseItem<TEvent>(events.Tool(call.Name));
                foreach (var call in calls)
                    toolNames[call.CallId] = call.Name;
                foreach (var result in update.Contents.OfType<FunctionResultContent>())
                    if (toolNames.GetValueOrDefault(result.CallId) == ToolNames.SearchWeb && result.Result is System.Text.Json.JsonElement json)
                        webResults.Add(json);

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
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    outcome = ChatStreamOutcome.Failed;   // unexpected: recorded as failed, then the error propagates
                    throw;
                }

                if (error is not null)
                {
                    outcome = ChatStreamOutcome.Failed;
                    yield return new SseItem<TEvent>(events.Error(error));
                    yield break;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            // 13.4: the answer used the web but the model left out the link (small models often do, despite the
            // instruction). The customer must be able to check where a price or spec came from, so it's added here.
            if (WebSearchTools.MissingSourceLine(webResults, text.ToString()) is { } sourceLine)
            {
                text.Append(sourceLine);
                yield return new SseItem<TEvent>(events.Delta(sourceLine));
            }

            outcome = ChatStreamOutcome.Completed;
            yield return new SseItem<TEvent>(events.Done(new ChatStreamSummary(
                model, stopwatch.ElapsedMilliseconds, usage?.InputTokenCount, usage?.OutputTokenCount, text.ToString())));
        }
        finally
        {
            // Runs however the stream ends, including when the client went away and ASP.NET Core stopped enumerating.
            // Not cancellable by the request: the request IS what was cancelled, and the partial answer still needs saving.
            if (events.Completed is not null)
                await events.Completed(new ChatStreamResult(outcome, text.ToString()));
        }
    }
}

// How one endpoint turns stream moments into its own event payloads.
public sealed record ChatEventFactory<TEvent>(
    Func<string, TEvent> Delta, Func<string, TEvent> Error, Func<ChatStreamSummary, TEvent> Done)
{
    // Optional: runs once the first token has arrived, before the response starts; its event (if any) is sent first.
    public Func<Task<TEvent?>>? Started { get; init; }

    // Optional: runs when the stream ends for ANY reason (done, failed, client gone), with the text generated so far.
    public Func<ChatStreamResult, Task>? Completed { get; init; }

    // Optional: the model called a tool (its name); the endpoint decides what to tell its client.
    public Func<string, TEvent>? Tool { get; init; }
}

public enum ChatStreamOutcome { Completed, Failed, Cancelled }

public sealed record ChatStreamResult(ChatStreamOutcome Outcome, string Text);

public sealed record ChatStreamSummary(string? Model, long DurationMs, long? InputTokens, long? OutputTokens, string Text);
