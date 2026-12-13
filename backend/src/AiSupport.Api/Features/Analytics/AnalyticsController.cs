using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Features.Analytics;

// GET /api/analytics/overview?days=30&utcOffsetMinutes=300: everything the dashboard shows, in one request.
// Token required (fallback policy); tenant-filtered like every other query.
[ApiController]
[Route("api/analytics")]
public sealed class AnalyticsController(AnalyticsService analytics) : ControllerBase
{
    [HttpGet("overview")]
    [ProducesResponseType<AnalyticsOverview>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AnalyticsOverview>> Overview(
        [FromQuery] int days = 30, [FromQuery] int utcOffsetMinutes = 0, CancellationToken cancellationToken = default)
    {
        // Fixed choices, not any number: each period is a known cost, and 7/30/90 are what the dashboard offers.
        if (!AnalyticsService.AllowedDays.Contains(days))
            ModelState.AddModelError(nameof(days), $"Days must be one of {string.Join(", ", AnalyticsService.AllowedDays)}.");
        if (Math.Abs(utcOffsetMinutes) > AnalyticsService.MaxOffsetMinutes)
            ModelState.AddModelError(nameof(utcOffsetMinutes), "The UTC offset must be between -840 and 840 minutes.");
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        return Ok(await analytics.OverviewAsync(days, utcOffsetMinutes, cancellationToken));
    }
}

public sealed record AnalyticsOverview(
    int Days, DateOnly From, DateOnly To, int UtcOffsetMinutes, DateTimeOffset GeneratedAtUtc,
    ActivityTotals Totals,
    IReadOnlyList<DailyActivity> Daily,
    IReadOnlyList<AssistantActivity> Assistants,
    StatusCounts ConversationStatus,
    IReadOnlyList<ToolUsage> Tools,
    KnowledgeSummary Knowledge,
    FollowUpSummary FollowUps);

// In the period, with the same figure for the period before (…Before) where a comparison means something.
// ActiveConversations: any message in the last 24 hours, whatever the period.
public sealed record ActivityTotals(
    int Conversations, int ConversationsBefore, int ActiveConversations, int CustomerMessages,
    int AiReplies, int AiRepliesBefore, int CompletedReplies, int StoppedReplies, int FailedReplies);

public sealed record DailyActivity(DateOnly Date, int Conversations, int CustomerMessages, int AiReplies);

public sealed record AssistantActivity(Guid Id, string Name, bool IsActive, int Conversations, int AiReplies);

public sealed record StatusCounts(int Open, int Resolved, int Escalated);

public sealed record ToolUsage(string Name, string Label, int Calls, int Succeeded, int AverageDurationMs);

public sealed record KnowledgeSummary(
    int Assistants, int ActiveAssistants, int Documents, int ReadyDocuments, int ProcessingDocuments, int FailedDocuments,
    int Chunks);

// What needs a person now: escalated conversations, tickets not closed, refunds waiting for approval.
public sealed record FollowUpSummary(int EscalatedConversations, int OpenTickets, int PendingRefunds);
