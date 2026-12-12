using AiSupport.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AiSupport.Api.Data.Configurations;

public sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.HasOne<Business>().WithMany().HasForeignKey(c => c.BusinessId).OnDelete(DeleteBehavior.Restrict);
        // Deleting an assistant deletes its conversations (and, by the cascade below, their messages).
        builder.HasOne<Assistant>().WithMany().HasForeignKey(c => c.AssistantId).OnDelete(DeleteBehavior.Cascade);

        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.Preview).IsRequired().HasMaxLength(Conversation.PreviewMaxLength);
        builder.Property(c => c.AccessTokenHash).IsRequired().HasMaxLength(64).IsFixedLength();

        // The list (8.2) is "this business's conversations, latest activity first", optionally per assistant.
        builder.HasIndex(c => new { c.BusinessId, c.LastMessageAtUtc });
        builder.HasIndex(c => new { c.AssistantId, c.LastMessageAtUtc });
    }
}

public sealed class ConversationMessageConfiguration : IEntityTypeConfiguration<ConversationMessage>
{
    public void Configure(EntityTypeBuilder<ConversationMessage> builder)
    {
        builder.ToTable("conversation_messages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();

        builder.HasOne<Conversation>().WithMany().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Business>().WithMany().HasForeignKey(m => m.BusinessId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.Outcome).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.Content).IsRequired().HasMaxLength(ConversationMessage.ContentMaxLength);

        // Cited sources: a small list that's always read with its message, never queried on its own, so a JSON column
        // (PostgreSQL jsonb) rather than another table. EF Core 10 maps a collection of records as a COMPLEX type.
        builder.ComplexCollection(m => m.Sources, sources => sources.ToJson());

        // Order within a conversation, and the guard against two requests appending the same position.
        builder.HasIndex(m => new { m.ConversationId, m.Sequence }).IsUnique();
    }
}
