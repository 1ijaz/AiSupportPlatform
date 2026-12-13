using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Tools;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Conversations;

public interface IConversationService
{
    Task<PagedResponse<ConversationSummaryResponse>> ListAsync(ConversationListQuery query, CancellationToken cancellationToken);
    Task<ConversationDetailResponse?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<ConversationSummaryResponse?> ChangeStatusAsync(Guid id, ConversationStatus status, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
    Task<ConversationActivityResponse?> ActivityAsync(Guid id, CancellationToken cancellationToken);
}

// The BUSINESS's view of its customers' conversations (8.2). Like every admin feature, tenant isolation comes from the
// query filters: another business's conversation id is simply "not found".
public sealed class ConversationService(AppDbContext db) : IConversationService
{
    public async Task<PagedResponse<ConversationSummaryResponse>> ListAsync(
        ConversationListQuery query, CancellationToken cancellationToken)
    {
        var conversations = db.Conversations.AsQueryable();
        if (query.AssistantId is { } assistantId)
            conversations = conversations.Where(c => c.AssistantId == assistantId);
        if (query.Status is { } status)
            conversations = conversations.Where(c => c.Status == status);
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            // ILIKE = case-insensitive LIKE (PostgreSQL). The search text is escaped, so "%" or "_" typed by the user
            // match themselves instead of acting as wildcards.
            var pattern = $"%{EscapeLike(query.Q.Trim())}%";
            conversations = conversations.Where(c => EF.Functions.ILike(c.Preview, pattern, @"\"));
        }

        // Two queries: the total, then one page. OFFSET paging is fine at this scale (thousands of rows); for millions,
        // keyset paging ("after this LastMessageAtUtc") avoids scanning the skipped rows.
        var total = await conversations.CountAsync(cancellationToken);
        var items = await Summaries(conversations
                .OrderByDescending(c => c.LastMessageAtUtc)
                .ThenByDescending(c => c.Id)   // a stable order, so rows don't jump between pages
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize))
            .ToListAsync(cancellationToken);

        return new PagedResponse<ConversationSummaryResponse>(items, query.Page, query.PageSize, total);
    }

    public async Task<ConversationDetailResponse?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var header = await db.Conversations.Where(c => c.Id == id)
            .Join(db.Assistants, c => c.AssistantId, a => a.Id, (c, a) => new { Conversation = c, AssistantName = a.Name })
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (header is null)
            return null;

        var c = header.Conversation;
        var messages = await db.ConversationMessages.AsNoTracking()
            .Where(m => m.ConversationId == id)
            .OrderBy(m => m.Sequence)
            .ToListAsync(cancellationToken);

        return new ConversationDetailResponse(
            c.Id, c.AssistantId, header.AssistantName, c.Status, c.Preview, c.MessageCount,
            c.StartedAtUtc, c.LastMessageAtUtc, c.StatusChangedAtUtc,
            messages.Select(m => new ConversationMessageResponse(
                m.Id, m.Sequence, m.Role, m.Content, m.Outcome, m.Sources, m.CreatedAtUtc)).ToList());
    }

    // 9.4: what the assistant DID in this conversation (tool calls from the audit log, oldest first) and its ticket.
    public async Task<ConversationActivityResponse?> ActivityAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!await db.Conversations.AnyAsync(c => c.Id == id, cancellationToken))
            return null;

        var calls = await db.ToolCalls.AsNoTracking()
            .Where(t => t.ConversationId == id)
            .OrderBy(t => t.CreatedAtUtc).ThenBy(t => t.Id)
            .ToListAsync(cancellationToken);
        var ticket = await db.SupportTickets.AsNoTracking()
            .Where(t => t.ConversationId == id)
            .Select(t => new ConversationTicketResponse(t.Id, t.Reference, t.Status, t.Subject))
            .FirstOrDefaultAsync(cancellationToken);

        return new ConversationActivityResponse(
            calls.Select(t => new ToolCallResponse(t.Id, t.ToolName, ToolLabels.For(t.ToolName), t.Outcome, t.Summary,
                t.Arguments, t.DurationMs, t.CreatedAtUtc)).ToList(),
            ticket);
    }

    public async Task<ConversationSummaryResponse?> ChangeStatusAsync(
        Guid id, ConversationStatus status, CancellationToken cancellationToken)
    {
        var conversation = await db.Conversations.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (conversation is null)
            return null;

        conversation.ChangeStatus(status);   // unknown values → DomainValidationException → 400
        await db.SaveChangesAsync(cancellationToken);
        return await Summaries(db.Conversations.Where(c => c.Id == id)).SingleAsync(cancellationToken);
    }

    // One DELETE statement; the database cascades to the messages.
    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Conversations.Where(c => c.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;

    // Joined with the assistant for its name; both sides are tenant-filtered.
    private IQueryable<ConversationSummaryResponse> Summaries(IQueryable<Conversation> conversations) =>
        conversations.Join(db.Assistants, c => c.AssistantId, a => a.Id, (c, a) => new ConversationSummaryResponse(
            c.Id, c.AssistantId, a.Name, c.Status, c.Preview, c.MessageCount, c.StartedAtUtc, c.LastMessageAtUtc));

    private static string EscapeLike(string text) =>
        text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
