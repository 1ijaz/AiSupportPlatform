using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Tools;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Analytics;

// DASHBOARD NUMBERS (Phase 11). Every figure is an aggregate computed IN THE DATABASE (COUNT / GROUP BY): the API never loads
// rows to count them in C#, so the cost stays the same whether a business has 10 or 100,000 messages. All queries go
// through the tenant filter like everything else, so a business only ever counts its own data.
//
// Periods are whole LOCAL days: the browser sends its UTC offset, "today" is the caller's today, and daily buckets are cut
// at the caller's midnight (a message at 01:00 in Karachi belongs to that day, not to "yesterday in UTC").
public sealed class AnalyticsService(AppDbContext db, TimeProvider clock)
{
    public static readonly int[] AllowedDays = [7, 30, 90];
    public const int MaxOffsetMinutes = 14 * 60;   // UTC-14 … UTC+14 covers every real time zone

    public async Task<AnalyticsOverview> OverviewAsync(int days, int utcOffsetMinutes, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var period = AnalyticsPeriod.For(now, days, utcOffsetMinutes);
        var (start, previousStart) = (period.StartUtc, period.PreviousStartUtc);
        var offset = utcOffsetMinutes;

        // ── Totals for the period (and the period before it, for "▲ 12 %" comparisons) ──
        var conversations = db.Conversations.AsNoTracking();
        var messages = db.ConversationMessages.AsNoTracking();
        var started = await conversations.CountAsync(c => c.StartedAtUtc >= start, cancellationToken);
        var startedBefore = await conversations.CountAsync(
            c => c.StartedAtUtc >= previousStart && c.StartedAtUtc < start, cancellationToken);
        var active = await conversations.CountAsync(c => c.LastMessageAtUtc >= now.AddHours(-24), cancellationToken);

        var byRoleAndOutcome = await messages
            .Where(m => m.CreatedAtUtc >= start)
            .GroupBy(m => new { m.Role, m.Outcome })
            .Select(g => new { g.Key.Role, g.Key.Outcome, Count = g.Count() })
            .ToListAsync(cancellationToken);
        int Replies(MessageOutcome? outcome) => byRoleAndOutcome
            .Where(x => x.Role == MessageRole.Assistant && (outcome == null || x.Outcome == outcome)).Sum(x => x.Count);
        var repliesBefore = await messages.CountAsync(
            m => m.Role == MessageRole.Assistant && m.CreatedAtUtc >= previousStart && m.CreatedAtUtc < start, cancellationToken);

        // ── Daily trend: one GROUP BY per table, bucketed by LOCAL date, then every day filled in (days without
        //    activity are zeros, not gaps, so the chart's x-axis is continuous) ──
        var conversationsPerDay = await conversations
            .Where(c => c.StartedAtUtc >= start)
            .GroupBy(c => c.StartedAtUtc.AddMinutes(offset).Date)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => DateOnly.FromDateTime(x.Day), x => x.Count, cancellationToken);
        var messagesPerDay = await messages
            .Where(m => m.CreatedAtUtc >= start)
            .GroupBy(m => new { Day = m.CreatedAtUtc.AddMinutes(offset).Date, m.Role })
            .Select(g => new { g.Key.Day, g.Key.Role, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var daily = Enumerable.Range(0, days)
            .Select(i => period.From.AddDays(i))
            .Select(day => new DailyActivity(
                day,
                conversationsPerDay.GetValueOrDefault(day),
                messagesPerDay.Where(x => DateOnly.FromDateTime(x.Day) == day && x.Role == MessageRole.Customer).Sum(x => x.Count),
                messagesPerDay.Where(x => DateOnly.FromDateTime(x.Day) == day && x.Role == MessageRole.Assistant).Sum(x => x.Count)))
            .ToList();

        // ── Per assistant (every assistant listed, also those without conversations) ──
        // (Correlated COUNT subqueries, one row per assistant; sorted after loading: EF can't ORDER BY a record's property.)
        var perAssistant = (await db.Assistants.AsNoTracking()
                .Select(a => new
                {
                    a.Id, a.Name, a.IsActive,
                    Conversations = db.Conversations.Count(c => c.AssistantId == a.Id && c.StartedAtUtc >= start),
                    Replies = db.ConversationMessages.Count(m => m.Role == MessageRole.Assistant && m.CreatedAtUtc >= start
                        && db.Conversations.Any(c => c.Id == m.ConversationId && c.AssistantId == a.Id)),
                })
                .ToListAsync(cancellationToken))
            .OrderByDescending(a => a.Conversations).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(a => new AssistantActivity(a.Id, a.Name, a.IsActive, a.Conversations, a.Replies))
            .ToList();

        // ── Conversation status right now (a work queue: not limited to the period) ──
        var byStatus = await conversations
            .GroupBy(c => c.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);

        // ── Tools: how often each was used in the period and how it went (customer chats AND playground tests) ──
        var tools = (await db.ToolCalls.AsNoTracking()
                .Where(t => t.CreatedAtUtc >= start)
                .GroupBy(t => t.ToolName)
                .Select(g => new
                {
                    Name = g.Key,
                    Calls = g.Count(),
                    Succeeded = g.Count(t => t.Outcome == ToolCallOutcome.Succeeded),
                    AverageMs = g.Average(t => (double)t.DurationMs),
                })
                .ToListAsync(cancellationToken))
            .Select(t => new ToolUsage(t.Name, ToolLabels.For(t.Name), t.Calls, t.Succeeded, (int)Math.Round(t.AverageMs)))
            .OrderByDescending(t => t.Calls)
            .ToList();

        // ── Knowledge base and follow-ups (current state) ──
        var documents = await db.Documents.AsNoTracking()
            .GroupBy(d => d.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);
        var knowledge = new KnowledgeSummary(
            await db.Assistants.CountAsync(cancellationToken),
            await db.Assistants.CountAsync(a => a.IsActive, cancellationToken),
            documents.Values.Sum(),
            documents.GetValueOrDefault(DocumentStatus.Ready),
            documents.GetValueOrDefault(DocumentStatus.Uploaded) + documents.GetValueOrDefault(DocumentStatus.Processing),
            documents.GetValueOrDefault(DocumentStatus.Failed),
            await db.DocumentChunks.CountAsync(cancellationToken));
        var followUps = new FollowUpSummary(
            byStatus.GetValueOrDefault(ConversationStatus.Escalated),
            await db.SupportTickets.CountAsync(t => t.Status != TicketStatus.Closed, cancellationToken),
            await db.RefundRequests.CountAsync(r => r.Status == RefundStatus.Pending, cancellationToken));

        return new AnalyticsOverview(
            days, period.From, period.To, utcOffsetMinutes, now,
            new ActivityTotals(started, startedBefore, active,
                byRoleAndOutcome.Where(x => x.Role == MessageRole.Customer).Sum(x => x.Count),
                Replies(null), repliesBefore, Replies(MessageOutcome.Completed), Replies(MessageOutcome.Stopped),
                Replies(MessageOutcome.Failed)),
            daily,
            perAssistant,
            new StatusCounts(
                byStatus.GetValueOrDefault(ConversationStatus.Open),
                byStatus.GetValueOrDefault(ConversationStatus.Resolved),
                byStatus.GetValueOrDefault(ConversationStatus.Escalated)),
            tools,
            knowledge,
            followUps);
    }
}

// The requested period as local dates and as UTC instants. Pure (no clock, no database): unit-tested on its own.
public sealed record AnalyticsPeriod(DateOnly From, DateOnly To, DateTimeOffset StartUtc, DateTimeOffset PreviousStartUtc)
{
    public static AnalyticsPeriod For(DateTimeOffset nowUtc, int days, int utcOffsetMinutes)
    {
        var offset = TimeSpan.FromMinutes(utcOffsetMinutes);
        var today = DateOnly.FromDateTime(nowUtc.ToOffset(offset).DateTime);
        var from = today.AddDays(-(days - 1));   // "last 7 days" = today and the 6 days before it
        var startUtc = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), offset).ToUniversalTime();
        return new AnalyticsPeriod(from, today, startUtc, startUtc.AddDays(-days));
    }
}
