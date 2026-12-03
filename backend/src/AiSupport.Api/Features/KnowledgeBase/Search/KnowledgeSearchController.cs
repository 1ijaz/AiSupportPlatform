using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Features.KnowledgeBase.Search;

// A debugging tool for the business: "what would my assistant find for this question?"
// Seeing the retrieved chunks and their scores is how you diagnose RAG: if the right text isn't retrieved, no prompt
// or model can produce the right answer.
[ApiController]
[Route("api/assistants/{assistantId:guid}/knowledge/search")]
public sealed class KnowledgeSearchController(IKnowledgeSearchService search) : ControllerBase
{
    // POST /api/assistants/{id}/knowledge/search   { "query": "...", "limit": 5 }
    // POST (not GET) because the question is free text that shouldn't end up in URLs and access logs.
    [HttpPost]
    [ProducesResponseType<KnowledgeSearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<KnowledgeSearchResponse>> Search(
        Guid assistantId, KnowledgeSearchRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            ModelState.AddModelError(nameof(request.Query), "Query is required.");
            return ValidationProblem(ModelState);
        }

        var response = await search.SearchAsync(assistantId, request with { Query = request.Query.Trim() }, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }
}
