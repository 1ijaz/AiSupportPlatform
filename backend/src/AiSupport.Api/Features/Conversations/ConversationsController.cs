using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Features.Conversations;

// The business's conversations with its customers (token required via the fallback policy).
// Another business's conversation id → 404, as everywhere else.
[ApiController]
[Route("api/conversations")]
public sealed class ConversationsController(IConversationService conversations) : ControllerBase
{
    // GET /api/conversations?assistantId=&status=Open|Resolved|Escalated&q=&page=1&pageSize=20
    // Latest activity first.
    [HttpGet]
    [ProducesResponseType<PagedResponse<ConversationSummaryResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResponse<ConversationSummaryResponse>>> List(
        [FromQuery] ConversationListQuery query, CancellationToken cancellationToken) =>
        Ok(await conversations.ListAsync(query, cancellationToken));

    // GET /api/conversations/{id}: the full transcript with outcomes and sources
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ConversationDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ConversationDetailResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var conversation = await conversations.GetAsync(id, cancellationToken);
        return conversation is null ? NotFound() : Ok(conversation);
    }

    // GET /api/conversations/{id}/activity: the tool calls the assistant made (arguments masked) and the ticket, if any
    [HttpGet("{id:guid}/activity")]
    [ProducesResponseType<ConversationActivityResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ConversationActivityResponse>> Activity(Guid id, CancellationToken cancellationToken)
    {
        var activity = await conversations.ActivityAsync(id, cancellationToken);
        return activity is null ? NotFound() : Ok(activity);
    }

    // PUT /api/conversations/{id}/status {"status":"Resolved"}: a sub-resource, so changing the status can't touch
    // anything else (the transcript is the customer's and the assistant's, not editable).
    [HttpPut("{id:guid}/status")]
    [ProducesResponseType<ConversationSummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ConversationSummaryResponse>> ChangeStatus(
        Guid id, ChangeStatusRequest request, CancellationToken cancellationToken)
    {
        var conversation = await conversations.ChangeStatusAsync(id, request.Status!.Value, cancellationToken);
        return conversation is null ? NotFound() : Ok(conversation);
    }

    // DELETE /api/conversations/{id} → 204 (messages go with it). The customer's link to it then answers 404, and their
    // page starts a new conversation.
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await conversations.DeleteAsync(id, cancellationToken) ? NoContent() : NotFound();
}
