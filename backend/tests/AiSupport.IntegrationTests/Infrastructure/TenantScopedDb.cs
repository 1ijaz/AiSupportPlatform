using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AiSupport.IntegrationTests.Infrastructure;

// An AppDbContext exactly like the app's (same provider, naming, connection) but acting for a chosen tenant,
// to test the query filters and the write guard directly, without HTTP.
// DbContextOptions are SCOPED services, so the DI scope must live as long as the context
// (found by testing: disposing the scope first → ObjectDisposedException).
public sealed class TenantScopedDb : IAsyncDisposable
{
    private readonly AsyncServiceScope _scope;

    public TenantScopedDb(IServiceProvider services, Guid? tenant)
    {
        _scope = services.CreateAsyncScope();
        var options = _scope.ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>();
        Db = new AppDbContext(options, new FixedTenant(tenant));
    }

    public AppDbContext Db { get; }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _scope.DisposeAsync();
    }

    private sealed class FixedTenant(Guid? businessId) : ITenantContext
    {
        public Guid? BusinessId => businessId;
    }
}
