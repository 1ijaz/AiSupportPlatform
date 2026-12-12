using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// One message of a stored conversation. Customer messages are saved as soon as the model starts answering; the
// assistant's reply is saved when the stream ends, with how it ended (Outcome) and the sources it cited.
public sealed class ConversationMessage : ITenantOwned
{
    public const int ContentMaxLength = 20_000;   // customer input is capped at 2,000 by the API; replies by max tokens

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid BusinessId { get; private set; }   // stamped by AppDbContext
    public Guid ConversationId { get; private set; }

    // 0, 1, 2…: the order within the conversation. Unique per conversation, so two requests racing to append to the
    // same conversation can't both win (the second gets a unique-constraint error → 409). Timestamps can't do this:
    // two messages can share a millisecond.
    public int Sequence { get; private set; }

    public MessageRole Role { get; private set; }
    public string Content { get; private set; }

    // Assistant messages only: Completed, Stopped (the customer pressed Stop, or left), Failed (the AI went down midway).
    public MessageOutcome? Outcome { get; private set; }

    // Assistant messages only: the knowledge base excerpts the answer cited (stored as JSON in the row).
    public List<MessageSource> Sources { get; private set; } = [];

    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    private ConversationMessage(Guid conversationId, int sequence, MessageRole role, string content)
    {
        ConversationId = conversationId;
        Sequence = sequence;
        Role = role;
        Content = content.Length <= ContentMaxLength ? content : content[..ContentMaxLength];
    }

    private ConversationMessage()
    {
        Content = "";
    }

    internal static ConversationMessage Customer(Guid conversationId, int sequence, string content) =>
        new(conversationId, sequence, MessageRole.Customer,
            DomainText.Required(content, "Message", "Message", ContentMaxLength));

    internal static ConversationMessage Assistant(
        Guid conversationId, int sequence, string content, MessageOutcome outcome, IReadOnlyList<MessageSource> sources) =>
        new(conversationId, sequence, MessageRole.Assistant, content.Trim())
        {
            Outcome = outcome,
            Sources = [.. sources],
        };
}

public enum MessageRole
{
    Customer,
    Assistant,
}

public enum MessageOutcome
{
    Completed,
    Stopped,
    Failed,
}

// A cited excerpt, kept with the answer so the business can later see what it was based on (even if the document
// has since been deleted: hence the file name is copied, not just the id).
public sealed record MessageSource(int Number, Guid DocumentId, string FileName, int ChunkIndex, float Score);
