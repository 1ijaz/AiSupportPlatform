using Microsoft.IdentityModel.JsonWebTokens;

namespace AiSupport.Api.Common.Security;

// 12.2: WHO a rate limit counts against. A signed-in user is counted by their user id (so a whole office behind one IP
// address doesn't share one budget, and one user can't dodge the limit by switching networks); anyone else by IP address.
// UseRateLimiter runs after UseAuthentication, so HttpContext.User is already filled in from the JWT here.
public static class RateLimitPartitions
{
    public static string UserOrIp(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value is { Length: > 0 } userId)
            return $"user:{userId}";
        return Ip(context);
    }

    // Behind a reverse proxy every request would come from the proxy's address; configure ForwardedHeaders there first
    // (docs/SECURITY.md).
    public static string Ip(HttpContext context) => $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
}
