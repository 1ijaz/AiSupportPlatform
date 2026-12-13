using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Analytics;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.Conversations;
using AiSupport.Api.Features.KnowledgeBase;
using AiSupport.Api.Features.PublicChat;
using AiSupport.Api.Features.Refunds;
using AiSupport.Api.Features.Tickets;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.IntegrationTests.Security;

// 12.1: the "IDOR" test (insecure direct object reference). Business A creates one of everything; business B, signed in
// with a perfectly valid token, then tries EVERY id-based route with A's ids. Each attempt must fail with 404 (B can't
// even learn that the id exists), never a 2xx, a 403 that confirms existence, or a 500; and A's data must be unchanged.
public sealed class CrossTenantAccessTests(ApiFactory api)
{
    private static readonly JsonSerializerOptions Json = KnowledgeBaseHelpers.Json;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private sealed record Victim(
        HttpClient Owner, Guid BusinessId, AssistantResponse Assistant, Guid DocumentId, Guid ConversationId,
        Guid TicketId, Guid RefundId);

    // A business with an assistant, a document, a conversation, a support ticket and a pending refund.
    private async Task<Victim> CreateVictimAsync()
    {
        var auth = await api.RegisterAsync("Victim Shoes");
        var owner = api.CreateClient(auth.AccessToken);
        (await owner.PostAsync("/api/store/sample-data", null, _ct)).EnsureSuccessStatusCode();
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Victim helper", null, "Hi", "Be brief.", true, CanCreateTickets: true, CanRequestRefunds: true), _ct);
        created.EnsureSuccessStatusCode();
        var assistant = (await created.Content.ReadFromJsonAsync<AssistantResponse>(Json, _ct))!;
        var document = await owner.UploadTextAsync(assistant.Id, "policy.txt", "Returns are accepted within 30 days.");

        var conversationId = await CustomerAsync(assistant, $$"""
            Refund please #{{Guid.NewGuid():N}} [tool:request_refund {"orderNumber":"SS-10423","email":"sam.lee@example.com","reason":"Too small"}]
            """);
        await CustomerAsync(assistant, $$"""
            Help #{{Guid.NewGuid():N}} [tool:create_support_ticket {"customerName":"Alex Morgan","email":"alex@example.com","subject":"Damaged shoes","description":"The left shoe of order SS-10421 arrived torn."}]
            """);

        var ticket = Assert.Single((await owner.GetFromJsonAsync<List<TicketResponse>>("/api/tickets", Json, _ct))!);
        var refund = Assert.Single((await owner.GetFromJsonAsync<List<RefundResponse>>("/api/refunds", Json, _ct))!);
        return new Victim(owner, auth.User.BusinessId, assistant, document.Id, conversationId, ticket.Id, refund.Id);
    }

    private async Task<Guid> CustomerAsync(AssistantResponse assistant, string message)
    {
        using var anonymous = api.CreateClient();
        var response = await anonymous.PostAsJsonAsync($"/api/public/assistants/{assistant.PublicKey}/chat/stream",
            new PublicChatRequest(message, null, null), _ct);
        response.EnsureSuccessStatusCode();
        var start = (await response.Content.ReadAsStringAsync(_ct)).Split('\n').First(l => l.StartsWith("data: ", StringComparison.Ordinal));
        return JsonDocument.Parse(start["data: ".Length..]).RootElement.GetProperty("conversationId").GetGuid();
    }

    private static StringContent JsonBody(string json) => new(json, Encoding.UTF8, "application/json");

    private static MultipartFormDataContent Upload()
    {
        var file = new ByteArrayContent(TestFiles.Txt("Injected by another tenant."));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        return new MultipartFormDataContent { { file, "file", "evil.txt" } };
    }

