using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// AUDIT LOG of every tool the AI called (Phase 9): what it asked for, with which (masked) arguments, and how it ended.
// Tools act on real data for anonymous people, so "what did the assistant look up or do, and for whom?" must be
// answerable afterwards. Also used for limits: failed order verifications per conversation are counted from here.
public sealed class ToolCall : ITenantOwned
{
    public const int NameMaxLength = 64;
    public const int ArgumentsMaxLength = 2000;
    public const int SummaryMaxLength = 500;
    public const int ReferenceMaxLength = 50;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid BusinessId { get; private set; }   // stamped by AppDbContext
    public Guid AssistantId { get; private set; }
    public Guid? ConversationId { get; private set; }   // null in the playground
    public string Channel { get; private set; }   // "Playground" / "CustomerChat"
    public string ToolName { get; private set; }
    public string Arguments { get; private set; }   // JSON, personal data masked
    public ToolCallOutcome Outcome { get; private set; }
    public string? Summary { get; private set; }   // short, human-readable result ("Found order SS-10421 (Shipped)")
    // What the call was about, as data (10.2): the order number or the ticket reference. Conversation memory reads it.
    public string? Reference { get; private set; }
    public int DurationMs { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    public ToolCall(Guid assistantId, Guid? conversationId, string channel, string toolName, string arguments,
        ToolCallOutcome outcome, string? summary, int durationMs, string? reference = null)
    {
        AssistantId = assistantId;
        ConversationId = conversationId;
        Channel = channel;
        ToolName = Cut(toolName, NameMaxLength)!;
        Arguments = Cut(arguments, ArgumentsMaxLength)!;
        Outcome = outcome;
        Summary = Cut(summary, SummaryMaxLength);
        DurationMs = durationMs;
        Reference = Cut(reference, ReferenceMaxLength);
    }

    private ToolCall()
    {
        Channel = ToolName = Arguments = "";
    }

    private static string? Cut(string? text, int max) => text is null || text.Length <= max ? text : text[..(max - 1)] + "…";
}

public enum ToolCallOutcome
{
    Succeeded,          // the tool did what was asked
    NotVerified,        // the customer's details didn't match (counts towards the verification limit)
    Blocked,            // refused by a rule (too many failed verifications, limit reached)
    InvalidArguments,   // the model called it without the required information
    Repeated,           // the same call again in one request: not run (see AssistantChatService)
    Failed,             // the tool threw
    AwaitingApproval,   // a sensitive action (a refund, 10.3) was requested and now waits for a person's decision
}
