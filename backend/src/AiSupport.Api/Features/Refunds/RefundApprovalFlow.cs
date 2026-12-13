using System.Text.Json;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace AiSupport.Api.Features.Refunds;

// HUMAN IN THE LOOP, the chat side (10.3). When the model calls an approval-required tool, the agent run ends with a
// ToolApprovalRequestContent instead of a tool result. The chat service hands those requests here, and this class decides:
//   - a refund request that passes the policy (RefundTools.CheckAsync) → the agent PAUSES: its session (the whole
//     conversation state) is serialized into a RefundRequest row with the pending request, and the customer gets a fixed
//     message with the reference. A person decides later; RefundResumeJob continues the run from exactly this point.
//   - a refund request that fails the policy → answered at once with a REJECTED approval carrying the reason, so the same
//     run continues and the model explains it. No person is bothered with requests the rules already decide.
//   - any other tool the model asked for in the same step (the framework then asks approval for all of them) → approved.
// Every refund call is audited (AwaitingApproval / NotVerified / Blocked / ...), like the tools that do run.
public sealed class RefundApprovalFlow(AppDbContext db, RefundTools refunds, ToolInvoker audit)
{
    public const string OneAtATimeMessage = "Only one refund can be requested at a time.";

    public async Task<ApprovalDecision> DecideAsync(ChatClientAgent agent, AgentSession session, ToolContext context,
        IReadOnlyList<ToolApprovalRequestContent> requests, CancellationToken cancellationToken)
    {
        var responses = new List<AIContent>();
        ToolApprovalRequestContent? toPause = null;
        RefundCheck? check = null;

        foreach (var request in requests)
        {
            if (request.ToolCall is not FunctionCallContent call || call.Name != ToolNames.RequestRefund)
            {
                responses.Add(request.CreateResponse(true));   // not ours to stop: e.g. an order lookup in the same step
                continue;
            }
            if (toPause is not null)
            {
                responses.Add(request.CreateResponse(false, OneAtATimeMessage));
                continue;
            }

            var result = await refunds.CheckAsync(context, Argument(call, "orderNumber"), Argument(call, "email"), cancellationToken);
            if (result.Ok)
            {
                toPause = request;
                check = result;
                continue;
            }
            await audit.RecordAsync(context, call.Name, Arguments(call), result.Outcome, result.Summary, 0, result.OrderNumber);
            responses.Add(request.CreateResponse(false, result.Message));
        }

        if (toPause is null)
            return new ApprovalDecision(null, responses);

        // Pause. The other requests of this step are stored with it and answered when the run resumes.
        var pending = requests.Select(PendingApproval.From).ToList();
        var first = pending.FindIndex(p => p.RequestId == toPause.RequestId);
        (pending[0], pending[first]) = (pending[first], pending[0]);   // the refund comes first (RefundResumeJob)

        var refundCall = (FunctionCallContent)toPause.ToolCall;
        var sessionJson = await agent.SerializeSessionAsync(session, cancellationToken: cancellationToken);
        var refund = new RefundRequest(context.AssistantId, context.ConversationId!.Value, check!.OrderNumber!, check.Amount,
            check.Currency, Argument(refundCall, "reason") ?? "", sessionJson.GetRawText(),
            JsonSerializer.Serialize(pending, PendingApproval.Json));
        db.RefundRequests.Add(refund);
        await db.SaveChangesAsync(CancellationToken.None);   // the request exists even if the customer leaves now
        context.AwaitingApproval = true;

        await audit.RecordAsync(context, refundCall.Name, Arguments(refundCall), ToolCallOutcome.AwaitingApproval,
            $"Refund {refund.Reference} for order {refund.OrderNumber}: waiting for approval", 0, refund.Reference);
        return new ApprovalDecision(PausedMessage(refund), []);
    }

    // Fixed text, not the model's: the customer must get exactly this (no promise of money, the right reference).
    public static string PausedMessage(RefundRequest refund) =>
        $"I've sent your refund request for order {refund.OrderNumber} ({RefundTools.Money(refund.Amount, refund.Currency)}) " +
        $"to our team for approval. Your reference is {refund.Reference}. Their decision will appear here in this chat.";

    public static string? Argument(FunctionCallContent call, string name) =>
        call.Arguments?.TryGetValue(name, out var value) == true ? value?.ToString() : null;

    private static IEnumerable<KeyValuePair<string, object?>> Arguments(FunctionCallContent call) =>
        call.Arguments ?? new Dictionary<string, object?>();
}

// PausedMessage set → the run stopped for a person; otherwise Responses go back into the same run.
public sealed record ApprovalDecision(string? PausedMessage, IReadOnlyList<AIContent> Responses);

// A pending approval request in our own small JSON format (stored in RefundRequest.PendingApprovals), so the stored state
// doesn't depend on how a library version serializes its content types. Arguments come back as JsonElements, which
// functions accept like the model's own arguments.
public sealed record PendingApproval(string RequestId, string CallId, string Name, Dictionary<string, object?>? Arguments)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static PendingApproval From(ToolApprovalRequestContent request)
    {
        var call = (FunctionCallContent)request.ToolCall;
        return new PendingApproval(request.RequestId, call.CallId, call.Name,
            call.Arguments is null ? null : new Dictionary<string, object?>(call.Arguments));
    }

    public ToolApprovalRequestContent ToRequest() =>
        new(RequestId, new FunctionCallContent(CallId, Name, Arguments));

    public static List<PendingApproval> Parse(string json) => JsonSerializer.Deserialize<List<PendingApproval>>(json, Json) ?? [];
}
