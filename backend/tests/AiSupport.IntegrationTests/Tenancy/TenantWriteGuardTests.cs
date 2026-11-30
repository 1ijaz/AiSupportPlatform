using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.IntegrationTests.Tenancy;

// The write side of tenant isolation (AppDbContext.ApplyTenantRules), tested directly on the DbContext.
// These paths can't be reached through the API today; that's exactly why they need their own tests:
// they're the safety net for future bugs (a background job, an IgnoreQueryFilters load, an Attach).
public sealed class TenantWriteGuardTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static Assistant NewAssistant(string name = "Guard Test") =>
        new(name, null, "Hello!", "Be helpful.");

    [Fact]
    public async Task Insert_stamps_the_current_tenant()
    {
        var a = await api.RegisterAsync("Stamp Co");
        await using var scoped = api.CreateDbContext(a.User.BusinessId);
        var assistant = NewAssistant();

        scoped.Db.Assistants.Add(assistant);
        await scoped.Db.SaveChangesAsync(_ct);

        Assert.Equal(a.User.BusinessId, assistant.BusinessId);
    }

    [Fact]
    public async Task Insert_without_a_tenant_is_refused()
    {
        await using var scoped = api.CreateDbContext(tenant: null);
        scoped.Db.Assistants.Add(NewAssistant());

        await Assert.ThrowsAsync<TenantViolationException>(() => scoped.Db.SaveChangesAsync(_ct));
    }

    [Fact]
    public async Task Insert_for_another_business_is_refused()
    {
        var a = await api.RegisterAsync("Insert A");
        var b = await api.RegisterAsync("Insert B");
        await using var scopedA = api.CreateDbContext(a.User.BusinessId);
        var assistant = NewAssistant();
        scopedA.Db.Assistants.Add(assistant);
        scopedA.Db.Entry(assistant).Property(x => x.BusinessId).CurrentValue = b.User.BusinessId;

        await Assert.ThrowsAsync<TenantViolationException>(() => scopedA.Db.SaveChangesAsync(_ct));
    }

    [Fact]
    public async Task Modifying_another_businesss_row_is_refused_even_after_bypassing_the_filter()
    {
        var a = await api.RegisterAsync("Victim A");
        var b = await api.RegisterAsync("Bug B");
        var assistantId = await CreateAssistantAsync(a.User.BusinessId);

        await using var scopedB = api.CreateDbContext(b.User.BusinessId);
        // Simulates a bug: B's context loads A's row by bypassing the read filter...
        var stolen = await scopedB.Db.Assistants
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .SingleAsync(x => x.Id == assistantId, _ct);
        stolen.Update("Hijacked", null, "x", "x", isActive: true);

        // ...but the write guard still refuses to save it.
        await Assert.ThrowsAsync<TenantViolationException>(() => scopedB.Db.SaveChangesAsync(_ct));
    }

    [Fact]
    public async Task Moving_a_row_to_another_business_is_refused()
    {
        var a = await api.RegisterAsync("Move A");
        var b = await api.RegisterAsync("Move B");
        var assistantId = await CreateAssistantAsync(a.User.BusinessId);

        await using var scopedA = api.CreateDbContext(a.User.BusinessId);
        var assistant = await scopedA.Db.Assistants.SingleAsync(x => x.Id == assistantId, _ct);
        scopedA.Db.Entry(assistant).Property(x => x.BusinessId).CurrentValue = b.User.BusinessId;

        await Assert.ThrowsAsync<TenantViolationException>(() => scopedA.Db.SaveChangesAsync(_ct));
    }

    private async Task<Guid> CreateAssistantAsync(Guid businessId)
    {
        await using var scoped = api.CreateDbContext(businessId);
        var assistant = NewAssistant();
        scoped.Db.Assistants.Add(assistant);
        await scoped.Db.SaveChangesAsync(_ct);
        return assistant.Id;
    }
}
