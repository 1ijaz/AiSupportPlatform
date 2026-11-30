using AiSupport.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AiSupport.Api.Data.Configurations;

// Identity's default table names are "AspNetUsers", "AspNetRoles", ... which snake_case turns into
// "asp_net_users". We rename them to plain names that read naturally in SQL: users, roles, user_roles...

public sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        builder.ToTable("users");

        // Required foreign key → businesses.id. EF also creates an index on business_id,
        // which every "users of this business" query will use.
        // Restrict: deleting a business that still has users fails instead of silently
        // deleting their accounts (cascade). Removing a tenant must be a deliberate process.
        builder.HasOne(u => u.Business)
            .WithMany()
            .HasForeignKey(u => u.BusinessId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(u => u.CreatedAtUtc).IsRequired();

        // Identity names its indexes itself ("EmailIndex", "UserNameIndex"), bypassing snake_case.
        // Re-declaring an index on the same column reconfigures it rather than adding a second one.
        builder.HasIndex(u => u.NormalizedUserName).HasDatabaseName("ix_users_normalized_user_name");

        // Identity's email index is NOT unique: RequireUniqueEmail is only checked in C#
        // ("does this email exist?" then "insert"). Two simultaneous registrations could both pass
        // that check. A UNIQUE index makes the database the final guard against the race.
        builder.HasIndex(u => u.NormalizedEmail)
            .IsUnique()
            .HasDatabaseName("ix_users_normalized_email");
    }
}

public sealed class RoleConfiguration : IEntityTypeConfiguration<IdentityRole<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityRole<Guid>> builder)
    {
        builder.ToTable("roles");
        builder.HasIndex(r => r.NormalizedName).HasDatabaseName("ix_roles_normalized_name");
    }
}

public sealed class UserRoleConfiguration : IEntityTypeConfiguration<IdentityUserRole<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserRole<Guid>> builder) => builder.ToTable("user_roles");
}

public sealed class UserClaimConfiguration : IEntityTypeConfiguration<IdentityUserClaim<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserClaim<Guid>> builder) => builder.ToTable("user_claims");
}

public sealed class UserLoginConfiguration : IEntityTypeConfiguration<IdentityUserLogin<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserLogin<Guid>> builder) => builder.ToTable("user_logins");
}

public sealed class UserTokenConfiguration : IEntityTypeConfiguration<IdentityUserToken<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserToken<Guid>> builder) => builder.ToTable("user_tokens");
}

public sealed class RoleClaimConfiguration : IEntityTypeConfiguration<IdentityRoleClaim<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityRoleClaim<Guid>> builder)
    {
        builder.ToTable("role_claims");

        // The naming convention computed this FK name before the roles table was renamed
        // ("fk_role_claims_asp_net_roles_role_id"), so set it explicitly.
        builder.HasOne<IdentityRole<Guid>>()
            .WithMany()
            .HasForeignKey(rc => rc.RoleId)
            .HasConstraintName("fk_role_claims_roles_role_id");
    }
}
