using System.Security.Claims;
using AiSupport.Api.Common.Auth;

namespace AiSupport.Api.Common.Tenancy;

// "Which business is this request acting for?" Answered ONLY from the validated JWT,
// never from a route value, query string or request body that a caller could change.
public interface ITenantContext
{
    // null = no tenant (anonymous request, or a background job that hasn't set one).
    // The EF query filters treat null as "see NOTHING", never as "see everything".
    Guid? BusinessId { get; }
}

// Reads the business_id claim of the current HTTP request's user.
// Scoped (one per request); IHttpContextAccessor gives access to the request's HttpContext.
public sealed class HttpTenantContext(IHttpContextAccessor httpContextAccessor) : ITenantContext
{
    public Guid? BusinessId => FromPrincipal(httpContextAccessor.HttpContext?.User);

    // Separate static method so it can be unit tested without an HttpContext.
    public static Guid? FromPrincipal(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true
        && Guid.TryParse(user.FindFirstValue(AppClaimTypes.BusinessId), out var businessId)
        && businessId != Guid.Empty
            ? businessId
            : null;
}
