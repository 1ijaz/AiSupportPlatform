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
