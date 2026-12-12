using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.Conversations;
using AiSupport.Api.Features.PublicChat;
using AiSupport.IntegrationTests.Infrastructure;

namespace AiSupport.IntegrationTests.Conversations;

// The business's view of its conversations (8.2): list with filters and paging, transcript with internals, status, delete;
// all tenant-isolated.
public sealed class ConversationsEndpointsTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";

    private async Task<HttpClient> OwnerAsync(string business) =>
        api.CreateClient((await api.RegisterAsync(business)).AccessToken);

    private async Task<AssistantResponse> CreateAssistantAsync(HttpClient owner, string name)
    {
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest(name, null, "Hi!", "Help customers.", true), _ct);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<AssistantResponse>(Json, _ct))!;
    }

    // One customer message through the public chat (a new conversation unless id + token are given).
    private async Task<(Guid Id, string? Token)> SendAsync(AssistantResponse assistant, string message,
        Guid? id = null, string? token = null)
    {
        using var anonymous = api.CreateClient();
        var response = await anonymous.PostAsJsonAsync($"/api/public/assistants/{assistant.PublicKey}/chat/stream",
            new PublicChatRequest(message, id, token), _ct);
        response.EnsureSuccessStatusCode();
        var start = JsonDocument.Parse((await response.Content.ReadAsStringAsync(_ct))
            .Split('\n').First(l => l.StartsWith("data: ", StringComparison.Ordinal))["data: ".Length..]).RootElement;
        var newToken = start.TryGetProperty("conversationToken", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        return (start.GetProperty("conversationId").GetGuid(), newToken ?? token);
    }

    private async Task<PagedResponse<ConversationSummaryResponse>> ListAsync(HttpClient owner, string query = "") =>
        (await owner.GetFromJsonAsync<PagedResponse<ConversationSummaryResponse>>($"/api/conversations{query}", Json, _ct))!;

    private Task<HttpResponseMessage> PutStatusAsync(HttpClient owner, Guid id, object body) =>
        owner.PutAsJsonAsync($"/api/conversations/{id}/status", body, _ct);

    [Fact]
    public async Task The_list_shows_only_this_businesss_conversations_latest_activity_first()
    {
        using var owner = await OwnerAsync("List Shoes");
        var helper = await CreateAssistantAsync(owner, "Returns Helper");
        var sizes = await CreateAssistantAsync(owner, "Sizing Helper");
        using var other = await OwnerAsync("Other List Shoes");
        await SendAsync(await CreateAssistantAsync(other, "Other Helper"), Unique("Not yours"));

        var first = Unique("Where is my order?");
        var (firstId, firstToken) = await SendAsync(helper, first);
        var (sizesId, _) = await SendAsync(sizes, Unique("Do you have size 46?"));
        var (laterId, _) = await SendAsync(helper, Unique("Can I return worn shoes?"));
        await SendAsync(helper, Unique("Any news?"), firstId, firstToken);   // the first one moves back to the top

        var page = await ListAsync(owner);

        Assert.Equal(3, page.TotalCount);
        Assert.Equal((1, ConversationListQuery.DefaultPageSize), (page.Page, page.PageSize));
        Assert.Equal([firstId, laterId, sizesId], page.Items.Select(c => c.Id));
        var top = page.Items[0];
        Assert.Equal((helper.Id, "Returns Helper", ConversationStatus.Open, first, 4),
            (top.AssistantId, top.AssistantName, top.Status, top.Preview, top.MessageCount));
        Assert.True(top.LastMessageAtUtc > top.StartedAtUtc);
        Assert.Equal("Sizing Helper", page.Items[2].AssistantName);
    }

    [Fact]
    public async Task The_list_filters_by_assistant_status_and_text_and_pages()
    {
        using var owner = await OwnerAsync("Filter Shoes");
        var helper = await CreateAssistantAsync(owner, "Returns Helper");
        var sizes = await CreateAssistantAsync(owner, "Sizing Helper");
        var (refundId, _) = await SendAsync(helper, Unique("I want a REFUND please"));
        var (percentId, _) = await SendAsync(helper, Unique("Is there 100% cotton?"));
        var (sizeId, _) = await SendAsync(sizes, Unique("Size 46 refund?"));
        (await PutStatusAsync(owner, percentId, new { status = "Escalated" })).EnsureSuccessStatusCode();

        Assert.Equal([percentId, refundId], (await ListAsync(owner, $"?assistantId={helper.Id}")).Items.Select(c => c.Id));
        Assert.Equal([percentId], (await ListAsync(owner, "?status=Escalated")).Items.Select(c => c.Id));
        Assert.Equal([sizeId, refundId], (await ListAsync(owner, "?q=refund")).Items.Select(c => c.Id));   // case-insensitive
        Assert.Equal([refundId], (await ListAsync(owner, $"?q=refund&assistantId={helper.Id}")).Items.Select(c => c.Id));
        // "%" and "_" are searched literally, not as wildcards.
        Assert.Equal([percentId], (await ListAsync(owner, "?q=100%25")).Items.Select(c => c.Id));
        Assert.Empty((await ListAsync(owner, "?q=_")).Items);

        var page2 = await ListAsync(owner, "?page=2&pageSize=2");
        Assert.Equal((3, 2, 2), (page2.TotalCount, page2.Page, page2.PageSize));
        Assert.Equal([refundId], page2.Items.Select(c => c.Id));
        Assert.Empty((await ListAsync(owner, "?page=3&pageSize=2")).Items);
    }

    [Theory]
    [InlineData("?pageSize=101")]
    [InlineData("?pageSize=0")]
    [InlineData("?page=0")]
    [InlineData("?status=Bogus")]
    public async Task Invalid_list_parameters_are_400(string query)
    {
        using var owner = await OwnerAsync("Bad Query Shoes");

        var response = await owner.GetAsync($"/api/conversations{query}", _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_transcript_shows_messages_outcomes_and_full_sources()
    {
        using var owner = await OwnerAsync("Detail Shoes");
        var assistant = await CreateAssistantAsync(owner, "Detail Helper");
        await owner.UploadReadyAsync(assistant.Id, "refunds.txt", "Refunds are paid to the original card within 5 business days.");
        var question = Unique("Refunds are paid within how many business days? [1]");   // the echo cites source 1
        var (id, token) = await SendAsync(assistant, question);
        var failing = Unique("[fail-mid] hello");
        await SendAsync(assistant, failing, id, token);

        var detail = (await owner.GetFromJsonAsync<ConversationDetailResponse>($"/api/conversations/{id}", Json, _ct))!;

        Assert.Equal((id, assistant.Id, "Detail Helper", 4), (detail.Id, detail.AssistantId, detail.AssistantName, detail.MessageCount));
        Assert.Equal([0, 1, 2, 3], detail.Messages.Select(m => m.Sequence));
        Assert.Equal([MessageRole.Customer, MessageRole.Assistant, MessageRole.Customer, MessageRole.Assistant],
            detail.Messages.Select(m => m.Role));
        Assert.Equal([null, MessageOutcome.Completed, null, MessageOutcome.Failed], detail.Messages.Select(m => m.Outcome));
        Assert.Equal(question, detail.Messages[0].Content);
        var source = Assert.Single(detail.Messages[1].Sources);
        Assert.Equal((1, "refunds.txt", 0), (source.Number, source.FileName, source.ChunkIndex));
        Assert.NotEqual(Guid.Empty, source.DocumentId);
        Assert.InRange(source.Score, 0.01f, 1f);
        Assert.DoesNotContain("accessToken", await owner.GetStringAsync($"/api/conversations/{id}", _ct), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Status_changes_and_a_customer_writing_again_reopens_a_resolved_conversation()
    {
        using var owner = await OwnerAsync("Status Shoes");
        var assistant = await CreateAssistantAsync(owner, "Status Helper");
        var (id, token) = await SendAsync(assistant, Unique("Hello"));

        var response = await PutStatusAsync(owner, id, new { status = "Resolved" });

        response.EnsureSuccessStatusCode();
        Assert.Equal(ConversationStatus.Resolved, (await response.Content.ReadFromJsonAsync<ConversationSummaryResponse>(Json, _ct))!.Status);
        var detail = (await owner.GetFromJsonAsync<ConversationDetailResponse>($"/api/conversations/{id}", Json, _ct))!;
        Assert.NotNull(detail.StatusChangedAtUtc);

        await SendAsync(assistant, Unique("Actually, one more question"), id, token);
        var reopened = (await owner.GetFromJsonAsync<ConversationDetailResponse>($"/api/conversations/{id}", Json, _ct))!;
        Assert.Equal(ConversationStatus.Open, reopened.Status);

        Assert.Equal(HttpStatusCode.BadRequest, (await PutStatusAsync(owner, id, new { status = "Bogus" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutStatusAsync(owner, id, new { status = 42 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutStatusAsync(owner, id, new { })).StatusCode);
    }

    [Fact]
    public async Task Deleting_removes_the_conversation_for_the_business_and_the_customer()
    {
        using var owner = await OwnerAsync("Delete Shoes");
        var assistant = await CreateAssistantAsync(owner, "Delete Helper");
        var (id, token) = await SendAsync(assistant, Unique("Please forget me"));

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/conversations/{id}", _ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/conversations/{id}", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"/api/conversations/{id}", _ct)).StatusCode);
        Assert.Equal(0, (await ListAsync(owner)).TotalCount);
        using var anonymous = api.CreateClient();
        var transcript = new HttpRequestMessage(HttpMethod.Get, $"/api/public/assistants/{assistant.PublicKey}/conversations/{id}");
        transcript.Headers.Add(PublicChatController.AccessTokenHeader, token);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.SendAsync(transcript, _ct)).StatusCode);
    }

    [Fact]
    public async Task Other_businesses_cannot_see_change_or_delete_a_conversation()
    {
        using var owner = await OwnerAsync("Private Shoes");
        var assistant = await CreateAssistantAsync(owner, "Private Helper");
        var (id, _) = await SendAsync(assistant, Unique("Private question"));
        using var intruder = await OwnerAsync("Intruder Shoes");

        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync($"/api/conversations/{id}", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutStatusAsync(intruder, id, new { status = "Resolved" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.DeleteAsync($"/api/conversations/{id}", _ct)).StatusCode);
        Assert.Equal(0, (await ListAsync(intruder)).TotalCount);
        Assert.Equal(0, (await ListAsync(intruder, $"?assistantId={assistant.Id}")).TotalCount);

        var mine = (await owner.GetFromJsonAsync<ConversationDetailResponse>($"/api/conversations/{id}", Json, _ct))!;
        Assert.Equal(ConversationStatus.Open, mine.Status);   // untouched
    }

    [Fact]
    public async Task Anonymous_callers_get_401()
    {
        using var anonymous = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/conversations", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/conversations/{Guid.NewGuid()}", _ct)).StatusCode);
    }

    [Fact]
    public async Task Deleting_an_assistant_deletes_its_conversations()
    {
        using var owner = await OwnerAsync("Cascade Shoes");
        var assistant = await CreateAssistantAsync(owner, "Cascade Helper");
        var (id, _) = await SendAsync(assistant, Unique("Hello"));

        (await owner.DeleteAsync($"/api/assistants/{assistant.Id}", _ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/conversations/{id}", _ct)).StatusCode);
    }
}
