using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.Chat;
using AiSupport.Api.Features.PublicChat;
using AiSupport.Api.Features.Refunds;
using AiSupport.Api.Features.Tools;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.IntegrationTests.Agents;

// 10.3: HUMAN IN THE LOOP. The assistant may request a refund; the agent pauses, a person approves or rejects, and the
// paused agent resumes in a background job (the real Hangfire worker) and answers in the customer's conversation.
public sealed partial class RefundApprovalTests(ApiFactory api)
{
    private static readonly JsonSerializerOptions Json = KnowledgeBaseHelpers.Json;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";

    // SS-10423 (sample data): delivered 7 days ago to sam.lee@example.com, 179.00. SS-10421: shipped, not delivered.
    private static string Refund(string orderNumber = "SS-10423", string email = "sam.lee@example.com") =>
        $$"""[tool:request_refund {"orderNumber":"{{orderNumber}}","email":"{{email}}","reason":"Too small"}]""";

    [GeneratedRegex("R-[A-Z0-9]{6}")]
    private static partial Regex RefundReference();

    private async Task<(HttpClient Owner, Guid BusinessId, AssistantResponse Assistant)> SetupAsync(
        string business, bool canRequestRefunds = true)
    {
        var auth = await api.RegisterAsync(business);
        var owner = api.CreateClient(auth.AccessToken);
        (await owner.PostAsync("/api/store/sample-data", null, _ct)).EnsureSuccessStatusCode();
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Helper", null, "Hi", "Be brief.", true, CanRequestRefunds: canRequestRefunds), _ct);
        created.EnsureSuccessStatusCode();
        return (owner, auth.User.BusinessId, (await created.Content.ReadFromJsonAsync<AssistantResponse>(Json, _ct))!);
    }

    private sealed record Turn(Guid Id, string Token, string Text, IReadOnlyList<JsonElement> Events);

    private async Task<Turn> CustomerAsync(AssistantResponse assistant, string message, Guid? id = null, string? token = null)
    {
        using var anonymous = api.CreateClient();
        var response = await anonymous.PostAsJsonAsync($"/api/public/assistants/{assistant.PublicKey}/chat/stream",
            new PublicChatRequest(message, id, token), _ct);
        response.EnsureSuccessStatusCode();
        var events = (await response.Content.ReadAsStringAsync(_ct)).Split('\n')
            .Where(l => l.StartsWith("data: ", StringComparison.Ordinal))
            .Select(l => JsonDocument.Parse(l["data: ".Length..]).RootElement)
            .ToList();
        var start = events[0];
        var newToken = start.TryGetProperty("conversationToken", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        var text = string.Concat(events.Where(e => e.GetProperty("type").GetString() == "delta").Select(e => e.GetProperty("text").GetString()));
        return new Turn(start.GetProperty("conversationId").GetGuid(), newToken ?? token!, text, events);
    }

    private async Task<PublicConversationResponse> TranscriptAsync(AssistantResponse assistant, Turn turn)
    {
        using var anonymous = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"/api/public/assistants/{assistant.PublicKey}/conversations/{turn.Id}");
        request.Headers.Add(PublicChatController.AccessTokenHeader, turn.Token);
        var response = await anonymous.SendAsync(request, _ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PublicConversationResponse>(Json, _ct))!;
    }

