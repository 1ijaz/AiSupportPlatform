using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.Chat;
using AiSupport.Api.Features.Conversations;
using AiSupport.Api.Features.PublicChat;
using AiSupport.Api.Features.Tools;
using AiSupport.IntegrationTests.Infrastructure;

namespace AiSupport.IntegrationTests.Tools;

// 9.4: tool use is visible: "tool" events in both streams (a label for customers, the name too for the business) and
// the conversation's activity (audit entries + ticket) for the business.
public sealed class ToolActivityTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = KnowledgeBaseHelpers.Json;

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";

    private const string CheckOrder = """[tool:check_order_status {"orderNumber":"SS-10421","email":"alex.morgan@example.com"}]""";
    private const string CreateTicket =
        """[tool:create_support_ticket {"customerName":"Alex","email":"alex.morgan@example.com","subject":"Torn","description":"The shoe arrived torn at the heel."}]""";

    private async Task<(HttpClient Owner, AssistantResponse Assistant)> SetupAsync(string business)
    {
        var auth = await api.RegisterAsync(business);
        var owner = api.CreateClient(auth.AccessToken);
        (await owner.PostAsync("/api/store/sample-data", null, _ct)).EnsureSuccessStatusCode();
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Helper", null, "Hi", "Be brief.", true, CanCreateTickets: true), _ct);
        return (owner, (await created.Content.ReadFromJsonAsync<AssistantResponse>(_ct))!);
    }

    private static List<JsonElement> Events(string body) =>
        body.Split('\n').Where(l => l.StartsWith("data: ", StringComparison.Ordinal))
            .Select(l => JsonDocument.Parse(l["data: ".Length..]).RootElement).ToList();

    private static string Type(JsonElement e) => e.GetProperty("type").GetString()!;

    private async Task<(Guid Id, string Token, List<JsonElement> Events)> CustomerAsync(
        AssistantResponse assistant, string message, Guid? id = null, string? token = null)
    {
        using var anonymous = api.CreateClient();
        var response = await anonymous.PostAsJsonAsync($"/api/public/assistants/{assistant.PublicKey}/chat/stream",
            new PublicChatRequest(message, id, token), _ct);
        response.EnsureSuccessStatusCode();
        var events = Events(await response.Content.ReadAsStringAsync(_ct));
        var start = events.First(e => Type(e) == "start");
        var newToken = start.TryGetProperty("conversationToken", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        return (start.GetProperty("conversationId").GetGuid(), newToken ?? token!, events);
    }

    [Fact]
    public async Task The_playground_stream_announces_each_tool_call_with_its_name_and_label()
    {
        var (owner, assistant) = await SetupAsync("Stream Tool Shoes");
        using var _ = owner;

        var response = await owner.PostAsJsonAsync($"/api/assistants/{assistant.Id}/playground/chat/stream",
            new PlaygroundChatRequest([new ChatTurn("user", Unique($"Where is it? {CheckOrder}"))]), _ct);
        var events = Events(await response.Content.ReadAsStringAsync(_ct));

        var tool = Assert.Single(events, e => Type(e) == "tool");
        Assert.Equal((ToolNames.CheckOrderStatus, "Checking the order"),
            (tool.GetProperty("tool").GetString(), tool.GetProperty("text").GetString()));
        var types = events.Select(Type).ToList();
        Assert.True(types.IndexOf("tool") < types.IndexOf("delta"), "the tool event comes before the answer");
        Assert.Equal("done", types[^1]);
    }

    [Fact]
    public async Task Text_written_before_a_tool_call_is_kept_apart_from_the_answer()
    {
        var (owner, assistant) = await SetupAsync("Paragraph Tool Shoes");
        using var _ = owner;

        var response = await owner.PostAsJsonAsync($"/api/assistants/{assistant.Id}/playground/chat/stream",
            new PlaygroundChatRequest([new ChatTurn("user", Unique($"[say-first] {CheckOrder}"))]), _ct);
        var events = Events(await response.Content.ReadAsStringAsync(_ct));

        var text = string.Concat(events.Where(e => Type(e) == "delta").Select(e => e.GetProperty("text").GetString()));
        Assert.StartsWith("Checking now.\n\nTool result:", text);   // 10.2: not "now.Tool result"
    }

    [Fact]
    public async Task The_customer_stream_shows_a_label_but_no_tool_internals()
    {
        var (owner, assistant) = await SetupAsync("Customer Tool Shoes");
        using var _ = owner;

        var (_, _, events) = await CustomerAsync(assistant, Unique($"Where is it? {CheckOrder}"));

        var tool = Assert.Single(events, e => Type(e) == "tool");
        Assert.Equal("Checking the order", tool.GetProperty("text").GetString());
        var raw = tool.GetRawText();
        Assert.DoesNotContain(ToolNames.CheckOrderStatus, raw);
        Assert.DoesNotContain("alex.morgan", raw);
        Assert.DoesNotContain(events, e => Type(e) == "tool" && e.TryGetProperty("tool", out var _));
    }

    [Fact]
    public async Task The_business_sees_what_the_assistant_did_in_a_conversation()
    {
        var (owner, assistant) = await SetupAsync("Activity Shoes");
        using var _ = owner;
        var (id, token, _) = await CustomerAsync(assistant, Unique($"Where is it? {CheckOrder}"));
        await CustomerAsync(assistant, Unique($"It's torn, I want a person. {CreateTicket}"), id, token);
        var (quietId, _, _) = await CustomerAsync(assistant, Unique("Hello"));

        var activity = await owner.GetFromJsonAsync<ConversationActivityResponse>($"/api/conversations/{id}/activity", Json, _ct);

        Assert.Equal([ToolNames.CheckOrderStatus, ToolNames.CreateSupportTicket], activity!.ToolCalls.Select(t => t.ToolName));
        Assert.Equal(["Checking the order", "Creating a support ticket"], activity.ToolCalls.Select(t => t.Label));
        Assert.All(activity.ToolCalls, t => Assert.Equal(ToolCallOutcome.Succeeded, t.Outcome));
        Assert.Equal("Order SS-10421: Shipped", activity.ToolCalls[0].Summary);
        Assert.All(activity.ToolCalls, t => Assert.Contains("a***@example.com", t.Arguments));   // masked
        Assert.NotNull(activity.Ticket);
        Assert.Equal(TicketStatus.Open, activity.Ticket.Status);
        Assert.Contains(activity.Ticket.Reference, activity.ToolCalls[1].Summary);

        var quiet = await owner.GetFromJsonAsync<ConversationActivityResponse>($"/api/conversations/{quietId}/activity", Json, _ct);
        Assert.Empty(quiet!.ToolCalls);
        Assert.Null(quiet.Ticket);

        var other = await api.RegisterAsync("Activity Snoop Shoes");
        using var snoop = api.CreateClient(other.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, (await snoop.GetAsync($"/api/conversations/{id}/activity", _ct)).StatusCode);
    }
}
