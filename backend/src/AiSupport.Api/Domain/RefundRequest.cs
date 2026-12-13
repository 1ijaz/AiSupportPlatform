using System.Security.Cryptography;
using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// HUMAN IN THE LOOP (10.3). The assistant may ASK for a refund, never grant one: its request_refund call stops the agent
// mid-run, and this row keeps everything needed to finish that run later, once a person in the business has decided:
//   - the decision (Pending → Approved / Rejected, by whom, with an optional note),
//   - the agent's paused SESSION (its conversation state, as JSON) and the approval request it is waiting for,
//   - what happened when the agent resumed (Refunded / Failed, and when the answer was posted to the customer).
// The money side is deliberately simple (the full order total; no payment provider), the approval flow is the point.
public sealed class RefundRequest : ITenantOwned
{
    public const int ReferenceLength = 8;   // "R-" + 6
    public const int ReasonMaxLength = 500;
    public const int NoteMaxLength = 500;
    public const int DecidedByMaxLength = 254;

    private const string ReferenceAlphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";   // as tickets: no 0/O, 1/I/L

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid BusinessId { get; private set; }   // stamped by AppDbContext
    public string Reference { get; private set; }   // what the customer is told, e.g. "R-7K3QX9"
    public Guid? AssistantId { get; private set; }   // null once the assistant is deleted
    public Guid? ConversationId { get; private set; }   // null once the conversation is deleted
    public string OrderNumber { get; private set; }   // the order as it was verified (no FK: orders are sample data)
    public decimal Amount { get; private set; }
    public string Currency { get; private set; }
    public string Reason { get; private set; }   // the customer's reason, as the assistant summarised it

    public RefundStatus Status { get; private set; } = RefundStatus.Pending;
    public string? DecidedBy { get; private set; }   // the signed-in user's email
    public string? DecisionNote { get; private set; }   // optional when approving, required when rejecting
    public string? ResultNote { get; private set; }   // why an approved refund could not be carried out (Failed)

    // The paused agent run: AgentSession JSON (history incl. the system prompt) and the pending approval request(s).
    // Cleared once the run has been resumed: the conversation itself is stored elsewhere, this is only working state.
    public string? AgentSession { get; private set; }
    public string? PendingApprovals { get; private set; }

    public DateTimeOffset RequestedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DecidedAtUtc { get; private set; }
    public DateTimeOffset? ResumedAtUtc { get; private set; }   // the agent's answer was posted in the conversation

    public RefundRequest(Guid assistantId, Guid conversationId, string orderNumber, decimal amount, string currency,
        string reason, string agentSession, string pendingApprovals)
    {
        AssistantId = assistantId;
        ConversationId = conversationId;
        OrderNumber = orderNumber;
        Amount = amount;
        Currency = currency;
        Reason = Cut(string.IsNullOrWhiteSpace(reason) ? "No reason given." : reason.Trim(), ReasonMaxLength);
        AgentSession = agentSession;
        PendingApprovals = pendingApprovals;
        Reference = "R-" + RandomNumberGenerator.GetString(ReferenceAlphabet, ReferenceLength - 2);
    }

    private RefundRequest()
    {
        Reference = OrderNumber = Currency = Reason = "";
    }

    public bool IsResumed => ResumedAtUtc is not null;

    public void Approve(string decidedBy, string? note) => Decide(RefundStatus.Approved, decidedBy, note);

    public void Reject(string decidedBy, string note)
    {
        if (string.IsNullOrWhiteSpace(note))
            throw new DomainValidationException("Note", "Say why the refund is rejected: the customer will be told.");
        Decide(RefundStatus.Rejected, decidedBy, note);
    }

    // Called by the refund tool once the resumed agent actually carries the refund out (or can't any more).
    public void MarkRefunded()
    {
        EnsureStatus(RefundStatus.Approved);
        Status = RefundStatus.Refunded;
    }

    public void MarkFailed(string reason)
    {
        EnsureStatus(RefundStatus.Approved);
        Status = RefundStatus.Failed;
        ResultNote = Cut(reason, NoteMaxLength);
    }

    // The agent's answer was posted: the paused state is no longer needed.
    public void MarkResumed(DateTimeOffset now)
    {
        ResumedAtUtc = now;
        AgentSession = null;
        PendingApprovals = null;
    }

    private void Decide(RefundStatus status, string decidedBy, string? note)
    {
        // A second click, or two admins at once: the first decision stands (the controller answers 409).
        if (Status != RefundStatus.Pending)
            throw new RefundAlreadyDecidedException(Status);
        var trimmed = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (trimmed?.Length > NoteMaxLength)
            throw new DomainValidationException("Note", $"A note can be at most {NoteMaxLength} characters.");
        Status = status;
        DecidedBy = Cut(decidedBy, DecidedByMaxLength);
        DecisionNote = trimmed;
        DecidedAtUtc = DateTimeOffset.UtcNow;
    }

    private void EnsureStatus(RefundStatus expected)
    {
        if (Status != expected)
            throw new InvalidOperationException($"Refund {Reference} is {Status}, expected {expected}.");
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}

public enum RefundStatus
{
    Pending,    // waiting for a person
    Approved,   // approved; the agent is resuming to carry it out
    Rejected,   // a person said no (the note tells the customer why)
    Refunded,   // approved AND carried out: the order is refunded
    Failed,     // approved, but no longer possible when the agent resumed (e.g. the order changed meanwhile)
}

public sealed class RefundAlreadyDecidedException(RefundStatus status)
    : Exception($"This refund request was already decided ({status}).")
{
    public RefundStatus Status { get; } = status;
}