    // The resume job runs on the Hangfire worker: wait until it has posted its answer.
    private async Task<RefundRequest> WaitResumedAsync(Guid businessId, string reference)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            await using (var scoped = api.CreateDbContext(businessId))
            {
                var refund = await scoped.Db.RefundRequests.AsNoTracking().SingleAsync(r => r.Reference == reference, _ct);
                if (refund.ResumedAtUtc is not null)
                    return refund;
            }
            Assert.True(DateTime.UtcNow < deadline, $"Refund {reference} was not resumed within 30 s");
            await Task.Delay(200, _ct);
        }
    }

    private async Task<(Turn Turn, RefundResponse Refund)> RequestAsync(HttpClient owner, AssistantResponse assistant)
    {
        var turn = await CustomerAsync(assistant, Unique($"I want my money back. {Refund()}"));
        var refunds = await owner.GetFromJsonAsync<List<RefundResponse>>("/api/refunds?status=Pending", Json, _ct);
        return (turn, Assert.Single(refunds!));
    }

    [Fact]
    public async Task A_refund_request_pauses_the_agent_until_a_person_decides()
    {
        var (owner, businessId, assistant) = await SetupAsync("Pause Shoes");
        using var _ = owner;
        var message = Unique($"These boots are too small, refund please. {Refund()}");

        var turn = await CustomerAsync(assistant, message);

        // The customer is told it was REQUESTED (fixed text, with the reference), never that it was refunded.
        var reference = RefundReference().Match(turn.Text).Value;
        Assert.NotEmpty(reference);
        Assert.Contains("sent your refund request for order SS-10423 (179.00 USD)", turn.Text);
        Assert.Contains(turn.Events, e => e.GetProperty("type").GetString() == "tool"
            && e.GetProperty("text").GetString() == "Requesting a refund");
        var done = turn.Events.Single(e => e.GetProperty("type").GetString() == "done");
        Assert.True(done.GetProperty("awaitingApproval").GetBoolean());
        Assert.False(api.FakeChat.ToolResults.ContainsKey(message));   // the tool did NOT run

        await using var scoped = api.CreateDbContext(businessId);
        var refund = await scoped.Db.RefundRequests.SingleAsync(_ct);
        Assert.Equal((RefundStatus.Pending, "SS-10423", 179.00m, turn.Id), (refund.Status, refund.OrderNumber, refund.Amount, refund.ConversationId!.Value));
        Assert.Equal("Too small", refund.Reason);
        Assert.NotNull(refund.AgentSession);   // the paused run, ready to resume
        Assert.Equal(OrderStatus.Delivered, (await scoped.Db.Orders.SingleAsync(o => o.OrderNumber == "SS-10423", _ct)).Status);
        var audit = await scoped.Db.ToolCalls.SingleAsync(t => t.ConversationId == turn.Id, _ct);
        Assert.Equal((ToolNames.RequestRefund, ToolCallOutcome.AwaitingApproval, reference), (audit.ToolName, audit.Outcome, audit.Reference));
        Assert.DoesNotContain("sam.lee@", audit.Arguments);   // masked

        var transcript = await TranscriptAsync(assistant, turn);
        Assert.True(transcript.AwaitingApproval);
        Assert.Contains(reference, transcript.Messages[^1].Content);

        // The next message remembers it (and the policy refuses a second request for the same order).
        var next = Unique("Any news?");
        await CustomerAsync(assistant, next, turn.Id, turn.Token);
        Assert.Contains($"Refund {reference} for order SS-10423: waiting for the store's decision", api.FakeChat.Instructions[next]);
    }

    [Fact]
    public async Task Approving_resumes_the_agent_which_refunds_and_answers_the_customer()
    {
        var (owner, businessId, assistant) = await SetupAsync("Approve Shoes");
        using var _ = owner;
        var (turn, pending) = await RequestAsync(owner, assistant);
        Assert.Equal("Sam Lee", pending.CustomerName);

        var approved = await owner.PostAsJsonAsync($"/api/refunds/{pending.Id}/approve", new RefundDecisionRequest("Fine"), _ct);
        approved.EnsureSuccessStatusCode();
        var decided = (await approved.Content.ReadFromJsonAsync<RefundResponse>(Json, _ct))!;
        Assert.Equal(RefundStatus.Approved, decided.Status);
        Assert.Contains("@test.example", decided.DecidedBy);

        var refund = await WaitResumedAsync(businessId, pending.Reference);
        Assert.Equal(RefundStatus.Refunded, refund.Status);
        Assert.Null(refund.AgentSession);   // working state cleared

        await using var scoped = api.CreateDbContext(businessId);
        var order = await scoped.Db.Orders.SingleAsync(o => o.OrderNumber == "SS-10423", _ct);
        Assert.Equal(OrderStatus.Refunded, order.Status);
        Assert.NotNull(order.RefundedAtUtc);

        // The resumed agent got the tool's result and answered; the answer is in the customer's conversation.
        var transcript = await TranscriptAsync(assistant, turn);
        Assert.False(transcript.AwaitingApproval);
        var answer = transcript.Messages[^1];
        Assert.Equal(("assistant", "Completed"), (answer.Role, answer.Outcome));
        Assert.Contains("Tool result:", answer.Content);
        Assert.Contains($"The refund {pending.Reference} of 179.00 USD for order SS-10423 was approved and issued", answer.Content);

        var audit = await scoped.Db.ToolCalls.Where(t => t.ConversationId == turn.Id).OrderBy(t => t.CreatedAtUtc).ThenBy(t => t.Id)
            .Select(t => t.Outcome).ToListAsync(_ct);
        Assert.Equal([ToolCallOutcome.AwaitingApproval, ToolCallOutcome.Succeeded], audit);

        // Decided once: a second click, by anyone, is a conflict.
        var again = await owner.PostAsJsonAsync($"/api/refunds/{pending.Id}/reject", new RefundDecisionRequest("No"), _ct);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Rejecting_needs_a_note_and_the_resumed_agent_explains_it_without_refunding()
    {
        var (owner, businessId, assistant) = await SetupAsync("Reject Shoes");
        using var _ = owner;
        var (turn, pending) = await RequestAsync(owner, assistant);

        var noNote = await owner.PostAsJsonAsync($"/api/refunds/{pending.Id}/reject", new RefundDecisionRequest(" "), _ct);
        Assert.Equal(HttpStatusCode.BadRequest, noNote.StatusCode);

        (await owner.PostAsJsonAsync($"/api/refunds/{pending.Id}/reject",
            new RefundDecisionRequest("The boots were worn outdoors."), _ct)).EnsureSuccessStatusCode();
        var refund = await WaitResumedAsync(businessId, pending.Reference);
        Assert.Equal(RefundStatus.Rejected, refund.Status);

        await using var scoped = api.CreateDbContext(businessId);
        Assert.Equal(OrderStatus.Delivered, (await scoped.Db.Orders.SingleAsync(o => o.OrderNumber == "SS-10423", _ct)).Status);
        var answer = (await TranscriptAsync(assistant, turn)).Messages[^1].Content;
        Assert.Contains("did NOT approve", answer);   // the model was told (the fake echoes what it saw)
        Assert.Contains("The boots were worn outdoors.", answer);
        Assert.Contains(pending.Reference, answer);
        var last = await scoped.Db.ToolCalls.Where(t => t.ConversationId == turn.Id).OrderBy(t => t.CreatedAtUtc).ThenBy(t => t.Id)
            .LastAsync(_ct);
        Assert.Equal(ToolCallOutcome.Blocked, last.Outcome);
        Assert.Contains("rejected by", last.Summary);
    }

    [Fact]
    public async Task Requests_the_policy_refuses_never_reach_a_person()
    {
        var (owner, businessId, assistant) = await SetupAsync("Policy Shoes");
        using var _ = owner;

        var notDelivered = await CustomerAsync(assistant, Unique($"Refund! {Refund("SS-10421", "alex.morgan@example.com")}"));
        Assert.Contains("only delivered orders can be refunded", notDelivered.Text);   // the model was told, same run
        var wrongEmail = await CustomerAsync(assistant, Unique($"Refund! {Refund(email: "someone@else.example")}"));
        Assert.Contains("No order matches", wrongEmail.Text);
        var noEmail = await CustomerAsync(assistant, Unique($"Refund! {Refund(email: "")}"));
        Assert.Contains("order number and the email address", noEmail.Text);

        await using var scoped = api.CreateDbContext(businessId);
        Assert.False(await scoped.Db.RefundRequests.AnyAsync(_ct));
        Assert.Equal([ToolCallOutcome.NotVerified, ToolCallOutcome.Blocked, ToolCallOutcome.InvalidArguments],
            (await scoped.Db.ToolCalls.Select(t => t.Outcome).ToListAsync(_ct)).Order());

        // One open refund per order, across conversations.
        var first = await CustomerAsync(assistant, Unique($"Refund please. {Refund()}"));
        var second = await CustomerAsync(assistant, Unique($"Refund please. {Refund()}"));
        Assert.Contains(RefundReference().Match(first.Text).Value, second.Text);
        Assert.Contains("already requested", second.Text);
        Assert.Equal(1, await scoped.Db.RefundRequests.CountAsync(_ct));
    }

    [Fact]
    public async Task The_refund_tool_is_offered_only_in_customer_chats_of_assistants_that_allow_it()
    {
        var (owner, _, allowed) = await SetupAsync("Offer Shoes");
        using var _ = owner;
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("No refunds", null, "Hi", "Be brief.", true), _ct);
        var notAllowed = (await created.Content.ReadFromJsonAsync<AssistantResponse>(Json, _ct))!;
        Assert.True(allowed.CanRequestRefunds);
        Assert.False(notAllowed.CanRequestRefunds);

        var customer = Unique("Hello");
        await CustomerAsync(allowed, customer);
        Assert.Contains(ToolNames.RequestRefund, api.FakeChat.OfferedTools[customer]);

        var off = Unique("Hello");
        await CustomerAsync(notAllowed, off);
        Assert.DoesNotContain(ToolNames.RequestRefund, api.FakeChat.OfferedTools[off]);

        var playground = Unique("Hello");
        (await owner.PostAsJsonAsync($"/api/assistants/{allowed.Id}/playground/chat",
            new PlaygroundChatRequest([new ChatTurn("user", playground)]), _ct)).EnsureSuccessStatusCode();
        Assert.DoesNotContain(ToolNames.RequestRefund, api.FakeChat.OfferedTools[playground]);
    }

    [Fact]
    public async Task Another_business_cannot_see_or_decide_a_refund()
    {
        var (owner, _, assistant) = await SetupAsync("Owner Shoes");
        using var _ = owner;
        var (_, pending) = await RequestAsync(owner, assistant);

        var intruderAuth = await api.RegisterAsync("Intruder Shoes");
        using var intruder = api.CreateClient(intruderAuth.AccessToken);
        Assert.Empty((await intruder.GetFromJsonAsync<List<RefundResponse>>("/api/refunds", Json, _ct))!);
        var attempt = await intruder.PostAsJsonAsync($"/api/refunds/{pending.Id}/approve", new RefundDecisionRequest(), _ct);
        Assert.Equal(HttpStatusCode.NotFound, attempt.StatusCode);

        using var anonymous = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/refunds", _ct)).StatusCode);
    }
}
