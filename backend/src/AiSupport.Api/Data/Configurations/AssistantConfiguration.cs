using AiSupport.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AiSupport.Api.Data.Configurations;

public sealed class AssistantConfiguration : IEntityTypeConfiguration<Assistant>
{
    public void Configure(EntityTypeBuilder<Assistant> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();

        // Tenant owner. Restrict: a business can't be deleted while it still has assistants.
        // The index on business_id (created for the FK) serves the tenant filter on every query.
        builder.HasOne<Business>()
            .WithMany()
            .HasForeignKey(a => a.BusinessId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(a => a.Name).IsRequired().HasMaxLength(Assistant.NameMaxLength);
        builder.Property(a => a.Description).HasMaxLength(Assistant.DescriptionMaxLength);
        builder.Property(a => a.WelcomeMessage).IsRequired().HasMaxLength(Assistant.WelcomeMessageMaxLength);
        builder.Property(a => a.SystemInstructions).IsRequired().HasMaxLength(Assistant.SystemInstructionsMaxLength);

        // Globally unique: the public chat (Phase 7) finds an assistant by key alone, before any tenant is known.
        builder.Property(a => a.PublicKey).IsRequired().HasMaxLength(Assistant.PublicKeyLength).IsFixedLength();
        builder.HasIndex(a => a.PublicKey).IsUnique();

        // Phase 13: a PostgreSQL text[] column (Npgsql maps List<string> to an array). Existing rows get an empty list.
        builder.Property(a => a.WebSearchDomains).IsRequired().HasDefaultValueSql("'{}'::text[]");
    }
}
