using System.Globalization;
using System.Text.Json.Serialization;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Tools;

// TOOL (10.3): request a refund. The first action with MONEY behind it, so the model can't do it on its own:
//   - the function is wrapped in ApprovalRequiredAIFunction (AssistantToolbox). When the model calls it, the agent does
//     NOT run it: the run stops with an approval request (human in the loop, see RefundApprovalFlow).
//   - before anyone is asked, CheckAsync applies the policy in code: the customer proved the order (number + email, or
//     verified earlier in this conversation), it was delivered, within RefundWindowDays, and has no refund yet. Requests
//     that fail are answered at once, nobody's time is wasted on them.
//   - only after a person approved does ExecuteAsync run (in the background job that resumes the agent), and it checks
//     the APPROVAL in our database (ToolContext.ApprovedRefundId), not anything the model says.
public sealed class RefundTools(AppDbContext db, OrderTools orders, TimeProvider clock)
{
    public const int RefundWindowDays = 30;

    public const string Description =
        "Request a refund for a delivered order: call it whenever the customer asks for their money back. It sends the " +
        "request to the store's team for approval; that is how refunds work here, so use it instead of telling the " +
        "customer to contact the store. Needs the order number, the email address used for the order (may be empty only " +
        "for an order verified earlier in this conversation) and the customer's reason.";

    public const string OrderNumberDescription = OrderTools.OrderNumberDescription;
    public const string EmailDescription = OrderTools.EmailDescription;
    public const string ReasonDescription = "Why the customer wants a refund, in a short sentence.";

    public const string MissingDetailsMessage =
        "Ask the customer for the order number and the email address used for the order before requesting a refund.";
    public const string NotApprovedMessage = "This refund has not been approved. Don't tell the customer it was refunded.";

    // Called BEFORE a person is asked: is this request worth sending for approval at all?
    public async Task<RefundCheck> CheckAsync(ToolContext context, string? orderNumber, string? email,
        CancellationToken cancellationToken)
    {
        if (context.Channel != ToolChannel.CustomerChat || context.ConversationId is null)
            return RefundCheck.Refused("Refunds can only be requested in a customer conversation.", ToolCallOutcome.Blocked,
                "Not a customer conversation");
        if (string.IsNullOrWhiteSpace(orderNumber))
            return RefundCheck.Refused(MissingDetailsMessage, ToolCallOutcome.InvalidArguments, "Missing order number");

        var number = Order.NormalizeNumber(orderNumber);
        var hasEmail = !string.IsNullOrWhiteSpace(email) && email.Contains('@');
        if (!hasEmail && !await orders.VerifiedEarlierAsync(context, number, cancellationToken))
            return RefundCheck.Refused(MissingDetailsMessage, ToolCallOutcome.InvalidArguments, "Missing email", number);
        if (await orders.IsBlockedAsync(context, cancellationToken))
            return RefundCheck.Refused(OrderTools.BlockedMessage, ToolCallOutcome.Blocked, "Too many failed verifications");

        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(o => o.OrderNumber == number, cancellationToken);
        if (order is null || (hasEmail && order.CustomerEmail != Order.NormalizeEmail(email!)))
            return RefundCheck.Refused(OrderTools.NotVerifiedMessage, ToolCallOutcome.NotVerified,
                $"Order {number}: not verified", number);

        var existing = await db.RefundRequests.AsNoTracking()
            .Where(r => r.OrderNumber == number && r.Status != RefundStatus.Rejected && r.Status != RefundStatus.Failed)
            .Select(r => new { r.Reference, r.Status })
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
            return RefundCheck.Refused(
                $"A refund for order {number} was already requested ({existing.Reference}, {Describe(existing.Status)}). " +
                "Don't request another; give the customer this reference.",
                ToolCallOutcome.Repeated, $"Refund {existing.Reference} already exists", number);

        if (order.Status != OrderStatus.Delivered || order.DeliveredAtUtc is not { } delivered)
            return RefundCheck.Refused(
                $"Order {number} is {order.Status.ToString().ToLowerInvariant()}: only delivered orders can be refunded. " +
                "Explain this to the customer; for an order that hasn't arrived, they can ask about its status instead.",
                ToolCallOutcome.Blocked, $"Order {number}: {order.Status}, not refundable", number);
        if (clock.GetUtcNow() - delivered > TimeSpan.FromDays(RefundWindowDays))
            return RefundCheck.Refused(
                $"Order {number} was delivered more than {RefundWindowDays} days ago, so it can't be refunded. " +
                "Explain this to the customer; they can ask for a support ticket if they think this is wrong.",
                ToolCallOutcome.Blocked, $"Order {number}: outside the {RefundWindowDays}-day window", number);

        return new RefundCheck(true, null, ToolCallOutcome.AwaitingApproval, $"Order {number}: sent for approval", number,
            order.Total, order.Currency);
    }

