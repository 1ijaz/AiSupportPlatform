using System.Text.Json.Serialization;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Tools;

// TOOL: hand the conversation to a human. The first tool that WRITES, so the rules are stricter than for lookups:
//   - offered only if the business switched it on for this assistant (Assistant.CanCreateTickets),
//   - every argument is validated (the model may call it with half the details, or with junk); what's missing goes back
//     as an instruction to ask the customer, nothing is guessed,
//   - at most ONE ticket per conversation (a second call returns the first ticket: idempotent, so a retrying or looping
//     model can't flood the team), backed by a unique index,
//   - the conversation is marked Escalated in the same SaveChanges, so the Conversations page shows it needs a human.
// From the playground (the business testing) tickets are created too, marked by channel, with no conversation.
public sealed class TicketTools(AppDbContext db)
{
    public const string Description =
        "Create a support ticket so a person from the store follows up by email. Use it only when the customer asks for " +
        "a human, or has a problem you can't solve with your information and tools (a damaged or wrong item, a refund, " +
        "a complaint). You need the customer's name, their email address and a description of the problem: ask for " +
        "anything missing first, never invent it. Only one ticket per conversation.";

    public const string NameDescription = "The customer's name.";
    public const string EmailDescription = "The customer's email address, for the reply.";
    public const string SubjectDescription = "A short title for the problem, e.g. \"Damaged shoes received\".";
    public const string ProblemDescription =
        "The problem in detail, as the customer described it, including any order number they gave.";

    public const string UnavailableMessage =
        "A ticket can't be created right now. Ask the customer to contact the store directly.";

    public async Task<TicketResult> CreateAsync(ToolContext context, string? customerName, string? email, string? subject,
        string? description, CancellationToken cancellationToken = default)
    {
        var missing = Missing(customerName, email, description);
        if (missing.Count > 0)
            return TicketResult.Refused($"Before creating a ticket, ask the customer for: {string.Join(", ", missing)}.",
                ToolCallOutcome.InvalidArguments, "Missing: " + string.Join(", ", missing));

        // A customer chat always has its conversation by now (see ToolContext); if not, refuse rather than create a ticket
        // that escapes the one-per-conversation rule.
        if (context.Channel == ToolChannel.CustomerChat && context.ConversationId is null)
            return TicketResult.Refused(UnavailableMessage, ToolCallOutcome.Blocked, "No conversation");

        if (context.ConversationId is { } conversationId)
        {
            var existing = await db.SupportTickets.AsNoTracking()
                .Where(t => t.ConversationId == conversationId).Select(t => t.Reference).FirstOrDefaultAsync(cancellationToken);
            if (existing is not null)
                return new TicketResult(false,
                    $"A ticket ({existing}) already exists for this conversation; don't create another. Give the customer this reference.",
                    existing) { Outcome = ToolCallOutcome.Repeated, Summary = $"Ticket {existing} already exists" };
        }

        SupportTicket ticket;
        try
        {
            ticket = new SupportTicket(context.AssistantId, context.ConversationId, context.Channel.ToString(),
                customerName!, email!, SubjectFrom(subject, description!), description!);
        }
        catch (DomainValidationException ex)
        {
            return TicketResult.Refused($"The ticket wasn't created: {ex.Message} Ask the customer to correct it.",
                ToolCallOutcome.InvalidArguments, ex.Message);
        }

        db.SupportTickets.Add(ticket);
        if (context.ConversationId is { } id
            && await db.Conversations.SingleOrDefaultAsync(c => c.Id == id, cancellationToken) is { } conversation)
            conversation.ChangeStatus(ConversationStatus.Escalated);
        await db.SaveChangesAsync(cancellationToken);

        return new TicketResult(true,
            $"Ticket {ticket.Reference} created. Tell the customer this reference and that the team will reply by email.",
            ticket.Reference) { Outcome = ToolCallOutcome.Succeeded, Summary = $"Ticket {ticket.Reference} created" };
    }

    // What the model must still ask for, in the customer's words. Lengths are checked by the entity afterwards.
    private static List<string> Missing(string? name, string? email, string? description)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(name))
            missing.Add("their name");
        if (!SupportTicket.IsValidEmail(email?.Trim()))
            missing.Add("a valid email address");
        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length < SupportTicket.DescriptionMinLength)
            missing.Add("a description of the problem");
        return missing;
    }

    // The subject is the model's own summary, not something to ask the customer about: if it's missing or too long,
    // fix it here instead of failing the ticket.
    private static string SubjectFrom(string? subject, string description)
    {
        var text = string.IsNullOrWhiteSpace(subject) || subject.Trim().Length < SupportTicket.SubjectMinLength
            ? string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            : subject.Trim();
        return text.Length <= SupportTicket.SubjectMaxLength ? text : text[..(SupportTicket.SubjectMaxLength - 1)] + "…";
    }
}

public sealed record TicketResult(bool Created, string Message, string? Reference) : IToolOutcome
{
    [JsonIgnore] public ToolCallOutcome Outcome { get; init; }
    [JsonIgnore] public string Summary { get; init; } = "";
    // Reference (the positional property above) is also IToolOutcome.Reference: shown to the model AND audited.

    public static TicketResult Refused(string message, ToolCallOutcome outcome, string summary) =>
        new(false, message, null) { Outcome = outcome, Summary = summary };
}
