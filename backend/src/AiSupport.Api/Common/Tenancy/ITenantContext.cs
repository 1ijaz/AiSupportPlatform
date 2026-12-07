using System.Security.Claims;
using AiSupport.Api.Common.Auth;

namespace AiSupport.Api.Common.Tenancy;

// "Which business is this unit of work acting for?"
//   • HTTP requests: ONLY from the validated JWT, never from a route value, query string or body a caller could change.
//   • Background jobs (Chunk 5.3): there's no request and no token, so the job states it explicitly with RunAs(),
//     using the business id that was recorded when the job was enqueued by an authenticated request.
public interface ITenantContext
{
    // null = no tenant (anonymous request, or a job that hasn't called RunAs).
    // The EF query filters treat null as "see NOTHING", never as "see everything".
    Guid? BusinessId { get; }
}

// Scoped: one per HTTP request, and one per Hangfire job (Hangfire creates a DI scope for every job).
public sealed class TenantContext(IHttpContextAccessor httpContextAccessor) : ITenantContext
{
    private Guid? _backgroundBusinessId;

    public Guid? BusinessId => _backgroundBusinessId ?? FromPrincipal(httpContextAccessor.HttpContext?.User);

    // For work without a signed-in user: background jobs, and the anonymous public chat after it has found the
    // assistant by its public key (Features/PublicChat). Refuses to switch tenants inside one scope: work that first
    // acted for business A and then for B would be exactly the cross-tenant bug the filters exist to prevent.
    public void RunAs(Guid businessId)
    {
        if (businessId == Guid.Empty)
            throw new ArgumentException("A tenant id is required.", nameof(businessId));
        var current = BusinessId;
        if (current is not null && current != businessId)
            throw new TenantViolationException("This scope already acts for another business.");
        _backgroundBusinessId = businessId;
    }

    // Separate static method so it can be unit tested without an HttpContext.
    public static Guid? FromPrincipal(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true
        && Guid.TryParse(user.FindFirstValue(AppClaimTypes.BusinessId), out var businessId)
        && businessId != Guid.Empty
            ? businessId
            : null;
}
