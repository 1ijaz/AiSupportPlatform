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

    // Set ONLY by the job that resumes a paused agent after a person approved a refund (10.3): the refund tool acts on
    // this approval and nothing else. Always null during a chat, whatever the model or the customer says.
    public Guid? ApprovedRefundId { get; init; }

    // Set when this answer ended by pausing for a person (10.3), so the chat can tell the customer to expect an update.
    public bool AwaitingApproval { get; set; }
}

// Where the chat happens: the business testing its assistant, or a real customer.
public enum ToolChannel { Playground, CustomerChat }

public static class ToolNames
{
    public const string SearchProducts = "search_products";
    public const string CheckOrderStatus = "check_order_status";
    public const string CreateSupportTicket = "create_support_ticket";
    public const string RequestRefund = "request_refund";
    public const string SearchWeb = "search_web";
}

// What the PEOPLE see while a tool runs ("Checking the order…" in the chat, labels on the conversation page): plain
// words instead of function names, which are an implementation detail.
public static class ToolLabels
{
    public static string For(string toolName) => toolName switch
    {
        ToolNames.SearchProducts => "Looking up products",
        ToolNames.CheckOrderStatus => "Checking the order",
        ToolNames.CreateSupportTicket => "Creating a support ticket",
        ToolNames.RequestRefund => "Requesting a refund",
        ToolNames.SearchWeb => "Searching the web",
        _ => "Looking something up",
    };
}
