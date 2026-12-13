using System.Text.Json;
using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Agents;
using AiSupport.Api.Features.Chat;
using AiSupport.Api.Features.Conversations;
using AiSupport.Api.Features.Tools;
using Hangfire;
using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace AiSupport.Api.Features.Refunds;

public interface IRefundResumeScheduler
{
    void Enqueue(Guid refundId, Guid businessId);
}

public sealed class HangfireRefundResumeScheduler(IBackgroundJobClient jobs) : IRefundResumeScheduler
{
    public void Enqueue(Guid refundId, Guid businessId) =>
        jobs.Enqueue<RefundResumeJob>(job => job.ResumeAsync(refundId, businessId, CancellationToken.None));
}

// HUMAN IN THE LOOP, the second half (10.3). A person approved or rejected a refund; now the PAUSED AGENT continues:
//   1. its session is restored from the RefundRequest (the same conversation state, system prompt included),
//   2. it runs again with the person's answer to the approval request it was waiting for. Approved → the framework now
//      calls the refund tool (RefundTools.ExecuteAsync, audited like any tool); rejected → the tool is not called and the
//      model is told why,
//   3. the model's answer is posted in the customer's conversation, where the customer sees it.
// In the background (Hangfire), not in the approve request: a model answer takes seconds to minutes on a CPU.
// Not retried automatically (a refund must not be attempted twice); every outcome posts SOME answer: if the model fails,
// a fixed message says what happened.
[AutomaticRetry(Attempts = 0)]
public sealed class RefundResumeJob(
    AppDbContext db, TenantContext tenant, IAssistantToolbox toolbox, SupportAgentFactory agents, RefundTools refunds,
    IConversationStore conversations, ToolInvoker audit, TimeProvider clock, ILogger<RefundResumeJob> logger)
{
    public async Task ResumeAsync(Guid refundId, Guid businessId, CancellationToken cancellationToken)
    {
        tenant.RunAs(businessId);

        var refund = await db.RefundRequests.SingleOrDefaultAsync(r => r.Id == refundId, cancellationToken);
        if (refund is null || refund.IsResumed || refund.Status == RefundStatus.Pending)
        {
            logger.LogInformation("Refund {RefundId}: nothing to resume", refundId);
            return;
        }

        var approved = refund.Status == RefundStatus.Approved;
        var context = new ToolContext(refund.AssistantId ?? Guid.Empty, ToolChannel.CustomerChat)
        {
            ConversationId = refund.ConversationId,
            ApprovedRefundId = approved ? refund.Id : null,
        };

        string? reply = null;
        var assistantName = refund.AssistantId is { } assistantId
            ? await db.Assistants.Where(a => a.Id == assistantId).Select(a => a.Name).SingleOrDefaultAsync(cancellationToken)
            : null;
        if (assistantName is not null && refund.ConversationId is not null && refund.AgentSession is not null)
            reply = await RunAgentAsync(refund, assistantName, context, cancellationToken);

        // The approval is what counts, not whether the model managed to answer: an approved refund the agent didn't carry
        // out (model down, assistant deleted) is carried out here, by the same tool code.
        // (Audit rows need the assistant: with it deleted, the RefundRequest itself remains the record.)
        var arguments = new Dictionary<string, object?> { ["orderNumber"] = refund.OrderNumber };
        if (refund.Status == RefundStatus.Approved)
        {
            var result = await refunds.ExecuteAsync(context, refund.OrderNumber, cancellationToken);
            if (refund.AssistantId is not null)
                await audit.RecordAsync(context, ToolNames.RequestRefund, arguments, result.Outcome, result.Summary, 0, result.Reference);
        }
        if (!approved && refund.AssistantId is not null)
            await audit.RecordAsync(context, ToolNames.RequestRefund, arguments, ToolCallOutcome.Blocked,
                $"Refund {refund.Reference}: rejected by {refund.DecidedBy}", 0, refund.Reference);

        await PostAsync(refund, WithOutcome(reply, refund), cancellationToken);
    }

    private async Task<string?> RunAgentAsync(RefundRequest refund, string assistantName, ToolContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            var tools = await toolbox.CreateToolsAsync(context, cancellationToken);
            var agent = agents.Create(new PreparedChat(assistantName, [], [], tools, context), memory: false);
            var session = await agent.DeserializeSessionAsync(
                JsonDocument.Parse(refund.AgentSession!).RootElement, cancellationToken: cancellationToken);

            // The person's decision answers the refund request (always stored first); other tools asked for in the same
            // step are approved, extra refund requests refused, as during the chat.
            var responses = PendingApproval.Parse(refund.PendingApprovals ?? "[]")
                .Select((p, i) => (AIContent)(i == 0
                    ? p.ToRequest().CreateResponse(refund.Status == RefundStatus.Approved,
                        refund.Status == RefundStatus.Rejected ? RejectionReason(refund) : null)
                    : p.ToRequest().CreateResponse(p.Name != ToolNames.RequestRefund, RefundApprovalFlow.OneAtATimeMessage)))
                .ToList();

            var response = await agent.RunAsync(new ChatMessage(ChatRole.User, responses), session,
                cancellationToken: cancellationToken);
            return response.Text.Trim();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Refund {Reference}: the agent could not resume; posting the fixed message", refund.Reference);
            return null;
        }
    }

    // What the model is told when a person says no: the decision is final, the note is for the customer.
    private static string RejectionReason(RefundRequest refund) =>
        $"DECISION: the store's team reviewed refund {refund.Reference} for order {refund.OrderNumber} (the order exists " +
        $"and was checked) and did NOT approve it. Their reason: \"{refund.DecisionNote}\". Tell the customer this decision " +
        "and the reason in one or two polite sentences, with the reference. Don't request it again.";

    // The model writes the answer, but the facts are ours: if its text lacks the reference (a small model may drop it,
    // or the model failed), the outcome is added in a fixed sentence, so the customer always learns what was decided.
    public static string WithOutcome(string? reply, RefundRequest refund)
    {
        var fixedText = refund.Status switch
        {
            RefundStatus.Refunded =>
                $"Your refund {refund.Reference} for order {refund.OrderNumber} was approved: " +
                $"{RefundTools.Money(refund.Amount, refund.Currency)} will reach your original payment method within 5-10 business days.",
            RefundStatus.Rejected =>
                $"Your refund request {refund.Reference} for order {refund.OrderNumber} was not approved. Note from the team: {refund.DecisionNote}",
            _ => $"Your refund {refund.Reference} for order {refund.OrderNumber} was approved but could not be completed. " +
                 "The store will contact you.",
        };
        if (string.IsNullOrWhiteSpace(reply))
            return fixedText;
        return reply.Contains(refund.Reference, StringComparison.OrdinalIgnoreCase) ? reply : $"{reply}\n\n{fixedText}";
    }

    // Post the answer and mark the refund resumed in ONE save. A customer typing at that very moment can take the message
    // slot first (ConversationBusyException): reload and try again.
    private async Task PostAsync(RefundRequest refund, string text, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var conversation = refund.ConversationId is { } id
                ? await db.Conversations.SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
                : null;
            refund.MarkResumed(clock.GetUtcNow());
            try
            {
                if (conversation is null)
                    await db.SaveChangesAsync(cancellationToken);   // the customer deleted the conversation: nothing to post
                else
                    await conversations.SaveAssistantMessageAsync(conversation, text, MessageOutcome.Completed, [], cancellationToken);
                return;
            }
            catch (ConversationBusyException) when (attempt < 3)
            {
                db.ChangeTracker.Clear();
                refund = await db.RefundRequests.SingleAsync(r => r.Id == refund.Id, cancellationToken);
                await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken);
            }
        }
    }
}
