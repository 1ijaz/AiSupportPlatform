using AiSupport.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AiSupport.Api.Data.Configurations;

public sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasOne<Business>().WithMany().HasForeignKey(p => p.BusinessId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(p => p.Sku).IsRequired().HasMaxLength(Product.SkuMaxLength);
        builder.Property(p => p.Name).IsRequired().HasMaxLength(Product.NameMaxLength);
        builder.Property(p => p.Description).HasMaxLength(Product.DescriptionMaxLength);
        builder.Property(p => p.Price).HasPrecision(10, 2);   // money: exact decimal, never float
        builder.Property(p => p.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        builder.Ignore(p => p.Availability);

        builder.HasIndex(p => new { p.BusinessId, p.Sku }).IsUnique();
    }
}

public sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.HasOne<Business>().WithMany().HasForeignKey(o => o.BusinessId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(o => o.OrderNumber).IsRequired().HasMaxLength(Order.OrderNumberMaxLength);
        builder.Property(o => o.CustomerEmail).IsRequired().HasMaxLength(Order.EmailMaxLength);
        builder.Property(o => o.CustomerName).IsRequired().HasMaxLength(Order.NameMaxLength);
        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(o => o.Total).HasPrecision(10, 2);
        builder.Property(o => o.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        builder.Property(o => o.Carrier).HasMaxLength(50);
        builder.Property(o => o.TrackingNumber).HasMaxLength(50);
        builder.ComplexCollection(o => o.Items, items => items.ToJson());

        // The lookup is "this business's order with this number"; the email is then compared in code.
        builder.HasIndex(o => new { o.BusinessId, o.OrderNumber }).IsUnique();
    }
}

public sealed class ToolCallConfiguration : IEntityTypeConfiguration<ToolCall>
{
    public void Configure(EntityTypeBuilder<ToolCall> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.HasOne<Business>().WithMany().HasForeignKey(t => t.BusinessId).OnDelete(DeleteBehavior.Restrict);
        // The log belongs to what it describes: deleting an assistant or a conversation (the customer's data) deletes
        // its tool calls too, including the masked arguments.
        builder.HasOne<Assistant>().WithMany().HasForeignKey(t => t.AssistantId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(t => t.ConversationId).OnDelete(DeleteBehavior.Cascade);

        builder.Property(t => t.Channel).IsRequired().HasMaxLength(20);
        builder.Property(t => t.ToolName).IsRequired().HasMaxLength(ToolCall.NameMaxLength);
        builder.Property(t => t.Arguments).IsRequired().HasMaxLength(ToolCall.ArgumentsMaxLength);
        builder.Property(t => t.Outcome).HasConversion<string>().HasMaxLength(20);
        builder.Property(t => t.Summary).HasMaxLength(ToolCall.SummaryMaxLength);
        builder.Property(t => t.Reference).HasMaxLength(ToolCall.ReferenceMaxLength);

        builder.HasIndex(t => new { t.ConversationId, t.ToolName, t.Outcome });
        builder.HasIndex(t => new { t.BusinessId, t.CreatedAtUtc });
    }
}

public sealed class SupportTicketConfiguration : IEntityTypeConfiguration<SupportTicket>
{
    public void Configure(EntityTypeBuilder<SupportTicket> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.HasOne<Business>().WithMany().HasForeignKey(t => t.BusinessId).OnDelete(DeleteBehavior.Restrict);
        // A ticket is the business's work item: it outlives the assistant and the conversation (the links become null).
        builder.HasOne<Assistant>().WithMany().HasForeignKey(t => t.AssistantId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(t => t.ConversationId).OnDelete(DeleteBehavior.SetNull);

        builder.Property(t => t.Reference).IsRequired().HasMaxLength(SupportTicket.ReferenceLength);
        builder.Property(t => t.Channel).IsRequired().HasMaxLength(20);
        builder.Property(t => t.CustomerName).IsRequired().HasMaxLength(SupportTicket.NameMaxLength);
        builder.Property(t => t.CustomerEmail).IsRequired().HasMaxLength(SupportTicket.EmailMaxLength);
        builder.Property(t => t.Subject).IsRequired().HasMaxLength(SupportTicket.SubjectMaxLength);
        builder.Property(t => t.Description).IsRequired().HasMaxLength(SupportTicket.DescriptionMaxLength);
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(t => new { t.BusinessId, t.Reference }).IsUnique();
        // At most ONE ticket per conversation, enforced by the database too (two concurrent tool calls can't both win).
        builder.HasIndex(t => t.ConversationId).IsUnique().HasFilter("conversation_id IS NOT NULL");
        builder.HasIndex(t => new { t.BusinessId, t.Status, t.CreatedAtUtc });
    }
}

public sealed class RefundRequestConfiguration : IEntityTypeConfiguration<RefundRequest>
{
    public void Configure(EntityTypeBuilder<RefundRequest> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<Business>().WithMany().HasForeignKey(r => r.BusinessId).OnDelete(DeleteBehavior.Restrict);
        // Like tickets: a refund decision is the business's record and outlives the assistant and the conversation.
        builder.HasOne<Assistant>().WithMany().HasForeignKey(r => r.AssistantId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(r => r.ConversationId).OnDelete(DeleteBehavior.SetNull);

        builder.Property(r => r.Reference).IsRequired().HasMaxLength(RefundRequest.ReferenceLength);
        builder.Property(r => r.OrderNumber).IsRequired().HasMaxLength(Order.OrderNumberMaxLength);
        builder.Property(r => r.Amount).HasPrecision(10, 2);
        builder.Property(r => r.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        builder.Property(r => r.Reason).IsRequired().HasMaxLength(RefundRequest.ReasonMaxLength);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.DecidedBy).HasMaxLength(RefundRequest.DecidedByMaxLength);
        builder.Property(r => r.DecisionNote).HasMaxLength(RefundRequest.NoteMaxLength);
        builder.Property(r => r.ResultNote).HasMaxLength(RefundRequest.NoteMaxLength);
        // TEXT, not jsonb: jsonb re-orders object keys, and System.Text.Json needs a polymorphic object's "$type" key
        // FIRST, so a session stored as jsonb no longer deserializes (found by the 10.3 tests). Stored exactly as written.
        builder.Property(r => r.AgentSession).HasColumnType("text");
        builder.Property(r => r.PendingApprovals).HasColumnType("text");
        builder.Ignore(r => r.IsResumed);
        // Two people deciding at the same moment: PostgreSQL's xmin (row version) makes the second save fail → 409.
        builder.Property<uint>("Version").IsRowVersion();

        builder.HasIndex(r => new { r.BusinessId, r.Reference }).IsUnique();
        // At most ONE open-or-done refund per order, enforced by the database as well (two chats racing can't both win).
        builder.HasIndex(r => new { r.BusinessId, r.OrderNumber }).IsUnique()
            .HasFilter("status IN ('Pending', 'Approved', 'Refunded')");
        builder.HasIndex(r => new { r.BusinessId, r.Status, r.RequestedAtUtc });
        builder.HasIndex(r => r.ConversationId);
    }
}
