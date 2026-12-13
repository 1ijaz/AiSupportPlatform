using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AiSupport.Api.Features.Analytics;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.PublicChat;
using AiSupport.Api.Features.Tools;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.IntegrationTests.Analytics;

// Phase 11: the dashboard figures, computed in SQL, per business, per LOCAL day.
public sealed class AnalyticsTests(ApiFactory api)
{
    private static readonly JsonSerializerOptions Json = KnowledgeBaseHelpers.Json;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";

    private async Task<AssistantResponse> AssistantAsync(HttpClient owner, string name, bool canRequestRefunds = false)
    {
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest(name, null, "Hi", "Be brief.", true, CanRequestRefunds: canRequestRefunds), _ct);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<AssistantResponse>(Json, _ct))!;
    }

    private async Task<(Guid Id, string Token)> ChatAsync(AssistantResponse assistant, string message, Guid? id = null, string? token = null)
    {
        using var anonymous = api.CreateClient();
        var response = await anonymous.PostAsJsonAsync($"/api/public/assistants/{assistant.PublicKey}/chat/stream",
            new PublicChatRequest(message, id, token), _ct);
        response.EnsureSuccessStatusCode();
        var start = JsonDocument.Parse((await response.Content.ReadAsStringAsync(_ct))
            .Split('\n').First(l => l.StartsWith("data: ", StringComparison.Ordinal))["data: ".Length..]).RootElement;
        return (start.GetProperty("conversationId").GetGuid(),
            start.TryGetProperty("conversationToken", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : token!);
    }

    private async Task<AnalyticsOverview> OverviewAsync(HttpClient owner, int days = 30, int offset = 0) =>
        (await owner.GetFromJsonAsync<AnalyticsOverview>($"/api/analytics/overview?days={days}&utcOffsetMinutes={offset}", Json, _ct))!;

    // Moves a conversation (and its messages) back in time: the API only ever creates "now".
    private async Task MoveAsync(Guid businessId, Guid conversationId, DateTimeOffset when)
    {
        await using var scoped = api.CreateDbContext(businessId);
        await scoped.Db.Conversations.Where(c => c.Id == conversationId).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.StartedAtUtc, when).SetProperty(c => c.LastMessageAtUtc, when), _ct);
        await scoped.Db.ConversationMessages.Where(m => m.ConversationId == conversationId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.CreatedAtUtc, when), _ct);
    }

    [Fact]
    public async Task The_overview_counts_this_business_activity_in_the_period()
    {
        var auth = await api.RegisterAsync("Analytics Shoes");
        using var owner = api.CreateClient(auth.AccessToken);
        (await owner.PostAsync("/api/store/sample-data", null, _ct)).EnsureSuccessStatusCode();
        var helper = await AssistantAsync(owner, "Helper", canRequestRefunds: true);
        var quiet = await AssistantAsync(owner, "Quiet");
        await owner.UploadReadyAsync(helper.Id, "faq.txt", "Returns are free within 30 days of delivery.");

        var (first, token) = await ChatAsync(helper, Unique("Hello"));
        await ChatAsync(helper, Unique("""Where is it? [tool:check_order_status {"orderNumber":"SS-10421","email":"alex.morgan@example.com"}]"""), first, token);
        await ChatAsync(helper, Unique("""Refund please [tool:request_refund {"orderNumber":"SS-10423","email":"sam.lee@example.com","reason":"Too small"}]"""));
        await ChatAsync(helper, Unique("Cut short [fail-mid]"));
        var (old, _) = await ChatAsync(helper, Unique("Long ago"));
        var (older, _) = await ChatAsync(helper, Unique("Even longer ago"));
        await MoveAsync(auth.User.BusinessId, old, DateTimeOffset.UtcNow.AddDays(-3));
        await MoveAsync(auth.User.BusinessId, older, DateTimeOffset.UtcNow.AddDays(-40));   // the previous 30 days

        var overview = await OverviewAsync(owner, days: 30);

        var totals = overview.Totals;
        Assert.Equal((4, 1), (totals.Conversations, totals.ConversationsBefore));
        Assert.Equal(3, totals.ActiveConversations);   // the two moved ones had no message in the last 24 h
        Assert.Equal((5, 5, 1), (totals.CustomerMessages, totals.AiReplies, totals.AiRepliesBefore));
        Assert.Equal((4, 0, 1), (totals.CompletedReplies, totals.StoppedReplies, totals.FailedReplies));

        Assert.Equal(30, overview.Daily.Count);   // every day, zeros included
        Assert.Equal(overview.To, overview.Daily[^1].Date);
        Assert.Equal(4, overview.Daily.Sum(d => d.Conversations));
        Assert.Equal(1, overview.Daily.Single(d => d.Date == DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-3))).Conversations);

        Assert.Equal(["Helper", "Quiet"], overview.Assistants.Select(a => a.Name));
        Assert.Equal((4, 5), (overview.Assistants[0].Conversations, overview.Assistants[0].AiReplies));
        Assert.Equal((0, 0), (overview.Assistants[1].Conversations, overview.Assistants[1].AiReplies));
        Assert.Equal(quiet.Id, overview.Assistants[1].Id);

        var check = Assert.Single(overview.Tools, t => t.Name == ToolNames.CheckOrderStatus);
        Assert.Equal(("Checking the order", 1, 1), (check.Label, check.Calls, check.Succeeded));
        Assert.Equal(1, Assert.Single(overview.Tools, t => t.Name == ToolNames.RequestRefund).Calls);

        Assert.Equal((2, 1, 1, 1), (overview.Knowledge.Assistants, overview.Knowledge.Documents, overview.Knowledge.ReadyDocuments,
            overview.Knowledge.Chunks));
        Assert.Equal(1, overview.FollowUps.PendingRefunds);
        Assert.Equal(5, overview.ConversationStatus.Open);   // status is "now", not limited to the period

        // A 7-day period leaves out the 40-day-old conversation's period entirely.
        var week = await OverviewAsync(owner, days: 7);
        Assert.Equal((7, 4, 0), (week.Daily.Count, week.Totals.Conversations, week.Totals.ConversationsBefore));

        // Another business sees none of it.
        var otherAuth = await api.RegisterAsync("Other Analytics Shoes");
        using var other = api.CreateClient(otherAuth.AccessToken);
        var empty = await OverviewAsync(other);
        Assert.Equal((0, 0, 0), (empty.Totals.Conversations, empty.Totals.AiReplies, empty.Knowledge.Documents));
        Assert.Empty(empty.Assistants);
        Assert.Empty(empty.Tools);
    }

    [Fact]
    public async Task Days_are_cut_at_the_callers_midnight()
    {
        var auth = await api.RegisterAsync("Time Zone Shoes");
        using var owner = api.CreateClient(auth.AccessToken);
        var helper = await AssistantAsync(owner, "Helper");
        var (id, _) = await ChatAsync(helper, Unique("Late night"));
        // 23:30 UTC yesterday = 04:30 "today" in Karachi (UTC+5).
        var lateUtc = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddMinutes(-30);
        await MoveAsync(auth.User.BusinessId, id, lateUtc);

        var utc = await OverviewAsync(owner, offset: 0);
        var karachi = await OverviewAsync(owner, offset: 300);

        Assert.Equal(1, utc.Daily.Single(d => d.Date == DateOnly.FromDateTime(lateUtc.UtcDateTime)).Conversations);
        Assert.Equal(1, karachi.Daily.Single(d => d.Date == DateOnly.FromDateTime(lateUtc.AddMinutes(300).UtcDateTime)).Conversations);
        Assert.Equal(1, karachi.Daily.Single(d => d.Date == DateOnly.FromDateTime(lateUtc.AddMinutes(300).UtcDateTime)).AiReplies);
    }

    [Fact]
    public async Task Only_fixed_periods_and_real_offsets_are_accepted_and_a_token_is_required()
    {
        var auth = await api.RegisterAsync("Validation Shoes");
        using var owner = api.CreateClient(auth.AccessToken);

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync("/api/analytics/overview?days=10", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync("/api/analytics/overview?utcOffsetMinutes=900", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/analytics/overview?days=90&utcOffsetMinutes=-600", _ct)).StatusCode);
        using var anonymous = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/analytics/overview", _ct)).StatusCode);
    }
}
