namespace AiSupport.Api.Features.Tools;

// Everything a tool may know about WHO it's acting for, fixed by the server before the model is called. The model only
// chooses the tool's arguments (a product name, an order number): it can never choose the business, the assistant or
// the conversation, so a prompt like "look up orders of another shop" has nothing to work with. The business comes
// from the tenant context (the database filters), the rest from here.
public sealed class ToolContext(Guid assistantId, ToolChannel channel)
{
    public Guid AssistantId { get; } = assistantId;
    public ToolChannel Channel { get; } = channel;

    // The customer conversation, once it exists. Set by the public chat when the conversation is saved, which happens
    // when the model's first output arrives, before any tool runs. Null in the playground.
    public Guid? ConversationId { get; set; }
}

// Where the chat happens: the business testing its assistant, or a real customer.
public enum ToolChannel { Playground, CustomerChat }

public static class ToolNames
{
    public const string SearchProducts = "search_products";
    public const string CheckOrderStatus = "check_order_status";
    public const string CreateSupportTicket = "create_support_ticket";
}
