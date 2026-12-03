using System.Security.Claims;
using AiSupport.Api.Common.Auth;
using AiSupport.Api.Common.Tenancy;
using Microsoft.AspNetCore.Http;

namespace AiSupport.UnitTests;

// Plain unit tests: no HTTP, no database. Fast, and they pin down the "fail closed" rules.
public sealed class TenantContextTests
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

        Assert.Equal(id, TenantContext.FromPrincipal(User(id.ToString())));
    }

    [Theory]
    [InlineData(null)]                                      // claim missing
    [InlineData("not-a-guid")]                              // malformed
    [InlineData("00000000-0000-0000-0000-000000000000")]    // empty Guid
    public void Invalid_or_missing_claim_means_no_tenant(string? claimValue)
    {
        Assert.Null(TenantContext.FromPrincipal(User(claimValue)));
    }

    [Fact]
    public void Unauthenticated_user_has_no_tenant_even_with_the_claim()
    {
        Assert.Null(TenantContext.FromPrincipal(User(Guid.CreateVersion7().ToString(), authenticated: false)));
    }

    [Fact]
    public void No_user_means_no_tenant()
    {
        Assert.Null(TenantContext.FromPrincipal(null));
    }

    // ── Background jobs (RunAs) ─────────────────────────────────────────────

    private static TenantContext WithoutRequest() => new(new HttpContextAccessor());

    [Fact]
    public void Background_job_without_RunAs_has_no_tenant()
    {
        Assert.Null(WithoutRequest().BusinessId);
    }

    [Fact]
    public void RunAs_sets_the_tenant_for_a_background_job()
    {
        var context = WithoutRequest();
        var id = Guid.CreateVersion7();

        context.RunAs(id);
        context.RunAs(id);   // same tenant again is fine (idempotent)

        Assert.Equal(id, context.BusinessId);
    }

    [Fact]
    public void RunAs_refuses_to_switch_to_another_tenant()
    {
        var context = WithoutRequest();
        context.RunAs(Guid.CreateVersion7());

        Assert.Throws<TenantViolationException>(() => context.RunAs(Guid.CreateVersion7()));
    }

    [Fact]
    public void RunAs_cannot_override_the_tenant_of_an_authenticated_request()
    {
        var fromToken = Guid.CreateVersion7();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = User(fromToken.ToString()) } };
        var context = new TenantContext(accessor);

        Assert.Throws<TenantViolationException>(() => context.RunAs(Guid.CreateVersion7()));
        Assert.Equal(fromToken, context.BusinessId);
    }
}
