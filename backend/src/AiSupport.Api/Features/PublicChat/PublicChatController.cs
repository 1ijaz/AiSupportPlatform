using System.ComponentModel.DataAnnotations;
using AiSupport.Api.AI;
using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Chat;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.PublicChat;

// The CUSTOMER-FACING chat: anonymous visitors talk to a business's ACTIVE assistant, identified by its public key
// (22 characters, 128 random bits: unguessable, so it can be shared in a link or a website widget).
//
// Security model, because this is the first endpoint where strangers trigger AI work:
//   - No token, so no tenant from claims. The assistant is found by its public key WITHOUT the tenant filter (the one
//     justified bypass here), then the request acts for that business (TenantContext.RunAs), so everything after it
//     (assistant details, documents, vectors) goes through the normal tenant filters.
//   - Drafts (inactive) and unknown keys look the same: 404, nothing revealed.
//   - Rate limited per IP (RateLimiting:PublicChatRequestsPerMinute): every message costs real CPU time.
//   - Answers expose only what a customer should see: no model name, no token counts, no internal error text, no
//     document ids or scores, never the system prompt (it's built server-side; clients can't send system messages).
[ApiController]
[AllowAnonymous]
[Route("api/public/assistants/{publicKey}")]
public sealed class PublicChatController(
    AppDbContext db, TenantContext tenant, IAssistantChatService chat, ILogger<PublicChatController> logger) : ControllerBase
{
    public const string RateLimitPolicy = "public-chat";
    public const string UnavailableMessage = "The assistant is temporarily unavailable. Please try again in a few minutes.";

    // GET /api/public/assistants/{publicKey}: what the chat page shows before the first message.
    [HttpGet]
    [ProducesResponseType<PublicAssistantResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicAssistantResponse>> Get(string publicKey, CancellationToken cancellationToken)
    {
        var assistant = await FindActiveAsync(publicKey, cancellationToken);
        if (assistant is null)
            return NotFound();

        var businessName = await db.Businesses.Select(b => b.Name).SingleAsync(cancellationToken);   // tenant-filtered
        return new PublicAssistantResponse(assistant.Name, assistant.WelcomeMessage, businessName);
    }

    // POST /api/public/assistants/{publicKey}/chat/stream: same SSE protocol as the playground, customer-safe events:
    //   {"type":"delta","text":"..."} · {"type":"done","sources":[{"fileName":"faq.pdf","numbers":[1]}]} · {"type":"error","message":"..."}
    [HttpPost("chat/stream")]
    [EnableRateLimiting(RateLimitPolicy)]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IResult> ChatStream(string publicKey, PublicChatRequest request, CancellationToken cancellationToken)
    {
        var assistant = await FindActiveAsync(publicKey, cancellationToken);
        if (assistant is null)
            return TypedResults.NotFound();

        try
        {
            var prepared = await chat.BuildConversationAsync(assistant.Id, request.Messages, cancellationToken);
            if (prepared is null)
                return TypedResults.NotFound();   // deleted in between

            return await ChatStreaming.ToServerSentEventsAsync(chat.StreamAsync(prepared, cancellationToken),
                new ChatEventFactory<PublicChatEvent>(
                    text => new PublicChatEvent("delta", Text: text),
                    _ => new PublicChatEvent("error", Message: UnavailableMessage),
                    s => new PublicChatEvent("done", Sources: CitedFiles(prepared.Sources, s.Text))),
                cancellationToken);
        }
        catch (AiUnavailableException ex)
        {
            // The internal reason ("Is Ollama running?") is for the business and the logs, not for customers.
            logger.LogWarning(ex, "AI unavailable for the public chat of assistant {AssistantId}", assistant.Id);
            return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Assistant unavailable", detail: UnavailableMessage);
        }
    }

    // Customers see only the documents the answer CITED, one entry per file with the numbers used in the text
    // ("faq.pdf [1, 3]"). Retrieved-but-unused excerpts would suggest sources the answer didn't rely on.
    private static List<PublicChatSource> CitedFiles(IReadOnlyList<ChatSource> sources, string answer) =>
        ChatSource.MarkCited(sources, answer)
            .Where(s => s.Cited)
            .GroupBy(s => s.FileName)
            .Select(g => new PublicChatSource(g.Key, g.Select(s => s.Number).Order().ToList()))
            .ToList();

    // The ONLY tenant-filter bypass reachable anonymously: lookup by the unguessable public key, active assistants only,
    // returning just what's needed. Then the rest of the request runs as that business.
    private async Task<ActiveAssistant?> FindActiveAsync(string publicKey, CancellationToken cancellationToken)
    {
        // Malformed keys: 404 without touching the database. (Checked here, not with a route constraint: a request
        // that matches no route would fall through to the "sign in required" fallback and answer 401.)
        if (publicKey.Length != Assistant.PublicKeyLength || !publicKey.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
            return null;

        var assistant = await db.Assistants
            .IgnoreQueryFilters(["Tenant"])
            .Where(a => a.PublicKey == publicKey && a.IsActive)
            .Select(a => new ActiveAssistant(a.Id, a.BusinessId, a.Name, a.WelcomeMessage))
            .SingleOrDefaultAsync(cancellationToken);
        if (assistant is not null)
            tenant.RunAs(assistant.BusinessId);
        return assistant;
    }

    private sealed record ActiveAssistant(Guid Id, Guid BusinessId, string Name, string WelcomeMessage);
}

public sealed record PublicAssistantResponse(string Name, string WelcomeMessage, string BusinessName);

// Same shape and limits as the playground: the client keeps the conversation and resends it (nothing is stored yet).
public sealed record PublicChatRequest(
    [Required]
    [MinLength(1, ErrorMessage = "Send at least one message.")]
    [MaxLength(ChatLimits.MaxMessages, ErrorMessage = "A conversation can have at most {1} messages.")]
    IReadOnlyList<ChatTurn> Messages);

public sealed record PublicChatSource(string FileName, IReadOnlyList<int> Numbers);

public sealed record PublicChatEvent(
    string Type, string? Text = null, string? Message = null, IReadOnlyList<PublicChatSource>? Sources = null);
