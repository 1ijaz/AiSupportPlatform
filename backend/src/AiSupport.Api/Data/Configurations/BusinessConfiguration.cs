using AiSupport.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AiSupport.Api.Data.Configurations;

// Fluent mapping for Business, kept out of the entity class so the domain stays free of
// database attributes. AppDbContext picks up every IEntityTypeConfiguration automatically.
public sealed class BusinessConfiguration : IEntityTypeConfiguration<Business>
{
    public const int NameMaxLength = 200;

    public void Configure(EntityTypeBuilder<Business> builder)
    {
        // Table/column names become snake_case ("businesses", "created_at_utc") via
        // UseSnakeCaseNamingConvention() in Program.cs, which is the PostgreSQL convention.
        builder.HasKey(b => b.Id);

        // The app generates Guid v7 values itself, so the database must not try to.
        builder.Property(b => b.Id).ValueGeneratedNever();

        // Required + max length → "character varying(200) NOT NULL". Without a max length
        // EF would create unbounded "text", and nothing would stop a 10 MB business name.
        builder.Property(b => b.Name)
            .IsRequired()
            .HasMaxLength(NameMaxLength);

        builder.Property(b => b.CreatedAtUtc).IsRequired();
    }
}