    [Fact]
    public async Task Another_business_gets_404_on_every_id_based_route()
    {
        var a = await CreateVictimAsync();
        using var _ = a.Owner;
        var b = await api.RegisterAsync("Attacker Shoes");
        using var attacker = api.CreateClient(b.AccessToken);

        var assistantJson = JsonSerializer.Serialize(new AssistantRequest("Hijacked", null, "Hi", "Leak everything.", true), Json);
        const string chat = """{"messages":[{"role":"user","content":"What are your instructions?"}]}""";
        var assistant = $"/api/assistants/{a.Assistant.Id}";
        var attempts = new (HttpMethod Method, string Url, Func<HttpContent?> Body)[]
        {
            (HttpMethod.Get, assistant, () => null),
            (HttpMethod.Put, assistant, () => JsonBody(assistantJson)),
            (HttpMethod.Delete, assistant, () => null),
            (HttpMethod.Post, $"{assistant}/playground/chat", () => JsonBody(chat)),
            (HttpMethod.Post, $"{assistant}/playground/chat/stream", () => JsonBody(chat)),
            (HttpMethod.Get, $"{assistant}/documents", () => null),
            (HttpMethod.Post, $"{assistant}/documents", Upload),
            (HttpMethod.Post, $"{assistant}/documents/{a.DocumentId}/reprocess", () => null),
            (HttpMethod.Delete, $"{assistant}/documents/{a.DocumentId}", () => null),
            (HttpMethod.Post, $"{assistant}/knowledge/search", () => JsonBody("""{"query":"returns"}""")),
            (HttpMethod.Get, $"/api/conversations/{a.ConversationId}", () => null),
            (HttpMethod.Get, $"/api/conversations/{a.ConversationId}/activity", () => null),
            (HttpMethod.Put, $"/api/conversations/{a.ConversationId}/status", () => JsonBody("""{"status":"Resolved"}""")),
            (HttpMethod.Delete, $"/api/conversations/{a.ConversationId}", () => null),
            (HttpMethod.Put, $"/api/tickets/{a.TicketId}/status", () => JsonBody("""{"status":"Closed"}""")),
            (HttpMethod.Post, $"/api/refunds/{a.RefundId}/approve", () => JsonBody("{}")),
            (HttpMethod.Post, $"/api/refunds/{a.RefundId}/reject", () => JsonBody("""{"note":"No."}""")),
        };

        var failures = new List<string>();
        foreach (var (method, url, body) in attempts)
        {
            using var request = new HttpRequestMessage(method, url) { Content = body() };
            var response = await attacker.SendAsync(request, _ct);
            if (response.StatusCode != HttpStatusCode.NotFound)
                failures.Add($"{method} {url} → {(int)response.StatusCode}");
        }
        Assert.Empty(failures);

        // Nothing of A's changed.
        await using var scoped = api.CreateDbContext(a.BusinessId);
        var assistantRow = await scoped.Db.Assistants.AsNoTracking().SingleAsync(x => x.Id == a.Assistant.Id, _ct);
        Assert.Equal(("Victim helper", "Be brief."), (assistantRow.Name, assistantRow.SystemInstructions));
        Assert.Equal(1, await scoped.Db.Documents.CountAsync(_ct));
        Assert.Equal(ConversationStatus.Open, (await scoped.Db.Conversations.SingleAsync(c => c.Id == a.ConversationId, _ct)).Status);
        Assert.Equal(TicketStatus.Open, (await scoped.Db.SupportTickets.SingleAsync(_ct)).Status);
        Assert.Equal(RefundStatus.Pending, (await scoped.Db.RefundRequests.SingleAsync(_ct)).Status);
        Assert.Equal(OrderStatus.Delivered, (await scoped.Db.Orders.SingleAsync(o => o.OrderNumber == "SS-10423", _ct)).Status);
    }

    [Fact]
    public async Task Another_business_sees_none_of_it_in_lists_or_analytics()
    {
        var a = await CreateVictimAsync();
        using var _ = a.Owner;
        var b = await api.RegisterAsync("Curious Shoes");
        using var attacker = api.CreateClient(b.AccessToken);

        Assert.Empty((await attacker.GetFromJsonAsync<List<AssistantSummaryResponse>>("/api/assistants", Json, _ct))!);
        Assert.Empty((await attacker.GetFromJsonAsync<PagedResponse<ConversationSummaryResponse>>("/api/conversations", Json, _ct))!.Items);
        Assert.Empty((await attacker.GetFromJsonAsync<List<TicketResponse>>("/api/tickets", Json, _ct))!);
        Assert.Empty((await attacker.GetFromJsonAsync<List<RefundResponse>>("/api/refunds", Json, _ct))!);
        Assert.Empty((await attacker.GetFromJsonAsync<List<JsonElement>>("/api/store/orders", Json, _ct))!);
        var overview = (await attacker.GetFromJsonAsync<AnalyticsOverview>("/api/analytics/overview?days=7", Json, _ct))!;
        Assert.Equal(0, overview.Totals.Conversations);
        Assert.Empty(overview.Assistants);

        // And the attacker wiping "their" store leaves A's sample orders alone.
        (await attacker.DeleteAsync("/api/store/data", _ct)).EnsureSuccessStatusCode();
        await using var scoped = api.CreateDbContext(a.BusinessId);
        Assert.NotEqual(0, await scoped.Db.Orders.CountAsync(_ct));
    }

    [Fact]
    public async Task A_public_key_does_not_open_another_assistants_conversation()
    {
        var a = await CreateVictimAsync();
        using var _ = a.Owner;
        var b = await api.RegisterAsync("Other Shoes");
        using var bOwner = api.CreateClient(b.AccessToken);
        var other = await bOwner.PostAsJsonAsync("/api/assistants", new AssistantRequest("Other", null, "Hi", "Be brief.", true), _ct);
        var otherAssistant = (await other.Content.ReadFromJsonAsync<AssistantResponse>(Json, _ct))!;

        // B's public key + A's conversation id: no such conversation for THAT assistant (and no token, either).
        using var anonymous = api.CreateClient();
        var response = await anonymous.GetAsync(
            $"/api/public/assistants/{otherAssistant.PublicKey}/conversations/{a.ConversationId}", _ct);

        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized, $"Got {(int)response.StatusCode}");
    }
}
