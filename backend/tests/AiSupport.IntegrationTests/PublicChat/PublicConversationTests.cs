using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.PublicChat;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.IntegrationTests.PublicChat;

// Stored conversations (8.1): the customer sends only the new message; the server saves both sides and builds the
// prompt's history from the database. A conversation belongs to whoever holds its secret access token.
public sealed class PublicConversationTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";
    private static string Url(string publicKey) => $"/api/public/assistants/{publicKey}";

    private async Task<(HttpClient Owner, AssistantResponse Assistant)> SetupAsync(string business)
    {
        var owner = api.CreateClient((await api.RegisterAsync(business)).AccessToken);
        var created = await owner.PostAsJsonAsync("/api/assistants", new AssistantRequest(
            "Stride Helper", null, "Hi!", "Help customers with returns.", true), _ct);
        created.EnsureSuccessStatusCode();
        return (owner, (await created.Content.ReadFromJsonAsync<AssistantResponse>(_ct))!);
    }

    private async Task<List<JsonElement>> SendAsync(HttpClient client, string publicKey, string message,
        Guid? conversationId = null, string? token = null)
    {
        var response = await client.PostAsJsonAsync($"{Url(publicKey)}/chat/stream",
            new PublicChatRequest(message, conversationId, token), _ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadAsStringAsync(_ct)).Split('\n')
            .Where(line => line.StartsWith("data: ", StringComparison.Ordinal))
            .Select(line => JsonDocument.Parse(line["data: ".Length..]).RootElement)
            .ToList();
    }

    private static (Guid Id, string? Token) Start(List<JsonElement> events)
    {
        var start = events[0];
        Assert.Equal("start", start.GetProperty("type").GetString());
        var token = start.TryGetProperty("conversationToken", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        return (start.GetProperty("conversationId").GetGuid(), token);
    }

    // Read straight from the database, all tenants (the test is not a tenant).
    private async Task<List<ConversationMessage>> StoredMessagesAsync(Guid assistantId)
    {
        await using var scoped = api.CreateDbContext(null);
        var ids = await scoped.Db.Conversations.IgnoreQueryFilters()
            .Where(c => c.AssistantId == assistantId).Select(c => c.Id).ToListAsync(_ct);
        return await scoped.Db.ConversationMessages.IgnoreQueryFilters()
            .Where(m => ids.Contains(m.ConversationId)).OrderBy(m => m.Sequence).ToListAsync(_ct);
    }

    private async Task<Conversation?> StoredConversationAsync(Guid id)
    {
        await using var scoped = api.CreateDbContext(null);
        return await scoped.Db.Conversations.IgnoreQueryFilters().SingleOrDefaultAsync(c => c.Id == id, _ct);
    }

    private HttpRequestMessage Transcript(string publicKey, Guid conversationId, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{Url(publicKey)}/conversations/{conversationId}");
        if (token is not null)
            request.Headers.Add(PublicChatController.AccessTokenHeader, token);
        return request;
    }

    [Fact]
    public async Task The_first_message_starts_a_conversation_and_both_sides_are_stored()
    {
        var (owner, assistant) = await SetupAsync("Stored Shoes");
        using var _ = owner;
        using var anonymous = api.CreateClient();
        var question = Unique("Where is my order?");

        var events = await SendAsync(anonymous, assistant.PublicKey, question);

        var (id, token) = Start(events);
        Assert.False(string.IsNullOrEmpty(token));
        Assert.Equal("done", events[^1].GetProperty("type").GetString());

        var messages = await StoredMessagesAsync(assistant.Id);
        Assert.Collection(messages,
            m => Assert.Equal((MessageRole.Customer, question, (MessageOutcome?)null), (m.Role, m.Content, m.Outcome)),
            m => Assert.Equal((MessageRole.Assistant, $"Echo: {question}", (MessageOutcome?)MessageOutcome.Completed),
                (m.Role, m.Content, m.Outcome)));
        var conversation = await StoredConversationAsync(id);
        Assert.NotNull(conversation);
        Assert.Equal(2, conversation.MessageCount);
        Assert.Equal(ConversationStatus.Open, conversation.Status);
        Assert.Equal(question, conversation.Preview);
        Assert.NotEqual(token, conversation.AccessTokenHash);   // only the hash is stored
        Assert.NotEqual(Guid.Empty, conversation.BusinessId);
        Assert.All(messages, m => Assert.Equal(conversation.BusinessId, m.BusinessId));
    }

    [Fact]
    public async Task The_next_message_gets_its_history_from_the_database()
    {
        var (owner, assistant) = await SetupAsync("History Shoes");
        using var _ = owner;
        using var anonymous = api.CreateClient();
        var first = Unique("My order number is 12345.");
        var (id, token) = Start(await SendAsync(anonymous, assistant.PublicKey, first));

        var second = Unique("What was my order number?");
        var events = await SendAsync(anonymous, assistant.PublicKey, second, id, token);

        var (sameId, newToken) = Start(events);
        Assert.Equal(id, sameId);
        Assert.Null(newToken);   // the token is only handed out once, when the conversation starts
        var prompt = api.FakeChat.Requests[second];
        var turns = prompt.Skip(1).Select(m => (m.Role.Value, m.Text)).ToList();   // after the system prompt
        Assert.Equal([("user", first), ("assistant", $"Echo: {first}"), ("user", second)], turns);
        Assert.Equal(4, (await StoredMessagesAsync(assistant.Id)).Count);
    }

    [Fact]
    public async Task Wrong_tokens_and_other_assistants_conversations_are_404()
    {
        var (owner, assistant) = await SetupAsync("Token Shoes");
        using var _ = owner;
        var (otherOwner, other) = await SetupAsync("Other Token Shoes");
        using var __ = otherOwner;
        using var anonymous = api.CreateClient();
        var (id, token) = Start(await SendAsync(anonymous, assistant.PublicKey, Unique("Hello")));

        async Task<HttpStatusCode> Post(string publicKey, Guid conversationId, string? accessToken) =>
            (await anonymous.PostAsJsonAsync($"{Url(publicKey)}/chat/stream",
                new PublicChatRequest(Unique("Hi again"), conversationId, accessToken), _ct)).StatusCode;
        async Task<HttpStatusCode> Get(string publicKey, Guid conversationId, string? accessToken) =>
            (await anonymous.SendAsync(Transcript(publicKey, conversationId, accessToken), _ct)).StatusCode;

        Assert.Equal(HttpStatusCode.NotFound, await Post(assistant.PublicKey, id, "wrong-token"));
        Assert.Equal(HttpStatusCode.NotFound, await Post(assistant.PublicKey, id, null));
        Assert.Equal(HttpStatusCode.NotFound, await Post(assistant.PublicKey, Guid.NewGuid(), token));
        Assert.Equal(HttpStatusCode.NotFound, await Post(other.PublicKey, id, token));   // right token, other assistant
        Assert.Equal(HttpStatusCode.NotFound, await Get(assistant.PublicKey, id, "wrong-token"));
        Assert.Equal(HttpStatusCode.NotFound, await Get(assistant.PublicKey, id, null));
        Assert.Equal(HttpStatusCode.NotFound, await Get(other.PublicKey, id, token));
        Assert.Equal(2, (await StoredMessagesAsync(assistant.Id)).Count);   // the rejected messages left nothing behind
        Assert.Empty(await StoredMessagesAsync(other.Id));
    }

    [Fact]
    public async Task Customers_can_reload_their_transcript_with_cited_sources()
    {
        var (owner, assistant) = await SetupAsync("Transcript Shoes");
        using var _ = owner;
        await owner.UploadReadyAsync(assistant.Id, "refunds.txt", "Refunds are paid to the original card within 5 business days.");
        using var anonymous = api.CreateClient();
        var question = Unique("Refunds are paid within how many business days? [1]");   // the echo cites source 1
        var (id, token) = Start(await SendAsync(anonymous, assistant.PublicKey, question));

        var response = await anonymous.SendAsync(Transcript(assistant.PublicKey, id, token), _ct);

        response.EnsureSuccessStatusCode();
        var transcript = (await response.Content.ReadFromJsonAsync<PublicConversationResponse>(_ct))!;
        Assert.Equal(id, transcript.Id);
        Assert.Collection(transcript.Messages,
            m => Assert.Equal(("user", question, (string?)null, 0), (m.Role, m.Content, m.Outcome, m.Sources.Count)),
            m =>
            {
                Assert.Equal(("assistant", $"Echo: {question}", "Completed"), (m.Role, m.Content, m.Outcome));
                var source = Assert.Single(m.Sources);
                Assert.Equal("refunds.txt", source.FileName);
                Assert.Equal([1], source.Numbers);
            });
        // Stored with the internals the business will see (8.2), but the customer transcript has none of them.
        var stored = (await StoredMessagesAsync(assistant.Id))[1].Sources;
        Assert.Equal("refunds.txt", Assert.Single(stored).FileName);
        var raw = await (await anonymous.SendAsync(Transcript(assistant.PublicKey, id, token), _ct)).Content.ReadAsStringAsync(_ct);
        foreach (var hidden in new[] { "documentId", "score", "chunkIndex", "accessTokenHash" })
            Assert.DoesNotContain(hidden, raw);
    }

    [Fact]
    public async Task Ai_down_before_the_first_word_stores_nothing()
    {
        var (owner, assistant) = await SetupAsync("Down Stored Shoes");
        using var _ = owner;
        using var anonymous = api.CreateClient();

        var response = await anonymous.PostAsJsonAsync($"{Url(assistant.PublicKey)}/chat/stream",
            new PublicChatRequest(Unique("[fail] hello")), _ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Empty(await StoredMessagesAsync(assistant.Id));
    }

    [Fact]
    public async Task A_reply_that_fails_midway_is_stored_as_failed_and_left_out_of_the_next_prompt()
    {
        var (owner, assistant) = await SetupAsync("Mid Fail Stored Shoes");
        using var _ = owner;
        using var anonymous = api.CreateClient();
        var failing = Unique("[fail-mid] hello");
        var events = await SendAsync(anonymous, assistant.PublicKey, failing);
        var (id, token) = Start(events);
        Assert.Equal("error", events[^1].GetProperty("type").GetString());

        var messages = await StoredMessagesAsync(assistant.Id);
        Assert.Equal((MessageRole.Assistant, "Echo:", (MessageOutcome?)MessageOutcome.Failed),
            (messages[1].Role, messages[1].Content, messages[1].Outcome));

        var next = Unique("Are you there?");
        await SendAsync(anonymous, assistant.PublicKey, next, id, token);
        var turns = api.FakeChat.Requests[next].Skip(1).Select(m => (m.Role.Value, m.Text)).ToList();
        Assert.Equal([("user", failing), ("user", next)], turns);   // the broken reply isn't fed back to the model
    }
}
