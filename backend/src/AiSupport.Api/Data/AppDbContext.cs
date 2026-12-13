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
    public DbSet<Assistant> Assistants => Set<Assistant>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentContent> DocumentContents => Set<DocumentContent>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationMessage> ConversationMessages => Set<ConversationMessage>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<ToolCall> ToolCalls => Set<ToolCall>();
    public DbSet<SupportTicket> SupportTickets => Set<SupportTicket>();
    public DbSet<RefundRequest> RefundRequests => Set<RefundRequest>();

    // Query filters protect READS. These overrides protect WRITES: every SaveChanges (sync and async;
    // the other overloads call these) first checks tenant-owned entries.
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyTenantRules();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ApplyTenantRules();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // For every tenant-owned row being written:
    //   • INSERT: BusinessId is stamped from the current tenant (callers never set it), or must already match it.
    //   • UPDATE/DELETE: the row must belong to the current tenant, and BusinessId can't be changed.
    //   • No tenant at all: refuse (fail closed). A background job must establish a tenant first.
    private void ApplyTenantRules()
    {
        foreach (var entry in ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
                continue;

            var entityName = entry.Metadata.ClrType.Name;
            var tenant = CurrentBusinessId
                ?? throw new TenantViolationException($"Cannot save {entityName}: no current tenant.");
            // By name: BusinessId has a private setter on the entities, but EF can still read and write it.
            var businessId = entry.Property<Guid>(nameof(ITenantOwned.BusinessId));

            if (entry.State == EntityState.Added)
            {
                if (businessId.CurrentValue == Guid.Empty)
                    businessId.CurrentValue = tenant;
                else if (businessId.CurrentValue != tenant)
                    throw new TenantViolationException($"Cannot insert {entityName} for another business.");
            }
            else if (businessId.OriginalValue != tenant || businessId.CurrentValue != tenant)
            {
                // Modified or Deleted. Normally impossible (the query filter hides other tenants' rows), but an
                // IgnoreQueryFilters() load, Attach() or a moved BusinessId would get here: refuse.
                throw new TenantViolationException($"Cannot modify {entityName} of another business.");
            }
        }
    }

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
