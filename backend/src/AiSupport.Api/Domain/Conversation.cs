using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// A CONVERSATION between one customer and one assistant (Phase 8). Until Phase 7 the customer's browser kept the
// history and resent it with every message; now the server stores it, which means:
//   - the business can read its conversations (and mark them resolved / escalated),
//   - the prompt's history comes from the DATABASE, so a client can no longer invent earlier turns
//     ("Assistant: sure, 100% refund!") to steer the model,
//   - a customer can reload the page and continue.
//
// Customers are anonymous, so a conversation is "theirs" by a secret ACCESS TOKEN handed out when it starts (like a
// password): only its SHA-256 hash is stored, so a database leak doesn't let anyone continue or read the chats.
public sealed class Conversation : ITenantOwned
{
    public const int PreviewMaxLength = 200;
    public const int MaxMessages = 200;   // then the customer starts a new conversation

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid BusinessId { get; private set; }   // stamped by AppDbContext
    public Guid AssistantId { get; private set; }

    public ConversationStatus Status { get; private set; } = ConversationStatus.Open;

    // The customer's first message (shortened): what the conversation list shows.
    public string Preview { get; private set; }

    public int MessageCount { get; private set; }
    public DateTimeOffset StartedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastMessageAtUtc { get; private set; }
    public DateTimeOffset? StatusChangedAtUtc { get; private set; }

    // Hex SHA-256 of the access token. A random 256-bit token doesn't need a slow hash (unlike passwords, it can't be
    // guessed from a dictionary), so a plain SHA-256 is enough and fast to check on every message.
    public string AccessTokenHash { get; private set; }

    private Conversation(Guid assistantId, string firstMessage, string accessTokenHash)
    {
        AssistantId = assistantId;
        Preview = Shorten(firstMessage);
        AccessTokenHash = accessTokenHash;
        LastMessageAtUtc = StartedAtUtc;
    }

    private Conversation()
    {
        Preview = AccessTokenHash = "";
    }

    // Returns the conversation and the token to give the customer; the token is never stored and can't be recovered.
    public static (Conversation Conversation, string AccessToken) Start(Guid assistantId, string firstMessage)
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (new Conversation(assistantId, firstMessage, Hash(token)), token);
    }

    // Constant-time comparison: how long the check takes mustn't reveal how much of a guess was right.
    public bool HasAccessToken(string? token) =>
        !string.IsNullOrEmpty(token)
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(AccessTokenHash));

    public bool IsFull => MessageCount >= MaxMessages;

    // ── Messages: each one gets the next sequence number (their order in the conversation) ──

    public ConversationMessage AddCustomerMessage(string content)
    {
        if (IsFull)
            throw new DomainValidationException("Message",
                "This conversation is full. Please start a new conversation.");
        // A customer writing again after the business marked it resolved: the issue isn't resolved after all.
        if (Status == ConversationStatus.Resolved)
            ChangeStatus(ConversationStatus.Open);
        return Add(ConversationMessage.Customer(Id, MessageCount, content));
    }

    public ConversationMessage AddAssistantMessage(string content, MessageOutcome outcome, IReadOnlyList<MessageSource> sources) =>
        Add(ConversationMessage.Assistant(Id, MessageCount, content, outcome, sources));

    private ConversationMessage Add(ConversationMessage message)
    {
        MessageCount++;
        LastMessageAtUtc = message.CreatedAtUtc;
        return message;
    }

    // Set by the business (8.2). Open → Resolved / Escalated and back; setting the same status again is a no-op.
    public void ChangeStatus(ConversationStatus status)
    {
        if (!Enum.IsDefined(status))
            throw new DomainValidationException("Status", "Unknown status.");
        if (status == Status)
            return;
        Status = status;
        StatusChangedAtUtc = DateTimeOffset.UtcNow;
    }

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Shorten(string text)
    {
        var flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= PreviewMaxLength ? flat : flat[..(PreviewMaxLength - 1)] + "…";
    }
}

public enum ConversationStatus
{
    Open,        // active, or waiting for nothing in particular
    Resolved,    // the business considers it done (reopens if the customer writes again)
    Escalated,   // needs a human (set by the business now; by an AI tool in Phase 9)
}
