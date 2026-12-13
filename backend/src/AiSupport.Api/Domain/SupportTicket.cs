using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// A request for a HUMAN to follow up (Phase 9): created by the assistant's create_support_ticket tool when it can't help,
// or the customer asks for a person. The first tool that WRITES data, so everything is validated here, in the domain,
// whatever the model sends. The customer's email is stored in full (the team must reply to it); the audit log masks it.
public sealed class SupportTicket : ITenantOwned
{
    public const int ReferenceLength = 8;   // "T-" + 6
    public const int NameMaxLength = 100;
    public const int EmailMaxLength = 254;
    public const int SubjectMinLength = 3;
    public const int SubjectMaxLength = 150;
    public const int DescriptionMinLength = 10;
    public const int DescriptionMaxLength = 2000;

    // No 0/O, 1/I/L: the customer may read the reference out on the phone.
    private const string ReferenceAlphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid BusinessId { get; private set; }   // stamped by AppDbContext
    public string Reference { get; private set; }   // what the customer is told, e.g. "T-7K3QX9"
    public Guid? AssistantId { get; private set; }   // kept (null) if the assistant is deleted
    public Guid? ConversationId { get; private set; }   // null from the playground, or once the conversation is deleted
    public string Channel { get; private set; }   // "Playground" (a test by the business) / "CustomerChat"
    public string CustomerName { get; private set; }
    public string CustomerEmail { get; private set; }
    public string Subject { get; private set; }
    public string Description { get; private set; }
    public TicketStatus Status { get; private set; } = TicketStatus.Open;
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    public SupportTicket(Guid assistantId, Guid? conversationId, string channel, string customerName, string customerEmail,
        string subject, string description)
    {
        AssistantId = assistantId;
        ConversationId = conversationId;
        Channel = channel;
        CustomerName = DomainText.Required(customerName, "CustomerName", "Name", NameMaxLength);
        var email = DomainText.Required(customerEmail, "CustomerEmail", "Email", EmailMaxLength).ToLowerInvariant();
        if (!IsValidEmail(email))
            throw new DomainValidationException("CustomerEmail", "Enter a valid email address.");
        CustomerEmail = email;
        Subject = DomainText.Required(subject, "Subject", "Subject", SubjectMaxLength, SubjectMinLength);
        Description = DomainText.Required(description, "Description", "Description", DescriptionMaxLength, DescriptionMinLength);
        Reference = NewReference();
    }

    private SupportTicket()
    {
        Reference = Channel = CustomerName = CustomerEmail = Subject = Description = "";
    }

    public void ChangeStatus(TicketStatus status)
    {
        if (!Enum.IsDefined(status))
            throw new DomainValidationException("Status", "Unknown status.");
        if (status == Status)
            return;
        Status = status;
        UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    // Same rule as the sign-up form ([EmailAddress]: one "@", not at either end), plus no spaces and a dot in the domain,
    // because a ticket nobody can answer is worse than asking the customer again.
    public static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Any(char.IsWhiteSpace) || !new EmailAddressAttribute().IsValid(email))
            return false;
        var domain = email[(email.LastIndexOf('@') + 1)..];
        return domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.');
    }

    // Random, not a counter: no race between two tickets, and the number reveals nothing about how many tickets exist.
    // 31^6 ≈ 887 million per business; the unique index catches the (practically impossible) clash.
    private static string NewReference() => "T-" + RandomNumberGenerator.GetString(ReferenceAlphabet, ReferenceLength - 2);
}

public enum TicketStatus
{
    Open,         // waiting for the team
    InProgress,   // someone is on it
    Closed,       // done
}
