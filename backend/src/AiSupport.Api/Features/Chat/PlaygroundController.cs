using AiSupport.Api.Features.Tools;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AiSupport.Api.Features.Chat;

// "Test my assistant": lets a signed-in business chat with its own assistant (draft or active) before
// customers can. Token required (fallback policy); another business's assistant id → 404.
[ApiController]
[Route("api/assistants/{assistantId:guid}/playground")]
[EnableRateLimiting(RateLimitPolicy)]   // 12.2: every message costs seconds of model time, so a tighter per-user budget
public sealed class PlaygroundController(IAssistantChatService chat) : ControllerBase
{
    public const string RateLimitPolicy = "playground";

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
        var prepared = await chat.BuildConversationAsync(assistantId, request.Messages, ToolChannel.Playground, cancellationToken);
        if (prepared is null)
            return NotFound();

        return Ok(await chat.CompleteAsync(prepared, cancellationToken));
    }

    // POST /api/assistants/{id}/playground/chat/stream
    // SERVER-SENT EVENTS (see ChatStreaming): the browser shows text while the model is still writing.
    // One-way (server → client), plain HTTP, so it passes through proxies (incl. Vite's).
    //
    // Events: {"type":"delta","text":"..."}  → append to the reply
    //         {"type":"done", ...stats, sources} → finished (sources = the excerpts the model was given)
    //         {"type":"error","message":"..."} → failed after streaming had started
    [HttpPost("chat/stream")]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IResult> ChatStream(Guid assistantId, PlaygroundChatRequest request, CancellationToken cancellationToken)
    {
        var prepared = await chat.BuildConversationAsync(assistantId, request.Messages, ToolChannel.Playground, cancellationToken);
        if (prepared is null)
            return TypedResults.NotFound();

        return await ChatStreaming.ToServerSentEventsAsync(chat.StreamAsync(prepared, cancellationToken),
            new ChatEventFactory<PlaygroundStreamEvent>(
                PlaygroundStreamEvent.Delta,
                PlaygroundStreamEvent.Error,
                s => PlaygroundStreamEvent.Done(
                    s.Model, s.DurationMs, s.InputTokens, s.OutputTokens, ChatSource.MarkCited(prepared.Sources, s.Text)))
            {
                Tool = PlaygroundStreamEvent.ToolCall,   // the business sees the tool's real name too
            },
            cancellationToken);
    }
}

// One SSE event payload, serialized as camelCase JSON in the "data:" line.
public sealed record PlaygroundStreamEvent(
    string Type, string? Text = null, string? Message = null,
    string? Model = null, long? DurationMs = null, long? InputTokens = null, long? OutputTokens = null,
    IReadOnlyList<ChatSource>? Sources = null, string? Tool = null)
{
    public static PlaygroundStreamEvent ToolCall(string name) => new("tool", Text: ToolLabels.For(name), Tool: name);
    public static PlaygroundStreamEvent Delta(string text) => new("delta", Text: text);
    public static PlaygroundStreamEvent Error(string message) => new("error", Message: message);
    public static PlaygroundStreamEvent Done(
        string? model, long durationMs, long? inputTokens, long? outputTokens, IReadOnlyList<ChatSource> sources) =>
        new("done", Model: model, DurationMs: durationMs, InputTokens: inputTokens, OutputTokens: outputTokens, Sources: sources);
}
