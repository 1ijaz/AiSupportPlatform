namespace AiSupport.Api.Common.Auth;

// Custom claim names we put in our JWTs. Standard ones ("sub", "email", "jti") come from
// JwtRegisteredClaimNames. Keeping names in one place avoids "business_id" vs "businessId" typos,
// which would silently break tenant isolation.
public static class AppClaimTypes
{
    // The tenant this user belongs to. Read by the tenant context (Chunk 2.4) on every request.
    public const string BusinessId = "business_id";
}
