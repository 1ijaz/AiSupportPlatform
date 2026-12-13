using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.Chat;
using AiSupport.Api.Features.Conversations;
using AiSupport.Api.Features.PublicChat;
using AiSupport.Api.Features.Tickets;
using AiSupport.Api.Features.Tools;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.IntegrationTests.Tools;

// 9.3: the first WRITE tool. Offered only when the business enables it, validated, one ticket per conversation
// (idempotent), escalates the conversation; tickets are the business's own and outlive the conversation.
public sealed class TicketToolTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = KnowledgeBaseHelpers.Json;

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";

    private static string Ticket(string name = "Alex Morgan", string email = "Alex.Morgan@Example.com",
        string subject = "Damaged shoes", string description = "The left shoe of order SS-10421 arrived torn.") =>
        $$"""[tool:create_support_ticket {"customerName":"{{name}}","email":"{{email}}","subject":"{{subject}}","description":"{{description}}"}]""";

    private async Task<(HttpClient Owner, Guid BusinessId, AssistantResponse Assistant)> SetupAsync(
        string business, bool canCreateTickets = true)
    {
        var auth = await api.RegisterAsync(business);
        var owner = api.CreateClient(auth.AccessToken);
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Helper", null, "Hi", "Be brief.", true, canCreateTickets), _ct);
        created.EnsureSuccessStatusCode();
        return (owner, auth.User.BusinessId, (await created.Content.ReadFromJsonAsync<AssistantResponse>(_ct))!);
    }

    private async Task<string> AskPlaygroundAsync(HttpClient owner, Guid assistantId, string message)
    {
        var response = await owner.PostAsJsonAsync($"/api/assistants/{assistantId}/playground/chat",
            new PlaygroundChatRequest([new ChatTurn("user", message)]), _ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlaygroundChatResponse>(_ct))!.Reply;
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

    private async Task<List<TicketResponse>> TicketsAsync(HttpClient owner, string query = "") =>
        (await owner.GetFromJsonAsync<List<TicketResponse>>("/api/tickets" + query, Json, _ct))!;

    [Fact]
    public async Task A_customer_ticket_is_created_once_per_conversation_and_escalates_it()
    {
        var (owner, businessId, assistant) = await SetupAsync("Ticket Shoes");
        using var _ = owner;

        var (id, token, first) = await CustomerAsync(assistant, Unique($"My shoes are torn, I want a person. {Ticket()}"));
        var (_, _, second) = await CustomerAsync(assistant, Unique($"Please hurry! {Ticket(description: "Still waiting for the torn shoe fix.")}"), id, token);

        var ticket = Assert.Single(await TicketsAsync(owner));
        Assert.Matches("^T-[2-9A-HJKMNP-Z]{6}$", ticket.Reference);
        Assert.Equal(("Alex Morgan", "alex.morgan@example.com", "Damaged shoes", "The left shoe of order SS-10421 arrived torn."),
            (ticket.CustomerName, ticket.CustomerEmail, ticket.Subject, ticket.Description));
        Assert.Equal(("CustomerChat", (Guid?)id, (Guid?)assistant.Id, "Helper", TicketStatus.Open),
            (ticket.Channel, ticket.ConversationId, ticket.AssistantId, ticket.AssistantName, ticket.Status));

        Assert.Contains($"Ticket {ticket.Reference} created", Assert.Single(first));
        Assert.Contains($"already exists", Assert.Single(second));   // idempotent: the same reference, no second ticket
        Assert.Contains(ticket.Reference, second[0]);

        var conversation = await owner.GetFromJsonAsync<ConversationDetailResponse>($"/api/conversations/{id}", Json, _ct);
        Assert.Equal(ConversationStatus.Escalated, conversation!.Status);

        await using var scoped = api.CreateDbContext(businessId);
        var audit = await scoped.Db.ToolCalls.OrderBy(t => t.CreatedAtUtc).ThenBy(t => t.Id).ToListAsync(_ct);
        Assert.Equal([ToolCallOutcome.Succeeded, ToolCallOutcome.Repeated], audit.Select(t => t.Outcome));
        Assert.Equal($"Ticket {ticket.Reference} created", audit[0].Summary);
        Assert.Contains("A***@Example.com", audit[0].Arguments);   // the ticket keeps the email; the log doesn't
        Assert.DoesNotContain("lex.Morgan", audit[0].Arguments);
    }

    [Fact]
    public async Task The_ticket_tool_is_offered_only_to_assistants_that_may_create_tickets()
    {
        var (owner, _, enabled) = await SetupAsync("Offer Shoes");
        using var _ = owner;
        var disabled = (await (await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Quiet", null, "Hi", "Be brief.", true), _ct)).Content.ReadFromJsonAsync<AssistantResponse>(_ct))!;
        Assert.True(enabled.CanCreateTickets);
        Assert.False(disabled.CanCreateTickets);   // off unless switched on

        var withTool = Unique("Hello");
        var withoutTool = Unique("Hello");
        await AskPlaygroundAsync(owner, enabled.Id, withTool);
        await AskPlaygroundAsync(owner, disabled.Id, withoutTool);

        Assert.Equal([ToolNames.CreateSupportTicket], api.FakeChat.OfferedTools[withTool]);   // no store data: the only tool
        Assert.Empty(api.FakeChat.OfferedTools.GetValueOrDefault(withoutTool) ?? []);   // no tools at all
        var prompt = api.FakeChat.Requests[withTool][0].Text;
        Assert.Contains("passing a problem to a person", prompt);
    }

    [Fact]
    public async Task Missing_or_invalid_details_are_asked_for_and_nothing_is_created()
    {
        var (owner, _, assistant) = await SetupAsync("Invalid Ticket Shoes");
        using var _ = owner;
        var missing = Unique(Ticket(name: " ", email: "not-an-email", description: "help"));
        var tooLong = Unique(Ticket(name: new string('a', 101)));

        await AskPlaygroundAsync(owner, assistant.Id, missing);
        await AskPlaygroundAsync(owner, assistant.Id, tooLong);

        Assert.Contains("ask the customer for: their name, a valid email address, a description of the problem",
            Assert.Single(api.FakeChat.ToolResults[missing]));
        Assert.Contains("Name can be at most 100 characters", Assert.Single(api.FakeChat.ToolResults[tooLong]));
        Assert.Empty(await TicketsAsync(owner));
    }

    [Fact]
    public async Task Playground_tickets_are_marked_and_the_business_can_work_through_them()
    {
        var (owner, _, assistant) = await SetupAsync("Queue Shoes");
        using var _ = owner;
        await AskPlaygroundAsync(owner, assistant.Id, Unique(Ticket(subject: "")));   // the subject comes from the description

        var ticket = Assert.Single(await TicketsAsync(owner));
        Assert.Equal(("Playground", (Guid?)null, "The left shoe of order SS-10421 arrived torn."),
            (ticket.Channel, ticket.ConversationId, ticket.Subject));

        var closed = await owner.PutAsJsonAsync($"/api/tickets/{ticket.Id}/status", new { status = "Closed" }, _ct);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Equal(TicketStatus.Closed, (await closed.Content.ReadFromJsonAsync<TicketResponse>(Json, _ct))!.Status);
        Assert.Empty(await TicketsAsync(owner, "?status=Open"));
        Assert.Single(await TicketsAsync(owner, "?status=Closed"));

        Assert.Equal(HttpStatusCode.BadRequest,
            (await owner.PutAsJsonAsync($"/api/tickets/{ticket.Id}/status", new { status = "Lost" }, _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync("/api/tickets?status=Lost", _ct)).StatusCode);
    }

    [Fact]
    public async Task Tickets_are_private_to_the_business_and_outlive_the_conversation()
    {
        var (owner, _, assistant) = await SetupAsync("Private Ticket Shoes");
        using var _ = owner;
        var (id, _, _) = await CustomerAsync(assistant, Unique(Ticket()));
        var ticket = Assert.Single(await TicketsAsync(owner));

        var other = await api.RegisterAsync("Ticket Snoop Shoes");
        using var snoop = api.CreateClient(other.AccessToken);
        Assert.Empty(await TicketsAsync(snoop));
        Assert.Equal(HttpStatusCode.NotFound,
            (await snoop.PutAsJsonAsync($"/api/tickets/{ticket.Id}/status", new { status = "Closed" }, _ct)).StatusCode);
        using var anonymous = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/tickets", _ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/conversations/{id}", _ct)).StatusCode);
        var kept = Assert.Single(await TicketsAsync(owner));
        Assert.Equal((ticket.Reference, (Guid?)null), (kept.Reference, kept.ConversationId));
    }
}
