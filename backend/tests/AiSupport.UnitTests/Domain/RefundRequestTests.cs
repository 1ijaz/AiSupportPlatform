using AiSupport.Api.Domain;
using AiSupport.Api.Features.Refunds;

namespace AiSupport.UnitTests.Domain;

public sealed class RefundRequestTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    private static RefundRequest NewRequest() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "SS-10423", 179m, "USD", "  Too small  ", "{}", "[]");

    [Fact]
    public void A_new_request_is_pending_with_a_readable_reference()
    {
        var refund = NewRequest();

        Assert.Equal((RefundStatus.Pending, "Too small"), (refund.Status, refund.Reason));
        Assert.Matches("^R-[2-9A-HJKMNP-Z]{6}$", refund.Reference);
    }

    [Fact]
    public void A_rejection_needs_a_note_and_a_decision_is_made_once()
    {
        var refund = NewRequest();
        Assert.Throws<DomainValidationException>(() => refund.Reject("owner@shop.example", "  "));
        Assert.Equal(RefundStatus.Pending, refund.Status);

        refund.Approve("owner@shop.example", null);

        Assert.Equal((RefundStatus.Approved, "owner@shop.example"), (refund.Status, refund.DecidedBy));
        var again = Assert.Throws<RefundAlreadyDecidedException>(() => refund.Reject("other@shop.example", "No"));
        Assert.Equal(RefundStatus.Approved, again.Status);
    }

    [Fact]
    public void Only_an_approved_refund_can_be_carried_out_and_resuming_clears_the_paused_state()
    {
        var refund = NewRequest();
        Assert.Throws<InvalidOperationException>(refund.MarkRefunded);

        refund.Approve("owner@shop.example", "ok");
        refund.MarkRefunded();
        refund.MarkResumed(Now);

        Assert.Equal((RefundStatus.Refunded, Now), (refund.Status, refund.ResumedAtUtc!.Value));
        Assert.Null(refund.AgentSession);
        Assert.Null(refund.PendingApprovals);
    }

    [Fact]
    public void Only_a_delivered_order_can_be_refunded()
    {
        var order = new Order("SS-1", "a@b.c", "A", [new OrderItem("A", "Shoe", 1, 10m)], "USD", Now);
        Assert.Throws<DomainValidationException>(() => order.Refund(Now));

        order.Deliver(Now).Refund(Now.AddDays(1));

        Assert.Equal((OrderStatus.Refunded, Now.AddDays(1)), (order.Status, order.RefundedAtUtc!.Value));
    }

    [Fact]
    public void The_customer_always_learns_the_outcome_even_if_the_model_leaves_it_out()
    {
        var refund = NewRequest();
        refund.Reject("owner@shop.example", "Worn outdoors.");

        Assert.Contains("was not approved. Note from the team: Worn outdoors.", RefundResumeJob.WithOutcome(null, refund));
        Assert.Equal($"Sorry, {refund.Reference} was declined.", RefundResumeJob.WithOutcome($"Sorry, {refund.Reference} was declined.", refund));
        var added = RefundResumeJob.WithOutcome("Sorry about that.", refund);
        Assert.StartsWith("Sorry about that.\n\nYour refund request " + refund.Reference, added);
    }
}
