using AiSupport.Api.Domain;

namespace AiSupport.UnitTests.Domain;

public sealed class SupportTicketTests
{
    private static SupportTicket Create(string name = "Alex", string email = "alex@example.com", string subject = "Torn shoe",
        string description = "The left shoe arrived torn.") =>
        new(Guid.NewGuid(), null, "Playground", name, email, subject, description);

    [Fact]
    public void A_ticket_is_trimmed_gets_a_readable_reference_and_starts_open()
    {
        var ticket = Create(name: " Alex ", email: " Alex@Example.COM ", subject: "  Torn shoe ");

        Assert.Equal(("Alex", "alex@example.com", "Torn shoe", TicketStatus.Open),
            (ticket.CustomerName, ticket.CustomerEmail, ticket.Subject, ticket.Status));
        Assert.Matches("^T-[2-9A-HJKMNP-Z]{6}$", ticket.Reference);   // no 0/O/1/I/L
        Assert.NotEqual(ticket.Reference, Create().Reference);
    }

    [Theory]
    [InlineData("alex@example.com", true)]
    [InlineData("a.b+c@shop.co.uk", true)]
    [InlineData("alex@localhost", false)]   // no dot: nobody could answer it
    [InlineData("alex example@x.com", false)]
    [InlineData("@example.com", false)]
    [InlineData("alex@", false)]
    [InlineData("alex@.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_answerable_email_addresses_are_accepted(string? email, bool valid)
    {
        Assert.Equal(valid, SupportTicket.IsValidEmail(email));
    }

    [Fact]
    public void Invalid_details_are_refused()
    {
        Assert.Throws<DomainValidationException>(() => Create(email: "alex@localhost"));
        Assert.Throws<DomainValidationException>(() => Create(name: new string('a', SupportTicket.NameMaxLength + 1)));
        Assert.Throws<DomainValidationException>(() => Create(subject: "ab"));
        Assert.Throws<DomainValidationException>(() => Create(description: "too short"));
        Assert.Throws<DomainValidationException>(() => Create(description: new string('a', SupportTicket.DescriptionMaxLength + 1)));
    }

    [Fact]
    public void Changing_the_status_updates_the_timestamp_and_rejects_unknown_values()
    {
        var ticket = Create();
        var before = ticket.UpdatedAtUtc;

        ticket.ChangeStatus(TicketStatus.Closed);

        Assert.Equal(TicketStatus.Closed, ticket.Status);
        Assert.True(ticket.UpdatedAtUtc >= before);
        Assert.Throws<DomainValidationException>(() => ticket.ChangeStatus((TicketStatus)42));
    }
}
