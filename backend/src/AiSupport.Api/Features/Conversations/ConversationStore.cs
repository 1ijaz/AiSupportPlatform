using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Chat;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AiSupport.Api.Features.Conversations;

// Reading and writing stored conversations for the CUSTOMER chat (8.1). Runs inside the public chat request, after the
// tenant has been set from the assistant's public key, so every query here is tenant-filtered as usual.
public interface IConversationStore
{
    // The customer's conversation, if the id belongs to this assistant AND the token matches; otherwise null (→ 404).
    Task<Conversation?> FindForCustomerAsync(Guid assistantId, Guid conversationId, string? accessToken, CancellationToken cancellationToken);

    // The last messages, oldest first, as turns for the prompt. Failed replies are left out (they'd only confuse the
    // model); stopped ones stay, because the customer saw them.
    Task<IReadOnlyList<ChatTurn>> RecentHistoryAsync(Guid conversationId, int maxMessages, CancellationToken cancellationToken);

    // Starts the conversation if needed and saves the customer's message. Returns the new access token when it started.
    Task<(Conversation Conversation, string? NewAccessToken)> SaveCustomerMessageAsync(
        Conversation? existing, Guid assistantId, string content, CancellationToken cancellationToken);

    Task SaveAssistantMessageAsync(Conversation conversation, string content, MessageOutcome outcome,
        IReadOnlyList<MessageSource> sources, CancellationToken cancellationToken);

    Task<IReadOnlyList<ConversationMessage>> MessagesAsync(Guid conversationId, CancellationToken cancellationToken);
}

public sealed class ConversationStore(AppDbContext db) : IConversationStore
{
    public async Task<Conversation?> FindForCustomerAsync(
        Guid assistantId, Guid conversationId, string? accessToken, CancellationToken cancellationToken)
    {
        var conversation = await db.Conversations
            .SingleOrDefaultAsync(c => c.Id == conversationId && c.AssistantId == assistantId, cancellationToken);
        // Same answer for "no such conversation" and "wrong token": nothing to learn by guessing ids.
        return conversation is not null && conversation.HasAccessToken(accessToken) ? conversation : null;
    }

    public async Task<IReadOnlyList<ChatTurn>> RecentHistoryAsync(
        Guid conversationId, int maxMessages, CancellationToken cancellationToken)
    {
        var recent = await db.ConversationMessages
            .Where(m => m.ConversationId == conversationId && m.Outcome != MessageOutcome.Failed && m.Content != "")
            .OrderByDescending(m => m.Sequence)
            .Take(maxMessages)
            .Select(m => new { m.Sequence, m.Role, m.Content })
            .ToListAsync(cancellationToken);

        return recent
            .OrderBy(m => m.Sequence)
            .Select(m => new ChatTurn(m.Role == MessageRole.Customer ? "user" : "assistant", m.Content))
            .ToList();
    }

    public async Task<(Conversation Conversation, string? NewAccessToken)> SaveCustomerMessageAsync(
        Conversation? existing, Guid assistantId, string content, CancellationToken cancellationToken)
    {
        string? token = null;
        var conversation = existing;
        if (conversation is null)
        {
            (conversation, token) = Conversation.Start(assistantId, content);
            db.Conversations.Add(conversation);
        }

        db.ConversationMessages.Add(conversation.AddCustomerMessage(content));
        await SaveAsync(cancellationToken);
        return (conversation, token);
    }

    public async Task SaveAssistantMessageAsync(Conversation conversation, string content, MessageOutcome outcome,
        IReadOnlyList<MessageSource> sources, CancellationToken cancellationToken)
    {
        db.ConversationMessages.Add(conversation.AddAssistantMessage(content, outcome, sources));
        await SaveAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ConversationMessage>> MessagesAsync(Guid conversationId, CancellationToken cancellationToken) =>
        await db.ConversationMessages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.Sequence)
            .ToListAsync(cancellationToken);

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two messages raced for the same position (two tabs sending at once): the second one loses.
            throw new ConversationBusyException();
        }
    }
}

public sealed class ConversationBusyException()
    : Exception("Another message in this conversation is being answered. Please wait for it to finish.");
