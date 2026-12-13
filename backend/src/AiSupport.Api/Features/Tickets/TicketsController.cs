using System.ComponentModel.DataAnnotations;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Tickets;

// The business's support tickets (Phase 9), created by assistants with the create_support_ticket tool.
// Token required (fallback policy); the tenant filter limits everything to the caller's business.
[ApiController]
[Route("api/tickets")]
public sealed class TicketsController(AppDbContext db) : ControllerBase
{
    public const int MaxListed = 200;

    // GET /api/tickets?status=Open|InProgress|Closed: newest first, at most 200 (a work queue, not an archive).
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<TicketResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<TicketResponse>>> List(
        [FromQuery] TicketStatus? status, CancellationToken cancellationToken)
    {
        var query = db.SupportTickets.AsNoTracking();
        if (status is not null)
            query = query.Where(t => t.Status == status);
        var tickets = await (
            from t in query
            join a in db.Assistants on t.AssistantId equals a.Id into assistants
            from a in assistants.DefaultIfEmpty()
            orderby t.CreatedAtUtc descending
            select new TicketResponse(t.Id, t.Reference, t.AssistantId, a == null ? null : a.Name, t.ConversationId,
                t.Channel, t.CustomerName, t.CustomerEmail, t.Subject, t.Description, t.Status, t.CreatedAtUtc, t.UpdatedAtUtc))
            .Take(MaxListed)
            .ToListAsync(cancellationToken);
        return Ok(tickets);
    }

    // PUT /api/tickets/{id}/status {"status":"Closed"} → the updated ticket
    [HttpPut("{id:guid}/status")]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketResponse>> ChangeStatus(
        Guid id, ChangeTicketStatusRequest request, CancellationToken cancellationToken)
    {
        var ticket = await db.SupportTickets.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
            return NotFound();
        ticket.ChangeStatus(request.Status!.Value);
        await db.SaveChangesAsync(cancellationToken);
        var assistantName = ticket.AssistantId is { } assistantId
            ? await db.Assistants.Where(a => a.Id == assistantId).Select(a => a.Name).SingleOrDefaultAsync(cancellationToken)
            : null;
        return Ok(new TicketResponse(ticket.Id, ticket.Reference, ticket.AssistantId, assistantName, ticket.ConversationId,
            ticket.Channel, ticket.CustomerName, ticket.CustomerEmail, ticket.Subject, ticket.Description, ticket.Status,
            ticket.CreatedAtUtc, ticket.UpdatedAtUtc));
    }
}

public sealed record TicketResponse(
    Guid Id, string Reference, Guid? AssistantId, string? AssistantName, Guid? ConversationId, string Channel,
    string CustomerName, string CustomerEmail, string Subject, string Description, TicketStatus Status,
    DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);

public sealed record ChangeTicketStatusRequest([Required] TicketStatus? Status);
