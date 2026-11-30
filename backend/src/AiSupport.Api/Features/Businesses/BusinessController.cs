using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Features.Businesses;

// The signed-in user's own business (tenant). Requires a token via the fallback policy.
// Singular route "api/business": there's only ever one, yours. No id in the URL means
// there's nothing for a caller to tamper with.
[ApiController]
[Route("api/business")]
public sealed class BusinessController(IBusinessService businessService) : ControllerBase
{
    // GET /api/business
    [HttpGet]
    [ProducesResponseType<BusinessResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BusinessResponse>> Get(CancellationToken cancellationToken)
    {
        var business = await businessService.GetCurrentAsync(cancellationToken);
        return business is null ? NotFound() : Ok(business);
    }

    // PUT /api/business
    [HttpPut]
    [ProducesResponseType<BusinessResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BusinessResponse>> Update(UpdateBusinessRequest request, CancellationToken cancellationToken)
    {
        var business = await businessService.UpdateCurrentAsync(request, cancellationToken);
        return business is null ? NotFound() : Ok(business);
    }
}
