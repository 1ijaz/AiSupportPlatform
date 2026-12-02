using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using AiSupport.Api.AI;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;

namespace AiSupport.Api.Features.Chat;

// "Test my assistant": lets a signed-in business chat with its own assistant (draft or active) before
// customers can. Token required (fallback policy); another business's assistant id → 404.
[ApiController]
[Route("api/assistants/{assistantId:guid}/playground")]
public sealed class PlaygroundController(IAssistantChatService chat) : ControllerBase
{
    // POST /api/assistants/{id}/playground/chat
    // Waits for the WHOLE reply, then returns it as JSON. Simple, but on a CPU the user stares at a
    // spinner for many seconds. The streaming endpoint below fixes that.
    [HttpPost("chat")]
    [ProducesResponseType<PlaygroundChatResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<PlaygroundChatResponse>> Chat(
        Guid assistantId, PlaygroundChatRequest request, CancellationToken cancellationToken)
    {
        var conversation = await chat.BuildConversationAsync(assistantId, request.Messages, cancellationToken);
        if (conversation is null)
            return NotFound();

        return Ok(await chat.CompleteAsync(conversation, cancellationToken));
    }

    // POST /api/assistants/{id}/playground/chat/stream
    // SERVER-SENT EVENTS (SSE): one long HTTP response (Content-Type: text/event-stream) in which the server
    // writes small "data: {...}" events as tokens are generated. The browser shows text while the model is
    // still writing. One-way (server → client), plain HTTP, so it passes through proxies (incl. Vite's).
    //
    // Events: {"type":"delta","text":"..."}  → append to the reply
    //         {"type":"done", ...stats}       → finished
    //         {"type":"error","message":"..."} → failed after streaming had started
    [HttpPost("chat/stream")]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IResult> ChatStream(Guid assistantId, PlaygroundChatRequest request, CancellationToken cancellationToken)
    {
        var conversation = await chat.BuildConversationAsync(assistantId, request.Messages, cancellationToken);
        if (conversation is null)
            return TypedResults.NotFound();

        var stopwatch = Stopwatch.StartNew();
        var updates = chat.StreamAsync(conversation, cancellationToken).GetAsyncEnumerator(cancellationToken);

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

        return TypedResults.ServerSentEvents(Events(updates, hasFirst, stopwatch, cancellationToken));
    }

    private static async IAsyncEnumerable<SseItem<PlaygroundStreamEvent>> Events(
        IAsyncEnumerator<ChatResponseUpdate> updates, bool hasCurrent, Stopwatch stopwatch,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var _ = updates;
        string? model = null;
        UsageDetails? usage = null;

        while (hasCurrent)
        {
            var update = updates.Current;
            model ??= update.ModelId;
            foreach (var u in update.Contents.OfType<UsageContent>())
                usage = u.Details;   // the final update carries the token counts

            if (!string.IsNullOrEmpty(update.Text))
                yield return new SseItem<PlaygroundStreamEvent>(PlaygroundStreamEvent.Delta(update.Text));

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
                yield return new SseItem<PlaygroundStreamEvent>(PlaygroundStreamEvent.Error(error));
                yield break;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        yield return new SseItem<PlaygroundStreamEvent>(PlaygroundStreamEvent.Done(
            model, stopwatch.ElapsedMilliseconds, usage?.InputTokenCount, usage?.OutputTokenCount));
    }
}

// One SSE event payload, serialized as camelCase JSON in the "data:" line.
public sealed record PlaygroundStreamEvent(
    string Type, string? Text = null, string? Message = null,
    string? Model = null, long? DurationMs = null, long? InputTokens = null, long? OutputTokens = null)
{
    public static PlaygroundStreamEvent Delta(string text) => new("delta", Text: text);
    public static PlaygroundStreamEvent Error(string message) => new("error", Message: message);
    public static PlaygroundStreamEvent Done(string? model, long durationMs, long? inputTokens, long? outputTokens) =>
        new("done", Model: model, DurationMs: durationMs, InputTokens: inputTokens, OutputTokens: outputTokens);
}
