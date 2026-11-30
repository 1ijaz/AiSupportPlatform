using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using AiSupport.Api.Features.Auth;
using AiSupport.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AiSupport.Tests.Tenancy;

// The most important tests in the project: one business must NEVER see another business's data.
public sealed class TenantIsolationTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── Through the API ─────────────────────────────────────────────────────

    [Fact]
    public async Task Each_user_sees_only_their_own_business()
    {
        var a = await api.RegisterAsync("Tenant A");
        var b = await api.RegisterAsync("Tenant B");

        using var clientA = api.CreateClient(a.AccessToken);
        using var clientB = api.CreateClient(b.AccessToken);
        var meA = await clientA.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", _ct);
        var meB = await clientB.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", _ct);

        Assert.Equal(a.User.BusinessId, meA!.BusinessId);
        Assert.Equal("Tenant A", meA.BusinessName);
        Assert.Equal(b.User.BusinessId, meB!.BusinessId);
        Assert.Equal("Tenant B", meB.BusinessName);
    }

    [Fact]
    public async Task Token_with_another_tenants_business_id_is_rejected()
    {
        var a = await api.RegisterAsync("Victim");
        var b = await api.RegisterAsync("Attacker");

        // The attacker edits THEIR token's payload to claim the victim's business_id.
        var forged = ReplaceClaim(b.AccessToken, "business_id", a.User.BusinessId.ToString());
        using var client = api.CreateClient(forged);

        var response = await client.GetAsync("/api/auth/me", _ct);

        // The signature no longer matches the payload → authentication fails.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── Directly against the EF Core query filter ───────────────────────────

    [Fact]
    public async Task Query_filter_returns_only_the_current_tenants_business()
    {
        var a = await api.RegisterAsync("Filter A");
        var b = await api.RegisterAsync("Filter B");
        var both = new[] { a.User.BusinessId, b.User.BusinessId };

        await using var dbAsA = CreateDbContext(tenant: a.User.BusinessId);
        var visible = await dbAsA.Businesses.Where(x => both.Contains(x.Id)).Select(x => x.Id).ToListAsync(_ct);

        Assert.Equal([a.User.BusinessId], visible);
    }

    [Fact]
    public async Task Query_filter_returns_nothing_without_a_tenant()
    {
        await api.RegisterAsync("Hidden");

        await using var anonymous = CreateDbContext(tenant: null);

        // Fail closed: "no tenant" means "no rows", never "all rows".
        Assert.Empty(await anonymous.Businesses.ToListAsync(_ct));
    }

    [Fact]
    public async Task Named_filter_can_be_bypassed_explicitly()
    {
        var a = await api.RegisterAsync("Bypass A");
        var b = await api.RegisterAsync("Bypass B");
        var both = new[] { a.User.BusinessId, b.User.BusinessId };

        await using var dbAsA = CreateDbContext(tenant: a.User.BusinessId);
        var count = await dbAsA.Businesses
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .CountAsync(x => both.Contains(x.Id), _ct);

        Assert.Equal(2, count);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private sealed class FixedTenant(Guid? businessId) : ITenantContext
    {
        public Guid? BusinessId => businessId;
    }

    // A context exactly like the app's (same options: provider, naming, connection) but with a chosen tenant.
    // DbContextOptions are SCOPED services, so the scope must live as long as the context
    // (found by testing: disposing the scope first → ObjectDisposedException).
    private TenantDb CreateDbContext(Guid? tenant)
    {
        var scope = api.Services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>();
        return new TenantDb(scope, new AppDbContext(options, new FixedTenant(tenant)));
    }

    private sealed class TenantDb(AsyncServiceScope scope, AppDbContext db) : IAsyncDisposable
    {
        public DbSet<AiSupport.Api.Domain.Business> Businesses => db.Businesses;

        public async ValueTask DisposeAsync()
        {
            await db.DisposeAsync();
            await scope.DisposeAsync();
        }
    }

    private static string ReplaceClaim(string jwt, string claim, string value)
    {
        var parts = jwt.Split('.');
        var payload = JsonNode.Parse(Base64UrlDecode(parts[1]))!;
        payload[claim] = value;
        parts[1] = Base64UrlEncode(payload.ToJsonString());
        return string.Join('.', parts);   // original signature kept → must no longer verify
    }

    private static string Base64UrlDecode(string s) =>
        Encoding.UTF8.GetString(Convert.FromBase64String(
            s.Replace('-', '+').Replace('_', '/').PadRight(s.Length + (4 - s.Length % 4) % 4, '=')));

    private static string Base64UrlEncode(string s) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
