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
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Business> Businesses => Set<Business>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // MUST run first: it defines Identity's keys, indexes and relationships.
        // Our configurations below then override parts of it (e.g. table names).
        base.OnModelCreating(modelBuilder);

        // Finds every IEntityTypeConfiguration<T> in this assembly (e.g. BusinessConfiguration),
        // so adding an entity never requires editing this file beyond its DbSet.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
