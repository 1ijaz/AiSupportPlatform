using System.ComponentModel.DataAnnotations;
using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Refunds;

// The APPROVAL QUEUE (10.3): refunds the assistants requested, waiting for a person. Token required (fallback policy);
// the tenant filter limits everything to the caller's business. Approving or rejecting records who decided, then hands
// the paused agent to RefundResumeJob, which carries the decision out and answers the customer.
[ApiController]
[Route("api/refunds")]
public sealed class RefundsController(AppDbContext db, ITenantContext tenant, IRefundResumeScheduler scheduler)
    : ControllerBase
{
    public const int MaxListed = 200;

    // GET /api/refunds?status=Pending: newest first, at most 200.
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<RefundResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<RefundResponse>>> List(
        [FromQuery] RefundStatus? status, CancellationToken cancellationToken)
    {
        var query = db.RefundRequests.AsNoTracking();
        if (status is not null)
            query = query.Where(r => r.Status == status);
        return Ok(await Project(query.OrderByDescending(r => r.RequestedAtUtc).Take(MaxListed)).ToListAsync(cancellationToken));
    }

    // POST /api/refunds/{id}/approve {"note":"optional"} → the refund, now Approved (the agent resumes in the background)
    [HttpPost("{id:guid}/approve")]
    [ProducesResponseType<RefundResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<RefundResponse>> Approve(Guid id, RefundDecisionRequest request, CancellationToken cancellationToken) =>
        DecideAsync(id, refund => refund.Approve(DecidedBy, request.Note), cancellationToken);

    // POST /api/refunds/{id}/reject {"note":"required: the customer is told"} → the refund, now Rejected
    [HttpPost("{id:guid}/reject")]
    [ProducesResponseType<RefundResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<RefundResponse>> Reject(Guid id, RefundDecisionRequest request, CancellationToken cancellationToken) =>
        DecideAsync(id, refund => refund.Reject(DecidedBy, request.Note ?? ""), cancellationToken);

    private string DecidedBy => User.Identity?.Name ?? "unknown";

    private async Task<ActionResult<RefundResponse>> DecideAsync(Guid id, Action<RefundRequest> decide,
        CancellationToken cancellationToken)
    {
        var refund = await db.RefundRequests.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (refund is null)
            return NotFound();   // doesn't exist, or another business's: the caller can't tell which

        try
        {
            decide(refund);   // DomainValidationException (rejection without a note) → 400
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is RefundAlreadyDecidedException or DbUpdateConcurrencyException)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Already decided",
                detail: "This refund request was already decided. Reload to see the decision.");
        }

        // After the save: the job reads the decision from the database. If enqueueing failed, the decision still stands
        // and shows as "not resumed" in the queue.
        scheduler.Enqueue(refund.Id, tenant.BusinessId!.Value);
        return Ok(await Project(db.RefundRequests.AsNoTracking().Where(r => r.Id == id)).SingleAsync(cancellationToken));
    }

    private IQueryable<RefundResponse> Project(IQueryable<RefundRequest> query) =>
        from r in query
        join a in db.Assistants on r.AssistantId equals a.Id into assistants
        from a in assistants.DefaultIfEmpty()
        join o in db.Orders on r.OrderNumber equals o.OrderNumber into orders
        from o in orders.DefaultIfEmpty()
        select new RefundResponse(r.Id, r.Reference, r.AssistantId, a == null ? null : a.Name, r.ConversationId,
            r.OrderNumber, o == null ? null : o.CustomerName, r.Amount, r.Currency, r.Reason, r.Status, r.DecidedBy,
            r.DecisionNote, r.ResultNote, r.RequestedAtUtc, r.DecidedAtUtc, r.ResumedAtUtc);
}

public sealed record RefundResponse(
    Guid Id, string Reference, Guid? AssistantId, string? AssistantName, Guid? ConversationId, string OrderNumber,
    string? CustomerName, decimal Amount, string Currency, string Reason, RefundStatus Status, string? DecidedBy,
    string? DecisionNote, string? ResultNote, DateTimeOffset RequestedAtUtc, DateTimeOffset? DecidedAtUtc,
    DateTimeOffset? ResumedAtUtc);

public sealed record RefundDecisionRequest(
    [StringLength(RefundRequest.NoteMaxLength, ErrorMessage = "A note can be at most {1} characters.")] string? Note = null);
