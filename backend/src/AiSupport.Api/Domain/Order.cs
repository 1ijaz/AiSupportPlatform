using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// A customer's order (Phase 9, sample data): what "where is my order?" is about. PERSONAL data: the assistant may show
// it only to someone who proves they placed it (order number AND the email used), see OrderTools.
public sealed class Order : ITenantOwned
{
    public const int OrderNumberMaxLength = 20;
    public const int EmailMaxLength = 254;
    public const int NameMaxLength = 100;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid BusinessId { get; private set; }   // stamped by AppDbContext

    public string OrderNumber { get; private set; }   // stored upper-case, e.g. "SS-10421"
    public string CustomerEmail { get; private set; }   // stored lower-case, compared exactly
    public string CustomerName { get; private set; }
    public OrderStatus Status { get; private set; }
    public List<OrderItem> Items { get; private set; } = [];   // a JSON column: always read with the order
    public decimal Total { get; private set; }
    public string Currency { get; private set; }

    public DateTimeOffset PlacedAtUtc { get; private set; }
    public DateTimeOffset? ShippedAtUtc { get; private set; }
    public DateTimeOffset? DeliveredAtUtc { get; private set; }
    public DateTimeOffset? RefundedAtUtc { get; private set; }   // 10.3: set only through an APPROVED refund request
    public DateOnly? EstimatedDelivery { get; private set; }
    public string? Carrier { get; private set; }
    public string? TrackingNumber { get; private set; }

    public Order(string orderNumber, string customerEmail, string customerName, IReadOnlyList<OrderItem> items,
        string currency, DateTimeOffset placedAtUtc)
    {
        OrderNumber = NormalizeNumber(DomainText.Required(orderNumber, "OrderNumber", "Order number", OrderNumberMaxLength));
        CustomerEmail = NormalizeEmail(DomainText.Required(customerEmail, "CustomerEmail", "Email", EmailMaxLength));
        CustomerName = DomainText.Required(customerName, "CustomerName", "Name", NameMaxLength);
        if (items.Count == 0 || items.Any(i => i.Quantity <= 0 || i.UnitPrice < 0))
            throw new DomainValidationException("Items", "An order needs at least one item with a positive quantity.");
        Items = [.. items];
        Total = items.Sum(i => i.Quantity * i.UnitPrice);
        Currency = currency;
        Status = OrderStatus.Processing;
        PlacedAtUtc = placedAtUtc;
    }

    private Order()
    {
        OrderNumber = CustomerEmail = CustomerName = Currency = "";
    }

    public Order Ship(DateTimeOffset shippedAtUtc, string carrier, string trackingNumber, DateOnly estimatedDelivery)
    {
        Status = OrderStatus.Shipped;
        ShippedAtUtc = shippedAtUtc;
        Carrier = carrier;
        TrackingNumber = trackingNumber;
        EstimatedDelivery = estimatedDelivery;
        return this;
    }

    public Order Deliver(DateTimeOffset deliveredAtUtc)
    {
        Status = OrderStatus.Delivered;
        DeliveredAtUtc = deliveredAtUtc;
        EstimatedDelivery = null;
        return this;
    }

    public Order Cancel()
    {
        Status = OrderStatus.Cancelled;
        EstimatedDelivery = null;
        return this;
    }

    // 10.3: only a delivered order can be refunded (the item reached the customer); the rest of the policy (time window,
    // approval) lives in RefundPolicy / RefundRequest. Throws instead of returning: reaching this otherwise is a bug.
    public Order Refund(DateTimeOffset refundedAtUtc)
    {
        if (Status != OrderStatus.Delivered)
            throw new DomainValidationException("Status", $"Only a delivered order can be refunded (this one is {Status}).");
        Status = OrderStatus.Refunded;
        RefundedAtUtc = refundedAtUtc;
        return this;
    }

    public Order ExpectBy(DateOnly estimatedDelivery)
    {
        EstimatedDelivery = estimatedDelivery;
        return this;
    }

    // "#ss-10421 " → "SS-10421": customers type order numbers in many ways.
    public static string NormalizeNumber(string number) => number.Trim().TrimStart('#').Trim().ToUpperInvariant();

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}

public enum OrderStatus { Processing, Shipped, Delivered, Cancelled, Refunded }

public sealed record OrderItem(string Sku, string Name, int Quantity, decimal UnitPrice);
