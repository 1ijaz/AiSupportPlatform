using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Tools;

// TOOL: an order's status, for the customer who placed it. Orders are PERSONAL data, and the person asking is anonymous,
// so the tool demands proof: the order number AND the email address used for the order. Defences:
//   - both must match; otherwise ONE answer for "no such order" and "wrong email", so guessing reveals nothing,
//   - after MaxFailedVerifications mismatches in a conversation the tool refuses (counted from the audit log),
//   - only delivery-related fields come back: no address, no phone, no payment details, no customer name,
//   - the business comes from the tenant filter, never from the model.
// The model can be talked into calling the tool with anything (prompt injection); none of that gets past these checks,
// because they're in code, not in the prompt.
public sealed class OrderTools(AppDbContext db)
{
    public const int MaxFailedVerifications = 3;

    public const string Description =
        "Look up the status of a customer's order (processing, shipped, delivered, cancelled; delivery estimate, tracking). " +
        "Requires BOTH the order number and the email address used for the order: ask the customer for any that is " +
        "missing; never guess one. Call it again for EVERY order the customer asks about, even if you looked up " +
        "another order earlier in the conversation. The email may be left empty ONLY for an order already verified " +
        "earlier in this conversation.";

    public const string OrderNumberDescription = "The order number, e.g. \"SS-10421\".";
    public const string EmailDescription = "The email address the customer used for the order.";

    public const string MissingDetailsMessage =
        "Ask the customer for both their order number and the email address used for the order.";
    public const string NotVerifiedMessage =
        "No order matches that order number and email address. Ask the customer to check both. Don't say which one is wrong.";
    public const string BlockedMessage =
        "Too many unsuccessful attempts in this conversation. Ask the customer to contact the store directly.";

    public async Task<OrderStatusResult> CheckStatusAsync(
        ToolContext context, string? orderNumber, string? email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orderNumber))
            return OrderStatusResult.Refused(MissingDetailsMessage, ToolCallOutcome.InvalidArguments, "Missing order number or email");
        var number = Order.NormalizeNumber(orderNumber);

        // MEMORY (10.2): an order this conversation already verified (number AND email, recorded by the system in the
        // audit log) can be checked again without the email, so "and when will it arrive?" works as a follow-up.
        // The proof is the server's own record, never the model's or the customer's word.
        var hasEmail = !string.IsNullOrWhiteSpace(email) && email.Contains('@');
        if (!hasEmail && !await VerifiedEarlierAsync(context, number, cancellationToken))
            return OrderStatusResult.Refused(MissingDetailsMessage, ToolCallOutcome.InvalidArguments, "Missing email") with
            {
                Reference = number,
            };

        if (await IsBlockedAsync(context, cancellationToken))
            return OrderStatusResult.Refused(BlockedMessage, ToolCallOutcome.Blocked, "Too many failed verifications");

        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(o => o.OrderNumber == number, cancellationToken);
        if (order is null || (hasEmail && order.CustomerEmail != Order.NormalizeEmail(email!)))
            return OrderStatusResult.Refused(NotVerifiedMessage, ToolCallOutcome.NotVerified, $"Order {number}: not verified") with
            {
                Reference = number,
            };

        return new OrderStatusResult(true, "Order found. Share only these details with the customer. Give the tracking number as plain text: there is no tracking link, never make one up.", ToInfo(order))
        {
            Outcome = ToolCallOutcome.Succeeded,
            Summary = $"Order {order.OrderNumber}: {order.Status}",
            Reference = order.OrderNumber,
        };
    }

    public async Task<bool> VerifiedEarlierAsync(ToolContext context, string number, CancellationToken cancellationToken) =>
        context.ConversationId is { } conversationId
        && await db.ToolCalls.AnyAsync(t => t.ConversationId == conversationId && t.ToolName == ToolNames.CheckOrderStatus
            && t.Outcome == ToolCallOutcome.Succeeded && t.Reference == number, cancellationToken);

    // The playground is the business itself (signed in), so no limit there. A customer chat without a conversation id
    // shouldn't happen (it's set before tools run); if it does, fail closed. Wrong details given to the refund tool (10.3)
    // count too: it checks the same proof.
    public async Task<bool> IsBlockedAsync(ToolContext context, CancellationToken cancellationToken)
    {
        if (context.Channel == ToolChannel.Playground)
            return false;
        if (context.ConversationId is not { } conversationId)
            return true;
        var failures = await db.ToolCalls.CountAsync(t => t.ConversationId == conversationId
            && (t.ToolName == ToolNames.CheckOrderStatus || t.ToolName == ToolNames.RequestRefund)
            && t.Outcome == ToolCallOutcome.NotVerified, cancellationToken);
        return failures >= MaxFailedVerifications;
    }

    private static OrderInfo ToInfo(Order o) => new(
        o.OrderNumber,
        o.Status.ToString().ToLowerInvariant(),
        Date(o.PlacedAtUtc),
        o.Items.Select(i => $"{i.Name} (quantity {i.Quantity})").ToList(),
        $"{o.Total.ToString("0.00", CultureInfo.InvariantCulture)} {o.Currency}",
        o.EstimatedDelivery?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        o.Carrier,
        o.TrackingNumber,
        o.ShippedAtUtc is { } shipped ? Date(shipped) : null,
        o.DeliveredAtUtc is { } delivered ? Date(delivered) : null);

    private static string Date(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

public sealed record OrderStatusResult(bool Found, string Message, OrderInfo? Order) : IToolOutcome
{
    [JsonIgnore] public ToolCallOutcome Outcome { get; init; }
    [JsonIgnore] public string Summary { get; init; } = "";
    [JsonIgnore] public string? Reference { get; init; }

    public static OrderStatusResult Refused(string message, ToolCallOutcome outcome, string summary) =>
        new(false, message, null) { Outcome = outcome, Summary = summary };
}

public sealed record OrderInfo(
    string OrderNumber,
    string Status,
    string PlacedOn,
    IReadOnlyList<string> Items,
    string Total,
    string? EstimatedDelivery,
    string? Carrier,
    string? TrackingNumber,
    string? ShippedOn,
    string? DeliveredOn);
