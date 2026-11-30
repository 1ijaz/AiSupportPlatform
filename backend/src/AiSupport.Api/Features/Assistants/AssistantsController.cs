using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Features.Assistants;

// Admin CRUD for the signed-in business's assistants (token required via the fallback policy).
// Another business's assistant id returns 404, not 403: "forbidden" would confirm that the id exists.
[ApiController]
[Route("api/assistants")]
public sealed class AssistantsController(IAssistantService assistants) : ControllerBase
{
    // GET /api/assistants
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AssistantSummaryResponse>>> List(CancellationToken cancellationToken) =>
        Ok(await assistants.ListAsync(cancellationToken));

    // GET /api/assistants/{id}
    [HttpGet("{id:guid}")]
    [ProducesResponseType<AssistantResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AssistantResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var assistant = await assistants.GetAsync(id, cancellationToken);
        return assistant is null ? NotFound() : Ok(assistant);
    }

    // POST /api/assistants → 201 Created with a Location header pointing to GET /api/assistants/{id}
    [HttpPost]
    [ProducesResponseType<AssistantResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AssistantResponse>> Create(AssistantRequest request, CancellationToken cancellationToken)
    {
        var assistant = await assistants.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = assistant.Id }, assistant);
    }

    // PUT /api/assistants/{id}: full replacement of the editable fields
    [HttpPut("{id:guid}")]
    [ProducesResponseType<AssistantResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AssistantResponse>> Update(Guid id, AssistantRequest request, CancellationToken cancellationToken)
    {
        var assistant = await assistants.UpdateAsync(id, request, cancellationToken);
        return assistant is null ? NotFound() : Ok(assistant);
    }

    // DELETE /api/assistants/{id} → 204 No Content
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await assistants.DeleteAsync(id, cancellationToken) ? NoContent() : NotFound();
}
