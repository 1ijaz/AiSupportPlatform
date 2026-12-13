using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.Chat;
using AiSupport.Api.Features.PublicChat;
using AiSupport.Api.Features.Store;
using AiSupport.Api.Features.Tools;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AiSupport.IntegrationTests.Tools;

// 9.2: the order-status tool demands the order number AND the email, gives one answer for every mismatch, locks after
// repeated failures in a conversation, and every call lands in the audit log with the email masked.
public sealed class OrderToolTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";

    private static string Check(string orderNumber, string email) =>
        $$"""[tool:check_order_status {"orderNumber":"{{orderNumber}}","email":"{{email}}"}]""";

    private async Task<(HttpClient Owner, Guid BusinessId, AssistantResponse Assistant)> SetupAsync(string business)
    {
        var auth = await api.RegisterAsync(business);
        var owner = api.CreateClient(auth.AccessToken);
        (await owner.PostAsync("/api/store/sample-data", null, _ct)).EnsureSuccessStatusCode();
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Helper", null, "Hi", "Be brief.", true), _ct);
        return (owner, auth.User.BusinessId, (await created.Content.ReadFromJsonAsync<AssistantResponse>(_ct))!);
    }

    private async Task<string> AskPlaygroundAsync(HttpClient owner, Guid assistantId, string message)
    {
        var response = await owner.PostAsJsonAsync($"/api/assistants/{assistantId}/playground/chat",
            new PlaygroundChatRequest([new ChatTurn("user", message)]), _ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlaygroundChatResponse>(_ct))!.Reply;
    }

    // One customer message; returns the conversation (id, token) and the tool results the model saw.
    private async Task<(Guid Id, string Token, IReadOnlyList<string> Results)> CustomerAsync(
        AssistantResponse assistant, string message, Guid? id = null, string? token = null)
    {
        using var anonymous = api.CreateClient();
        var response = await anonymous.PostAsJsonAsync($"/api/public/assistants/{assistant.PublicKey}/chat/stream",
            new PublicChatRequest(message, id, token), _ct);
        response.EnsureSuccessStatusCode();
        var start = JsonDocument.Parse((await response.Content.ReadAsStringAsync(_ct))
            .Split('\n').First(l => l.StartsWith("data: ", StringComparison.Ordinal))["data: ".Length..]).RootElement;
        var newToken = start.TryGetProperty("conversationToken", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        return (start.GetProperty("conversationId").GetGuid(), newToken ?? token!,
            api.FakeChat.ToolResults.GetValueOrDefault(message) ?? []);
    }

    private async Task<List<ToolCall>> AuditAsync(Guid businessId)
    {
        await using var scoped = api.CreateDbContext(businessId);
        return await scoped.Db.ToolCalls.OrderBy(t => t.CreatedAtUtc).ThenBy(t => t.Id).ToListAsync(_ct);
    }

    [Fact]
    public async Task Sample_data_includes_orders_and_removing_store_data_removes_them()
    {
        var (owner, _, _) = await SetupAsync("Orders Shoes");
        using var _ = owner;

        var orders = await owner.GetFromJsonAsync<List<OrderResponse>>("/api/store/orders", KnowledgeBaseHelpers.Json, _ct);
        Assert.Equal(6, orders!.Count);
        var shipped = Assert.Single(orders, o => o.OrderNumber == "SS-10421");
        Assert.Equal((OrderStatus.Shipped, "alex.morgan@example.com", "UPS", 129.00m),
            (shipped.Status, shipped.CustomerEmail, shipped.Carrier, shipped.Total));
        Assert.Equal("Trail Runner 2", Assert.Single(shipped.Items).Name);

        (await owner.DeleteAsync("/api/store/data", _ct)).EnsureSuccessStatusCode();
        Assert.Empty((await owner.GetFromJsonAsync<List<OrderResponse>>("/api/store/orders", KnowledgeBaseHelpers.Json, _ct))!);
    }

    [Fact]
    public async Task A_verified_customer_gets_delivery_details_only_and_the_call_is_audited_with_the_email_masked()
    {
        var (owner, businessId, assistant) = await SetupAsync("Verified Shoes");
        using var _ = owner;
        var question = Unique($"Where is my order? {Check("#ss-10421", " Alex.Morgan@Example.com ")}");   // typed loosely

        await AskPlaygroundAsync(owner, assistant.Id, question);

        Assert.Equal([ToolNames.SearchProducts, ToolNames.CheckOrderStatus], api.FakeChat.OfferedTools[question]);
        var result = Assert.Single(api.FakeChat.ToolResults[question]);
        foreach (var expected in new[] { "\"found\":true", "SS-10421", "shipped", "UPS", "1Z999AA10123456784", "Trail Runner 2 (quantity 1)", "129.00 USD" })
            Assert.Contains(expected, result);
        foreach (var hidden in new[] { "Alex Morgan", "alex.morgan", "SS-10424", "outcome", "summary" })   // no name, other orders, audit fields
            Assert.DoesNotContain(hidden, result, StringComparison.OrdinalIgnoreCase);

        var audit = Assert.Single(await AuditAsync(businessId));
        Assert.Equal((ToolNames.CheckOrderStatus, ToolCallOutcome.Succeeded, "Playground", (Guid?)null, assistant.Id),
            (audit.ToolName, audit.Outcome, audit.Channel, audit.ConversationId, audit.AssistantId));
        Assert.Equal("Order SS-10421: Shipped", audit.Summary);
        Assert.Contains("A***@Example.com", audit.Arguments);
        Assert.DoesNotContain("lex.Morgan", audit.Arguments);
    }

    [Fact]
    public async Task Wrong_email_and_unknown_order_get_the_same_answer_and_missing_details_are_asked_for()
    {
        var (owner, businessId, assistant) = await SetupAsync("Mismatch Shoes");
        using var _ = owner;
        var wrongEmail = Unique(Check("SS-10421", "someone.else@example.com"));
        var unknownOrder = Unique(Check("SS-99999", "alex.morgan@example.com"));
        var otherCustomersOrder = Unique(Check("SS-10422", "alex.morgan@example.com"));   // a real order, not Alex's
        var noEmail = Unique(Check("SS-10421", ""));

        foreach (var question in new[] { wrongEmail, unknownOrder, otherCustomersOrder, noEmail })
            await AskPlaygroundAsync(owner, assistant.Id, question);

        var mismatch = api.FakeChat.ToolResults[wrongEmail].Single();
        Assert.Contains("No order matches that order number and email address", mismatch);
        Assert.Equal(mismatch, api.FakeChat.ToolResults[unknownOrder].Single());   // identical: nothing to learn by guessing
        Assert.Equal(mismatch, api.FakeChat.ToolResults[otherCustomersOrder].Single());
        Assert.Contains("order number and the email address", api.FakeChat.ToolResults[noEmail].Single());
        Assert.Equal([ToolCallOutcome.NotVerified, ToolCallOutcome.NotVerified, ToolCallOutcome.NotVerified, ToolCallOutcome.InvalidArguments],
            (await AuditAsync(businessId)).Select(t => t.Outcome));
    }

    [Fact]
    public async Task After_three_failed_verifications_the_conversation_is_locked_out_of_order_lookups()
    {
        var (owner, businessId, assistant) = await SetupAsync("Locked Shoes");
        using var _ = owner;

        var (id, token, _) = await CustomerAsync(assistant, Unique(Check("SS-10421", "guess1@example.com")));
        await CustomerAsync(assistant, Unique(Check("SS-10421", "guess2@example.com")), id, token);
        await CustomerAsync(assistant, Unique(Check("SS-10421", "guess3@example.com")), id, token);
        var (_, _, locked) = await CustomerAsync(assistant, Unique(Check("SS-10421", "alex.morgan@example.com")), id, token);

        Assert.Contains("Too many unsuccessful attempts", Assert.Single(locked));   // even with the right details now
        var (_, _, fresh) = await CustomerAsync(assistant, Unique(Check("SS-10421", "alex.morgan@example.com")));
        Assert.Contains("\"found\":true", Assert.Single(fresh));   // another conversation isn't affected

        var audit = await AuditAsync(businessId);
        Assert.Equal(4, audit.Count(t => t.ConversationId == id));   // linked to the customer's conversation
        Assert.Equal([ToolCallOutcome.NotVerified, ToolCallOutcome.NotVerified, ToolCallOutcome.NotVerified, ToolCallOutcome.Blocked],
            audit.Where(t => t.ConversationId == id).Select(t => t.Outcome));
        Assert.All(audit, t => Assert.Equal("CustomerChat", t.Channel));
    }

    [Fact]
    public async Task Another_business_cannot_see_these_orders()
    {
        var (owner, _, _) = await SetupAsync("Order Owner Shoes");
        using var _ = owner;
        var other = await api.RegisterAsync("Order Snoop Shoes");

        await using var scope = api.CreateTenantScope(other.User.BusinessId);
        var result = await scope.ServiceProvider.GetRequiredService<OrderTools>().CheckStatusAsync(
            new ToolContext(Guid.NewGuid(), ToolChannel.Playground), "SS-10421", "alex.morgan@example.com", _ct);

        Assert.False(result.Found);
        Assert.Equal(ToolCallOutcome.NotVerified, result.Outcome);
    }

    [Fact]
    public async Task Product_searches_and_repeated_calls_are_audited_too()
    {
        var (owner, businessId, assistant) = await SetupAsync("Audit Shoes");
        using var _ = owner;

        await AskPlaygroundAsync(owner, assistant.Id, Unique("""Socks? [repeat] [tool:search_products {"query":"socks"}]"""));

        var audit = await AuditAsync(businessId);
        Assert.Equal([ToolCallOutcome.Succeeded, ToolCallOutcome.Repeated], audit.Select(t => t.Outcome));
        Assert.Equal("1 product(s) for \"socks\"", audit[0].Summary);
        Assert.Equal("""{"query":"socks"}""", audit[0].Arguments);
    }

    [Fact]
    public async Task Deleting_a_conversation_deletes_its_audit_entries()
    {
        var (owner, businessId, assistant) = await SetupAsync("Forget Shoes");
        using var _ = owner;
        var (id, _, _) = await CustomerAsync(assistant, Unique(Check("SS-10421", "alex.morgan@example.com")));
        Assert.Single(await AuditAsync(businessId));

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/conversations/{id}", _ct)).StatusCode);

        Assert.Empty(await AuditAsync(businessId));
    }
}
