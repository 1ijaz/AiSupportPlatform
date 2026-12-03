using AiSupport.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AiSupport.Api.Data.Configurations;

public sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public void Configure(EntityTypeBuilder<Document> builder)
    {
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();

        builder.HasOne<Business>().WithMany().HasForeignKey(d => d.BusinessId).OnDelete(DeleteBehavior.Restrict);

        // CASCADE: deleting an assistant deletes its documents' rows in the same statement. The FILES on disk
        // aren't covered by the database, so AssistantService deletes those explicitly.
        builder.HasOne<Assistant>().WithMany().HasForeignKey(d => d.AssistantId).OnDelete(DeleteBehavior.Cascade);

        builder.Property(d => d.FileName).IsRequired().HasMaxLength(Document.FileNameMaxLength);
        builder.Property(d => d.StorageKey).IsRequired().HasMaxLength(200);
        builder.Property(d => d.Error).HasMaxLength(Document.ErrorMaxLength);

        // Enums as TEXT ("Ready"), not numbers (2): readable in SQL, and reordering the enum can't silently
        // change the meaning of stored rows.
        builder.Property(d => d.Kind).HasConversion<string>().HasMaxLength(10);
        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);

        // "Documents of this assistant, newest first" is THE query; this index serves it.
        builder.HasIndex(d => new { d.AssistantId, d.CreatedAtUtc });
    }
}

public sealed class DocumentContentConfiguration : IEntityTypeConfiguration<DocumentContent>
{
    public void Configure(EntityTypeBuilder<DocumentContent> builder)
    {
        builder.ToTable("document_contents");
        builder.HasKey(c => c.DocumentId);   // shared primary key = strict 1:1 with documents

        builder.HasOne<Document>().WithOne().HasForeignKey<DocumentContent>(c => c.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Business>().WithMany().HasForeignKey(c => c.BusinessId).OnDelete(DeleteBehavior.Restrict);

        // Unbounded "text" on purpose; the size cap is enforced in code (DocumentContent.MaxCharacters).
        builder.Property(c => c.Text).IsRequired();
    }
}

public sealed class DocumentChunkConfiguration : IEntityTypeConfiguration<DocumentChunk>
{
    public void Configure(EntityTypeBuilder<DocumentChunk> builder)
    {
        builder.ToTable("document_chunks");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();   // the same id is used in Qdrant, so we generate it

        builder.HasOne<Document>().WithMany().HasForeignKey(c => c.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Business>().WithMany().HasForeignKey(c => c.BusinessId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(c => c.Text).IsRequired();   // length bounded by Ai:Chunking:ChunkSize
        builder.Property(c => c.Index).HasColumnName("chunk_index");   // "index" is an SQL keyword: confusing in queries

        // One row per position; also serves "all chunks of a document, in order".
        builder.HasIndex(c => new { c.DocumentId, c.Index }).IsUnique();
    }
}
