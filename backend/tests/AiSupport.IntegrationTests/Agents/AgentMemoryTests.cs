using System.Net.Http.Json;
using System.Text.Json;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Agents;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.Chat;
using AiSupport.Api.Features.PublicChat;
using AiSupport.Api.Features.Tools;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.IntegrationTests.Agents;

// 10.2: the agent runs several tools in one turn, and remembers (from the system's own records) what was verified or
// created earlier in the SAME conversation.
public sealed class AgentMemoryTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";

    private static string Check(string orderNumber, string email) =>
        $$"""[tool:check_order_status {"orderNumber":"{{orderNumber}}","email":"{{email}}"}]""";

    private const string Ticket =
        """[tool:create_support_ticket {"customerName":"Alex","email":"alex.morgan@example.com","subject":"Torn","description":"The shoe arrived torn at the heel."}]""";

    private async Task<(HttpClient Owner, Guid BusinessId, AssistantResponse Assistant)> SetupAsync(string business)
    {
        var auth = await api.RegisterAsync(business);
        var owner = api.CreateClient(auth.AccessToken);
        (await owner.PostAsync("/api/store/sample-data", null, _ct)).EnsureSuccessStatusCode();
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Helper", null, "Hi", "Be brief.", true, CanCreateTickets: true), _ct);
        return (owner, auth.User.BusinessId, (await created.Content.ReadFromJsonAsync<AssistantResponse>(_ct))!);
    }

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

    [Fact]
    public async Task One_turn_can_take_several_steps_with_different_tools()
    {
        var (owner, businessId, assistant) = await SetupAsync("Multi Step Shoes");
        using var _ = owner;
        var question = Unique($$"""Socks price, my order, and a ticket please. [tool:search_products {"query":"socks"}] {{Check("SS-10421", "alex.morgan@example.com")}} {{Ticket}}""");

        var response = await owner.PostAsJsonAsync($"/api/assistants/{assistant.Id}/playground/chat",
            new PlaygroundChatRequest([new ChatTurn("user", question)]), _ct);
        response.EnsureSuccessStatusCode();

        var results = api.FakeChat.ToolResults[question];
        Assert.Equal(3, results.Count);   // three rounds of tools, then the answer (MaxToolRounds = 4)
        Assert.Contains("Performance Running Socks", results[0]);
        Assert.Contains("\"found\":true", results[1]);
        Assert.Contains("created", results[2]);
        await using var scoped = api.CreateDbContext(businessId);
        Assert.Equal([ToolNames.SearchProducts, ToolNames.CheckOrderStatus, ToolNames.CreateSupportTicket],
            await scoped.Db.ToolCalls.OrderBy(t => t.CreatedAtUtc).ThenBy(t => t.Id).Select(t => t.ToolName).ToListAsync(_ct));
        Assert.Equal(4, SupportAgentFactory.MaxToolRounds);
    }

    [Fact]
    public async Task A_verified_order_is_remembered_in_its_conversation_only()
    {
        var (owner, businessId, assistant) = await SetupAsync("Memory Shoes");
        using var _ = owner;
        var first = Unique(Check("SS-10421", "alex.morgan@example.com"));
        var followUp = Unique($"And when will it arrive? {Check("SS-10421", "")}");
        var otherOrder = Unique($"And SS-10422? {Check("SS-10422", "")}");

        var (id, token, _) = await CustomerAsync(assistant, first);
        var (_, _, remembered) = await CustomerAsync(assistant, followUp, id, token);
        var (_, _, notVerified) = await CustomerAsync(assistant, otherOrder, id, token);

        Assert.Null(api.FakeChat.Instructions[first]);   // nothing to remember yet
        var memory = api.FakeChat.Instructions[followUp];
        Assert.NotNull(memory);
        Assert.Contains(ConversationMemory.Heading, memory);
        Assert.Contains("Order SS-10421 was verified", memory);
        Assert.Contains("\"found\":true", Assert.Single(remembered));   // no email needed the second time
        Assert.Contains("order number and the email address", Assert.Single(notVerified));   // another order still needs it

        // A NEW conversation doesn't inherit it, even with the same order number.
        var fresh = Unique(Check("SS-10421", ""));
        var (_, _, freshResult) = await CustomerAsync(assistant, fresh);
        Assert.Contains("order number and the email address", Assert.Single(freshResult));

        await using var scoped = api.CreateDbContext(businessId);
        var audit = await scoped.Db.ToolCalls.Where(t => t.ConversationId == id).OrderBy(t => t.CreatedAtUtc).ThenBy(t => t.Id).ToListAsync(_ct);
        Assert.Equal(["SS-10421", "SS-10421", "SS-10422"], audit.Select(t => t.Reference));
        Assert.Equal([ToolCallOutcome.Succeeded, ToolCallOutcome.Succeeded, ToolCallOutcome.InvalidArguments], audit.Select(t => t.Outcome));
    }

    [Fact]
    public async Task A_created_ticket_is_remembered_and_the_playground_has_no_memory()
    {
        var (owner, _, assistant) = await SetupAsync("Ticket Memory Shoes");
        using var _ = owner;
        var (id, token, created) = await CustomerAsync(assistant, Unique($"A person please. {Ticket}"));
        var reference = System.Text.RegularExpressions.Regex.Match(Assert.Single(created), "T-[A-Z0-9]{6}").Value;

        var next = Unique("Thanks, anything else?");
        await CustomerAsync(assistant, next, id, token);
        Assert.Contains($"Support ticket {reference} was already created", api.FakeChat.Instructions[next]);

        var playground = Unique("Hello");
        (await owner.PostAsJsonAsync($"/api/assistants/{assistant.Id}/playground/chat",
            new PlaygroundChatRequest([new ChatTurn("user", playground)]), _ct)).EnsureSuccessStatusCode();
        Assert.Null(api.FakeChat.Instructions[playground]);
    }
}
