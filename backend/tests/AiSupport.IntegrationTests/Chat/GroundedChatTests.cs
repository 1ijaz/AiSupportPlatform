using System.Net.Http.Json;
using System.Text.Json;
using AiSupport.Api.Features.Chat;
using AiSupport.IntegrationTests.Infrastructure;

namespace AiSupport.IntegrationTests.Chat;

// RAG in the playground (7.2): the latest question retrieves document excerpts, which go into the system prompt as
// numbered sources and come back with the reply. Fake chat model + fake embeddings + real Qdrant and Hangfire.
public sealed class GroundedChatTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";

    private static PlaygroundChatRequest Ask(string question) => new([new ChatTurn("user", question)]);

    private async Task<HttpClient> SignedInAsync(string business) =>
        api.CreateClient((await api.RegisterAsync(business)).AccessToken);

    [Fact]
    public async Task Relevant_excerpts_are_in_the_prompt_and_returned_as_sources()
    {
        using var client = await SignedInAsync("Grounded Shoes");
        var assistant = await client.CreateAssistantAsync();
        var refunds = await client.UploadReadyAsync(assistant, "refunds.txt", "Refunds are paid to the original card within 5 business days.");
        await client.UploadReadyAsync(assistant, "hours.txt", "Our store opens at 9am on weekdays.");
        var question = Unique("How many business days until refunds are paid?");   // the echo cites nothing

        var response = await client.PostAsJsonAsync($"/api/assistants/{assistant}/playground/chat", Ask(question), _ct);

        response.EnsureSuccessStatusCode();
        var reply = (await response.Content.ReadFromJsonAsync<PlaygroundChatResponse>(_ct))!;
        var source = Assert.Single(reply.Sources);   // hours.txt shares no words: below MinScore
        Assert.Equal((1, refunds.Id, "refunds.txt", 0), (source.Number, source.DocumentId, source.FileName, source.ChunkIndex));
        Assert.InRange(source.Score, 0.5f, 1f);
        Assert.False(source.Cited);

        var system = api.FakeChat.Requests[question][0].Text.Replace("\r\n", "\n");
        Assert.Contains("<source id=\"1\" document=\"refunds.txt\">\nRefunds are paid to the original card within 5 business days.\n</source>", system);
        Assert.DoesNotContain("Our store opens", system);
        Assert.Contains($"search_query: {question}", api.FakeEmbeddings.Inputs);   // retrieval used the latest message
    }

    [Fact]
    public async Task Sources_the_answer_cites_are_marked()
    {
        using var client = await SignedInAsync("Citing Shoes");
        var assistant = await client.CreateAssistantAsync();
        await client.UploadReadyAsync(assistant, "refunds.txt", "Refunds are paid to the original card within 5 business days.");
        // FakeChatClient echoes the question, so this "answer" cites source 1 and an invented source 9.
        var question = Unique("Refunds are paid within how many business days? [1] [9]");

        var reply = await (await client.PostAsJsonAsync($"/api/assistants/{assistant}/playground/chat", Ask(question), _ct))
            .Content.ReadFromJsonAsync<PlaygroundChatResponse>(_ct);

        Assert.True(Assert.Single(reply!.Sources).Cited);
        Assert.Contains("put its number in square brackets", api.FakeChat.Requests[question][0].Text);
    }

    [Fact]
    public async Task Nothing_relevant_tells_the_model_so()
    {
        using var client = await SignedInAsync("No Match Shoes");
        var assistant = await client.CreateAssistantAsync();
        await client.UploadReadyAsync(assistant, "hours.txt", "Our store opens at 9am on weekdays.");
        var question = Unique("Do you sell bicycles?");

        var reply = await (await client.PostAsJsonAsync($"/api/assistants/{assistant}/playground/chat", Ask(question), _ct))
            .Content.ReadFromJsonAsync<PlaygroundChatResponse>(_ct);

        Assert.Empty(reply!.Sources);
        var system = api.FakeChat.Requests[question][0].Text;
        Assert.Contains("nothing in the business's documents matched", system);
        Assert.DoesNotContain("<sources>", system);
    }

    [Fact]
    public async Task Without_a_knowledge_base_no_retrieval_happens()
    {
        using var client = await SignedInAsync("No Docs Shoes");
        var assistant = await client.CreateAssistantAsync();
        await client.UploadTextAsync(assistant, "broken.txt", "[fail] embedding fails, so this never becomes Ready.");
        var question = Unique("What are your opening hours?");

        var reply = await (await client.PostAsJsonAsync($"/api/assistants/{assistant}/playground/chat", Ask(question), _ct))
            .Content.ReadFromJsonAsync<PlaygroundChatResponse>(_ct);

        Assert.Empty(reply!.Sources);
        Assert.DoesNotContain($"search_query: {question}", api.FakeEmbeddings.Inputs);   // no embedding call at all
        Assert.DoesNotContain("Sources:", api.FakeChat.Requests[question][0].Text);
    }

    [Fact]
    public async Task Stream_done_event_carries_the_sources()
    {
        using var client = await SignedInAsync("Stream Sources Shoes");
        var assistant = await client.CreateAssistantAsync();
        await client.UploadReadyAsync(assistant, "shipping.txt", "We ship to Canada and the United States.");
        var question = Unique("Do we ship to Canada and the United States? [1]");

        var response = await client.PostAsJsonAsync($"/api/assistants/{assistant}/playground/chat/stream", Ask(question), _ct);

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync(_ct);
        var done = body.Split('\n')
            .Where(line => line.StartsWith("data: ", StringComparison.Ordinal))
            .Select(line => JsonSerializer.Deserialize<PlaygroundStreamEvent>(line["data: ".Length..], Json)!)
            .Single(e => e.Type == "done");
        var source = Assert.Single(done.Sources!);
        Assert.Equal("shipping.txt", source.FileName);
        Assert.True(source.Cited);   // the (echoed) answer contains "[1]"
    }
}
