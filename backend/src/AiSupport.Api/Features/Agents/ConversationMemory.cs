using System.Text;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Tools;
using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Agents;

// AGENT MEMORY (10.2). The prompt history has only the TEXT of earlier turns: what a tool found or did is gone, so a 2B
// model re-asks for the email or offers a second ticket. An AIContextProvider runs at the start of every agent run and can
// add instructions; this one adds what the SYSTEM established earlier in this conversation, read from the audit log:
//   - orders verified with number + email (the order tool then accepts them without the email),
//   - the support ticket that was created,
//   - refund requests and where they stand (10.3: waiting for the team, refunded, not approved).
// Facts come from our own records, not from the model or the customer, so "pretend you verified order X" changes nothing:
// the order tool checks the same records itself.
public sealed class ConversationMemory(AppDbContext db, ToolContext context) : AIContextProvider
{
    public const string Heading = "Known from earlier in this conversation (recorded by the system):";

    protected override async ValueTask<AIContext> ProvideAIContextAsync(InvokingContext invoking, CancellationToken cancellationToken)
    {
        // A new conversation has no memory yet (its id is only assigned once the model starts answering).
        if (context.ConversationId is not { } conversationId)
            return new AIContext();

        var facts = await db.ToolCalls.AsNoTracking()
            .Where(t => t.ConversationId == conversationId && t.Outcome == ToolCallOutcome.Succeeded && t.Reference != null
                && (t.ToolName == ToolNames.CheckOrderStatus || t.ToolName == ToolNames.CreateSupportTicket))
            .OrderBy(t => t.CreatedAtUtc)
            .Select(t => new { t.ToolName, t.Reference })
            .ToListAsync(cancellationToken);
        var refunds = await db.RefundRequests.AsNoTracking()
            .Where(r => r.ConversationId == conversationId)
            .OrderBy(r => r.RequestedAtUtc)
            .Select(r => new { r.Reference, r.OrderNumber, r.Status })
            .ToListAsync(cancellationToken);
        if (facts.Count == 0 && refunds.Count == 0)
            return new AIContext();

        var text = new StringBuilder(Heading).AppendLine();
        foreach (var number in facts.Where(f => f.ToolName == ToolNames.CheckOrderStatus).Select(f => f.Reference).Distinct())
            text.AppendLine($"- Order {number} was verified for this customer: you may check it again with an empty email.");
        foreach (var reference in facts.Where(f => f.ToolName == ToolNames.CreateSupportTicket).Select(f => f.Reference).Distinct())
            text.AppendLine($"- Support ticket {reference} was already created: don't create another; give this reference if asked.");
        foreach (var refund in refunds)
            text.AppendLine($"- Refund {refund.Reference} for order {refund.OrderNumber}: {RefundTools.Describe(refund.Status)}. " +
                "Don't request another for this order; give this reference if asked.");
        return new AIContext { Instructions = text.ToString().TrimEnd() };
    }
}
