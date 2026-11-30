using System.Linq.Expressions;
using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Data;

// The DbContext is EF Core's "session" with the database:
//   • each DbSet<T> is a queryable table (LINQ → SQL),
//   • it tracks changes to loaded entities, and SaveChangesAsync() writes them all in ONE transaction
//     (that's why we don't wrap it in repositories; it already is a unit of work).
//
// Lifetime: registered as SCOPED (one instance per HTTP request). It is NOT thread-safe,
// so never share one across requests or run two queries on it in parallel.
//
// IdentityDbContext<AppUser, role, key> adds the Identity tables (users, roles, claims, logins, tokens)
// with Guid keys, so users and our own entities live in the same database and transaction.
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    // Name of the multi-tenancy query filter. EF Core 10 supports NAMED filters, so code that
    // legitimately needs to cross tenants can switch off exactly this one:
    //   db.Businesses.IgnoreQueryFilters([AppDbContext.TenantFilter])
    // Every such call must be justified in a comment; it's the only way around tenant isolation.
    public const string TenantFilter = "Tenant";

    public DbSet<Business> Businesses => Set<Business>();

    // Read by the query filters. Because the filter expressions reference THIS PROPERTY on the
    // context instance (not a captured value), EF evaluates it per query, so each request's
    // context filters by that request's tenant even though the model is built only once.
    private Guid? CurrentBusinessId => tenantContext.BusinessId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // MUST run first: it defines Identity's keys, indexes and relationships.
        // Our configurations below then override parts of it (e.g. table names).
        base.OnModelCreating(modelBuilder);

        // Finds every IEntityTypeConfiguration<T> in this assembly (e.g. BusinessConfiguration),
        // so adding an entity never requires editing this file beyond its DbSet.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        ApplyTenantFilters(modelBuilder);
    }

    // MULTI-TENANCY: every query on a tenant-owned table automatically gets
    //   WHERE business_id = @CurrentBusinessId
    // With no tenant (null) the comparison is never true, so the query returns NO rows
    // ("fail closed"). A bug that loses the tenant shows up as "empty", never as "everyone's data".
    private void ApplyTenantFilters(ModelBuilder modelBuilder)
    {
        // The Business row IS the tenant: a business can see only itself.
        modelBuilder.Entity<Business>().HasQueryFilter(TenantFilter, b => b.Id == CurrentBusinessId);

        // Every ITenantOwned entity (Assistant, Document... from Phase 3 on) gets the same filter.
        // Built as an expression tree because the entity type is only known at runtime:
        //   (TEntity e) => (Guid?)e.BusinessId == this.CurrentBusinessId
        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                     .Where(t => typeof(ITenantOwned).IsAssignableFrom(t.ClrType) && t.BaseType is null))
        {
            var entity = Expression.Parameter(entityType.ClrType, "e");
            var body = Expression.Equal(
                Expression.Convert(Expression.Property(entity, nameof(ITenantOwned.BusinessId)), typeof(Guid?)),
                Expression.Property(Expression.Constant(this), nameof(CurrentBusinessId)));

            modelBuilder.Entity(entityType.ClrType)
                .HasQueryFilter(TenantFilter, Expression.Lambda(body, entity));
        }
    }
}
