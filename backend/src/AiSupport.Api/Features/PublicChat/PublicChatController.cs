using System.ComponentModel.DataAnnotations;
using AiSupport.Api.AI;
using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Chat;
using AiSupport.Api.Features.Conversations;
using AiSupport.Api.Features.Tools;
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
//     (assistant details, documents, vectors, conversations) goes through the normal tenant filters.
//   - Drafts (inactive) and unknown keys look the same: 404, nothing revealed.
//   - Rate limited per IP (RateLimiting:PublicChatRequestsPerMinute): every message costs real CPU time.
//   - Answers expose only what a customer should see: no model name, no token counts, no internal error text, no
//     document ids or scores, never the system prompt (it's built server-side; clients can't send system messages).
//   - Phase 8: conversations are STORED. The client sends only its new message (+ the conversation id and its secret
//     access token); the history in the prompt comes from the database, so it can't be forged.
[ApiController]
[AllowAnonymous]
[Route("api/public/assistants/{publicKey}")]
public sealed class PublicChatController(
    AppDbContext db, TenantContext tenant, IAssistantChatService chat, IConversationStore conversations,
    ILogger<PublicChatController> logger) : ControllerBase
{
    public const string RateLimitPolicy = "public-chat";
    public const string UnavailableMessage = "The assistant is temporarily unavailable. Please try again in a few minutes.";
    public const string AccessTokenHeader = "X-Conversation-Token";

    // How many earlier messages go into the prompt. Every one is re-read by the model on every turn (costly on a CPU),
    // and old turns matter less; 10 = the last 5 exchanges.
    public const int HistoryMessages = 10;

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

    // GET /api/public/assistants/{publicKey}/conversations/{id} with header X-Conversation-Token: the transcript, so a
    // customer who reloads the page sees their conversation again. Wrong id or token → 404.
    [HttpGet("conversations/{conversationId:guid}")]
    [ProducesResponseType<PublicConversationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicConversationResponse>> GetConversation(
        string publicKey, Guid conversationId, [FromHeader(Name = AccessTokenHeader)] string? accessToken,
        CancellationToken cancellationToken)
    {
        var assistant = await FindActiveAsync(publicKey, cancellationToken);
        if (assistant is null)
            return NotFound();
        var conversation = await conversations.FindForCustomerAsync(assistant.Id, conversationId, accessToken, cancellationToken);
        if (conversation is null)
            return NotFound();

        var messages = await conversations.MessagesAsync(conversation.Id, cancellationToken);
        // 10.3: a refund decision is still to be posted here, so the page keeps checking for it.
        var awaitingApproval = await db.RefundRequests.AnyAsync(
            r => r.ConversationId == conversation.Id && r.ResumedAtUtc == null, cancellationToken);
        return new PublicConversationResponse(conversation.Id, awaitingApproval, messages
            .Select(m => new PublicMessage(
                m.Role == MessageRole.Customer ? "user" : "assistant", m.Content, m.Outcome?.ToString(),
                GroupByFile(m.Sources.Select(s => (s.FileName, s.Number)))))
            .ToList());
    }

    // POST /api/public/assistants/{publicKey}/chat/stream: same SSE protocol as the playground, customer-safe events:
    //   {"type":"start","conversationId":"…","conversationToken":"…"}   first; the token only when a conversation starts
    //   {"type":"delta","text":"..."} · {"type":"done","sources":[{"fileName":"faq.pdf","numbers":[1]}]} · {"type":"error","message":"..."}
    [HttpPost("chat/stream")]
    [EnableRateLimiting(RateLimitPolicy)]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IResult> ChatStream(string publicKey, PublicChatRequest request, CancellationToken cancellationToken)
    {
        var assistant = await FindActiveAsync(publicKey, cancellationToken);
        if (assistant is null)
            return TypedResults.NotFound();

        Conversation? conversation = null;
        var history = new List<ChatTurn>();
        if (request.ConversationId is { } conversationId)
        {
            conversation = await conversations.FindForCustomerAsync(
                assistant.Id, conversationId, request.ConversationToken, cancellationToken);
            if (conversation is null)
                return TypedResults.NotFound();
            if (conversation.IsFull)
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conversation full",
                    detail: "This conversation is full. Please start a new conversation.");
            history.AddRange(await conversations.RecentHistoryAsync(conversation.Id, HistoryMessages, cancellationToken));
        }
        history.Add(new ChatTurn("user", request.Message));

        try
        {
            var prepared = await chat.BuildConversationAsync(assistant.Id, history, ToolChannel.CustomerChat, cancellationToken);
            if (prepared is null)
                return TypedResults.NotFound();   // deleted in between
            // A continued conversation is known now, so its memory (10.2) is available from the first model call.
            prepared.ToolContext.ConversationId = conversation?.Id;

            return await ChatStreaming.ToServerSentEventsAsync(chat.StreamAsync(prepared, cancellationToken),
                new ChatEventFactory<PublicChatEvent>(
                    text => new PublicChatEvent("delta", Text: text),
                    _ => new PublicChatEvent("error", Message: UnavailableMessage),
                    s => new PublicChatEvent("done", Sources: CitedFiles(prepared.Sources, s.Text),
                        AwaitingApproval: prepared.ToolContext.AwaitingApproval ? true : null))
                {
                    // The model has started answering: store the customer's message (and start the conversation).
                    // Not earlier: if the AI is down (503), nothing half-done is left behind.
                    Started = async () =>
                    {
                        (conversation, var newToken) = await conversations.SaveCustomerMessageAsync(
                            conversation, assistant.Id, request.Message, cancellationToken);
                        prepared.ToolContext.ConversationId = conversation.Id;   // before any tool runs
                        return new PublicChatEvent("start", ConversationId: conversation.Id, ConversationToken: newToken);
                    },
                    // A label only ("Checking the order"): tool names and arguments are internals.
                    Tool = name => new PublicChatEvent("tool", Text: ToolLabels.For(name)),
                    // However the stream ended, store what the customer saw.
                    Completed = result => SaveReplyAsync(conversation!, result, prepared.Sources),
                },
                cancellationToken);
        }
        catch (AiUnavailableException ex)
        {
            // The internal reason ("Is Ollama running?") is for the business and the logs, not for customers.
            logger.LogWarning(ex, "AI unavailable for the public chat of assistant {AssistantId}", assistant.Id);
            return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Assistant unavailable", detail: UnavailableMessage);
        }
        catch (ConversationBusyException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conversation busy", detail: ex.Message);
        }
    }

    private async Task SaveReplyAsync(Conversation conversation, ChatStreamResult result, IReadOnlyList<ChatSource> sources)
    {
        var outcome = result.Outcome switch
        {
            ChatStreamOutcome.Completed => MessageOutcome.Completed,
            ChatStreamOutcome.Failed => MessageOutcome.Failed,
            _ => MessageOutcome.Stopped,
        };
        var cited = ChatSource.MarkCited(sources, result.Text)
            .Where(s => s.Cited)
            .Select(s => new MessageSource(s.Number, s.DocumentId, s.FileName, s.ChunkIndex, s.Score))
            .ToList();
        try
        {
            // CancellationToken.None on purpose: when the customer pressed Stop, the request token is already cancelled,
            // but the partial answer must still be saved.
            await conversations.SaveAssistantMessageAsync(conversation, result.Text, outcome, cited, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The response has already been sent; all we can do is log. The conversation stays consistent (the next
            // message gets the next sequence number).
            logger.LogError(ex, "Could not save the assistant's reply in conversation {ConversationId}", conversation.Id);
        }
    }

    // Customers see only the documents the answer CITED, one entry per file with the numbers used in the text
    // ("faq.pdf [1, 3]"). Retrieved-but-unused excerpts would suggest sources the answer didn't rely on.
    private static List<PublicChatSource> CitedFiles(IReadOnlyList<ChatSource> sources, string answer) =>
        GroupByFile(ChatSource.MarkCited(sources, answer).Where(s => s.Cited).Select(s => (s.FileName, s.Number)));

    private static List<PublicChatSource> GroupByFile(IEnumerable<(string FileName, int Number)> sources) =>
        sources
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

// Only the NEW message: the server keeps the history (8.1). Omit the conversation fields to start a new conversation.
public sealed record PublicChatRequest(
    [Required(ErrorMessage = "Message text is required.")]
    [StringLength(ChatLimits.MaxMessageLength, ErrorMessage = "A message can be at most {1} characters.")]
    string Message,
    Guid? ConversationId = null,
    [StringLength(100)] string? ConversationToken = null);

public sealed record PublicChatSource(string FileName, IReadOnlyList<int> Numbers);

public sealed record PublicChatEvent(
    string Type, string? Text = null, string? Message = null, IReadOnlyList<PublicChatSource>? Sources = null,
    Guid? ConversationId = null, string? ConversationToken = null, bool? AwaitingApproval = null);

// AwaitingApproval (10.3): a refund in this conversation waits for the team; its answer will be added here.
public sealed record PublicConversationResponse(Guid Id, bool AwaitingApproval, IReadOnlyList<PublicMessage> Messages);

// Role "user" / "assistant" like the chat API; Outcome for replies: Completed, Stopped or Failed.
public sealed record PublicMessage(string Role, string Content, string? Outcome, IReadOnlyList<PublicChatSource> Sources);
