using AiSupport.Api.Domain;
using AiSupport.Api.Features.Tools;

namespace AiSupport.UnitTests.Domain;

public sealed class OrderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Order_numbers_and_emails_are_normalized_and_the_total_computed()
    {
        var order = new Order(" #ss-10421 ", " Alex.Morgan@Example.COM ", "Alex",
            [new OrderItem("A", "Shoe", 2, 50m), new OrderItem("B", "Socks", 1, 18m)], "USD", Now);

        Assert.Equal(("SS-10421", "alex.morgan@example.com", 118m, OrderStatus.Processing),
            (order.OrderNumber, order.CustomerEmail, order.Total, order.Status));
    }

    [Fact]
    public void An_order_needs_items_with_positive_quantities()
    {
        Assert.Throws<DomainValidationException>(() => new Order("1", "a@b.c", "A", [], "USD", Now));
        Assert.Throws<DomainValidationException>(() => new Order("1", "a@b.c", "A", [new OrderItem("A", "Shoe", 0, 1m)], "USD", Now));
    }

    [Fact]
    public void Delivering_or_cancelling_clears_the_estimate()
    {
        var order = new Order("1", "a@b.c", "A", [new OrderItem("A", "Shoe", 1, 1m)], "USD", Now)
            .Ship(Now, "UPS", "T1", new DateOnly(2026, 12, 15));
        Assert.Equal((OrderStatus.Shipped, new DateOnly(2026, 12, 15)), (order.Status, order.EstimatedDelivery));

        order.Deliver(Now.AddDays(2));

        Assert.Equal((OrderStatus.Delivered, (DateOnly?)null), (order.Status, order.EstimatedDelivery));
    }

    [Theory]
    [InlineData("alex.morgan@example.com", "a***@example.com")]
    [InlineData("@example.com", "***")]
    [InlineData("not-an-email", "***")]
    [InlineData("", "")]
    [InlineData(" Alex@Example.com ", "A***@Example.com")]
    public void Emails_are_masked_for_the_audit_log(string email, string expected)
    {
        Assert.Equal(expected, ToolInvoker.MaskEmail(email));
    }

    [Fact]
    public void Arguments_are_logged_with_anything_email_like_masked()
    {
        var json = ToolInvoker.MaskArguments(new Dictionary<string, object?>
        {
            ["orderNumber"] = "SS-1",
            ["email"] = "alex@example.com",
            ["note"] = "contact me at sam@example.com",
            ["quantity"] = 2,
        });

        Assert.Equal("""{"orderNumber":"SS-1","email":"a***@example.com","note":"c***@example.com","quantity":2}""", json);
    }
}