    // Runs only AFTER a person approved: in the job that resumes the agent, with the approval in the ToolContext.
    public async Task<RefundResult> ExecuteAsync(ToolContext context, string? orderNumber, CancellationToken cancellationToken)
    {
        var refund = context.ApprovedRefundId is { } id
            ? await db.RefundRequests.SingleOrDefaultAsync(r => r.Id == id, cancellationToken)
            : null;
        var number = string.IsNullOrWhiteSpace(orderNumber) ? null : Order.NormalizeNumber(orderNumber);
        if (refund is null || refund.Status != RefundStatus.Approved || (number is not null && number != refund.OrderNumber))
            return RefundResult.Refused(NotApprovedMessage, ToolCallOutcome.Blocked, "No approved refund", number);

        var order = await db.Orders.SingleOrDefaultAsync(o => o.OrderNumber == refund.OrderNumber, cancellationToken);
        if (order is null || order.Status != OrderStatus.Delivered)
        {
            // Approved, but the order changed in the meantime (cancelled, refunded another way, deleted).
            refund.MarkFailed(order is null ? "The order no longer exists." : $"The order is now {order.Status}.");
            await db.SaveChangesAsync(CancellationToken.None);
            return RefundResult.Refused(
                $"The refund {refund.Reference} was approved but could not be completed. Apologise and tell the customer " +
                "the store will contact them.", ToolCallOutcome.Failed, $"Refund {refund.Reference}: {refund.ResultNote}",
                refund.Reference);
        }

        order.Refund(clock.GetUtcNow());
        refund.MarkRefunded();
        await db.SaveChangesAsync(CancellationToken.None);   // money moved: on record even if the customer left
        var amount = Money(refund.Amount, refund.Currency);
        return new RefundResult(true,
            $"The refund {refund.Reference} of {amount} for order {refund.OrderNumber} was approved and issued. Tell the " +
            "customer, with the reference, that the money reaches their original payment method within 5-10 business days.",
            refund.Reference)
        {
            Outcome = ToolCallOutcome.Succeeded,
            Summary = $"Refund {refund.Reference}: {amount} for order {refund.OrderNumber}",
        };
    }

    public static string Money(decimal amount, string currency) =>
        $"{amount.ToString("0.00", CultureInfo.InvariantCulture)} {currency}";

    public static string Describe(RefundStatus status) => status switch
    {
        RefundStatus.Pending => "waiting for the store's decision",
        RefundStatus.Approved => "approved, being processed",
        RefundStatus.Refunded => "approved and refunded",
        RefundStatus.Rejected => "not approved",
        _ => "approved but could not be completed",
    };
}

// The policy check before a person is asked. Ok = send for approval (Amount/Currency for the request).
public sealed record RefundCheck(bool Ok, string? Message, ToolCallOutcome Outcome, string Summary, string? OrderNumber,
    decimal Amount = 0, string Currency = "")
{
    public static RefundCheck Refused(string message, ToolCallOutcome outcome, string summary, string? orderNumber = null) =>
        new(false, message, outcome, summary, orderNumber);
}

public sealed record RefundResult(bool Refunded, string Message, string? Reference) : IToolOutcome
{
    [JsonIgnore] public ToolCallOutcome Outcome { get; init; }
    [JsonIgnore] public string Summary { get; init; } = "";

    public static RefundResult Refused(string message, ToolCallOutcome outcome, string summary, string? reference) =>
        new(false, message, reference) { Outcome = outcome, Summary = summary };
}
