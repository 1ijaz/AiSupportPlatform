using System.Security.Claims;
using AiSupport.Api.Common.Auth;
using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Tests.Tenancy;

// Plain unit tests: no HTTP, no database. Fast, and they pin down the "fail closed" rules.
public sealed class HttpTenantContextTests
{
    private static ClaimsPrincipal User(string? businessId, bool authenticated = true)
    {
        var claims = businessId is null ? [] : new[] { new Claim(AppClaimTypes.BusinessId, businessId) };
        // An identity is "authenticated" only when it has an authentication type.
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticated ? "Bearer" : null));
    }

    [Fact]
    public void Reads_business_id_from_an_authenticated_user()
    {
        var id = Guid.CreateVersion7();

        Assert.Equal(id, HttpTenantContext.FromPrincipal(User(id.ToString())));
    }

    [Theory]
    [InlineData(null)]                                      // claim missing
    [InlineData("not-a-guid")]                              // malformed
    [InlineData("00000000-0000-0000-0000-000000000000")]    // empty Guid
    public void Invalid_or_missing_claim_means_no_tenant(string? claimValue)
    {
        Assert.Null(HttpTenantContext.FromPrincipal(User(claimValue)));
    }

    [Fact]
    public void Unauthenticated_user_has_no_tenant_even_with_the_claim()
    {
        Assert.Null(HttpTenantContext.FromPrincipal(User(Guid.CreateVersion7().ToString(), authenticated: false)));
    }

    [Fact]
    public void No_user_means_no_tenant()
    {
        Assert.Null(HttpTenantContext.FromPrincipal(null));
    }
}
