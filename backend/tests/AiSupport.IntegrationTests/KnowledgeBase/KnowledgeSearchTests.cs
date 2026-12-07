using System.Net;
using System.Net.Http.Json;
using AiSupport.Api.AI.Retrieval;
using AiSupport.Api.AI.VectorStore;
using AiSupport.Api.Features.KnowledgeBase.Search;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace AiSupport.IntegrationTests.KnowledgeBase;

// Semantic search end to end (6.5): upload → real Hangfire job → fake embeddings → real Qdrant → search endpoint.
// Also: deleting documents/assistants removes their vectors.
public sealed class KnowledgeSearchTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static string SearchUrl(Guid assistantId) => $"/api/assistants/{assistantId}/knowledge/search";

    private async Task<(HttpClient Client, Guid BusinessId)> SignedInAsync(string business)
    {
        var owner = await api.RegisterAsync(business);
        return (api.CreateClient(owner.AccessToken), owner.User.BusinessId);
    }

    private async Task<KnowledgeSearchResponse> SearchAsync(HttpClient client, Guid assistantId, string query, int limit = 5)
    {
        var response = await client.PostAsJsonAsync(SearchUrl(assistantId), new KnowledgeSearchRequest(query, limit), _ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<KnowledgeSearchResponse>(_ct))!;
    }

    private async Task<long> VectorCountAsync(Guid businessId, Guid? documentId)
    {
        await using var scope = api.CreateTenantScope(businessId);
        return await scope.ServiceProvider.GetRequiredService<IVectorStore>().CountAsync(documentId, _ct);
    }

    [Fact]
    public async Task Search_returns_the_best_matching_chunks_with_their_source()
    {
        var (client, _) = await SignedInAsync("Search Shoes");
        using var _ = client;
        var assistant = await client.CreateAssistantAsync();
        var refunds = await client.UploadReadyAsync(assistant, "refunds.txt", "Refunds are paid to the original card within 5 business days.");
        await client.UploadReadyAsync(assistant, "shipping.txt", "We ship to Canada and the United States.");
        await client.UploadReadyAsync(assistant, "hours.txt", "Our store opens at 9am on weekdays.");

        var result = await SearchAsync(client, assistant, "  how many days until refunds are paid  ");

        Assert.Equal("how many days until refunds are paid", result.Query);   // trimmed
        var top = result.Results[0];
        Assert.Equal("refunds.txt", top.FileName);
        Assert.Equal(refunds.Id, top.DocumentId);
        Assert.Equal(0, top.ChunkIndex);
        Assert.Equal("Refunds are paid to the original card within 5 business days.", top.Text);
        Assert.Equal(result.Results.OrderByDescending(r => r.Score), result.Results);
        Assert.Contains("search_query: how many days until refunds are paid", api.FakeEmbeddings.Inputs);
    }

    // Five equally good "returns" chunks and one unrelated: retrieval for answers takes the top 4 (TopK) and nothing
    // below MinScore. Search shows all of them, marking what answers would use.
    private async Task<(HttpClient Client, Guid BusinessId, Guid AssistantId)> FiveReturnsDocsAndOneUnrelatedAsync(string business)
    {
        var (client, businessId) = await SignedInAsync(business);
        var assistant = await client.CreateAssistantAsync();
        for (var i = 1; i <= 5; i++)
            await client.UploadReadyAsync(assistant, $"returns-{i}.txt", $"Returns policy number{i}.");
        await client.UploadReadyAsync(assistant, "gift-cards.txt", "Gift cards never expire.");
        return (client, businessId, assistant);
    }

    [Fact]
    public async Task Search_marks_the_chunks_answers_would_use()
    {
        var (client, _, assistant) = await FiveReturnsDocsAndOneUnrelatedAsync("Used Marks Co");
        using var _ = client;

        var result = await SearchAsync(client, assistant, "returns policy", limit: 10);

        Assert.Equal((4, 0.5f), (result.TopK, result.MinScore));   // appsettings.json
        Assert.Equal(6, result.Results.Count);
        Assert.Equal(4, result.Results.Count(r => r.UsedForAnswers));
        Assert.All(result.Results.Take(4), r => Assert.True(r.UsedForAnswers));
        Assert.StartsWith("returns-", result.Results[4].FileName);   // relevant, but 5th: beyond TopK
        Assert.False(result.Results[4].UsedForAnswers);
        Assert.Equal("gift-cards.txt", result.Results[5].FileName);   // listed, but below MinScore
        Assert.False(result.Results[5].UsedForAnswers);
    }

    [Fact]
    public async Task Retrieval_for_answers_takes_top_k_above_the_minimum_score()
    {
        var (client, businessId, assistant) = await FiveReturnsDocsAndOneUnrelatedAsync("Retriever Co");
        using var _ = client;
        await using var scope = api.CreateTenantScope(businessId);
        var retriever = scope.ServiceProvider.GetRequiredService<IKnowledgeRetriever>();

        var chunks = await retriever.RetrieveAsync(assistant, "returns policy", _ct);
        var nothing = await retriever.RetrieveAsync(assistant, "bicycle helmets", _ct);

        Assert.Equal(4, chunks.Count);
        Assert.All(chunks, c => Assert.StartsWith("returns-", c.FileName));
        Assert.All(chunks, c => Assert.StartsWith("Returns policy number", c.Text));
        Assert.Empty(nothing);   // nothing relevant: the assistant must say so (7.2)
    }

    [Fact]
    public async Task Search_only_covers_the_chosen_assistants_documents()
    {
        var (client, _) = await SignedInAsync("Two Assistants");
        using var _ = client;
        var sales = await client.CreateAssistantAsync("Sales");
        var support = await client.CreateAssistantAsync("Support");
        await client.UploadReadyAsync(sales, "sales.txt", "Discount codes for returns customers.");
        await client.UploadReadyAsync(support, "support.txt", "Returns are accepted within 30 days.");

        var result = await SearchAsync(client, support, "returns", limit: 10);

        Assert.All(result.Results, r => Assert.Equal("support.txt", r.FileName));
    }

    [Fact]
    public async Task Another_business_gets_404_for_my_assistant()
    {
        var (owner, _) = await SignedInAsync("Search Owner");
        using var _ = owner;
        var assistant = await owner.CreateAssistantAsync();
        await owner.UploadReadyAsync(assistant, "secret.txt", "Secret supplier prices.");
        var (intruder, _) = await SignedInAsync("Search Intruder");
        using var __ = intruder;

        var response = await intruder.PostAsJsonAsync(SearchUrl(assistant), new KnowledgeSearchRequest("Secret supplier prices."), _ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Vectors_without_a_chunk_row_are_ignored()
    {
        var (client, businessId) = await SignedInAsync("Orphan Co");
        using var _ = client;
        var assistant = await client.CreateAssistantAsync();
        await client.UploadReadyAsync(assistant, "real.txt", "Gift cards never expire.");
        // An orphaned vector (e.g. its cleanup failed while Qdrant was down): a PERFECT match, but no row in PostgreSQL.
        await using (var scope = api.CreateTenantScope(businessId))
            await scope.ServiceProvider.GetRequiredService<IVectorStore>().UpsertAsync(
                [new ChunkVector(Guid.NewGuid(), assistant, Guid.NewGuid(), 0, api.FakeEmbeddings.Embed("orphan gift cards text"))], _ct);

        var result = await SearchAsync(client, assistant, "orphan gift cards text");

        Assert.Equal("real.txt", Assert.Single(result.Results).FileName);
    }

    [Theory]
    [InlineData("", 5)]
    [InlineData("   ", 5)]
    [InlineData("ok", 0)]
    [InlineData("ok", 21)]
    public async Task Invalid_requests_are_400(string query, int limit)
    {
        var (client, _) = await SignedInAsync("Bad Search");
        using var _ = client;
        var assistant = await client.CreateAssistantAsync();

        var response = await client.PostAsJsonAsync(SearchUrl(assistant), new KnowledgeSearchRequest(query, limit), _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Embedding_model_unavailable_is_a_503()
    {
        var (client, _) = await SignedInAsync("Down Search");
        using var _ = client;
        var assistant = await client.CreateAssistantAsync();

        var response = await client.PostAsJsonAsync(SearchUrl(assistant), new KnowledgeSearchRequest("[fail] refunds"), _ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    // ── Deleting removes vectors ────────────────────────────────────────────

    [Fact]
    public async Task Deleting_a_document_deletes_its_vectors()
    {
        var (client, businessId) = await SignedInAsync("Delete Doc Co");
        using var _ = client;
        var assistant = await client.CreateAssistantAsync();
        var doomed = await client.UploadReadyAsync(assistant, "old-policy.txt", "Returns within 14 days.");
        var kept = await client.UploadReadyAsync(assistant, "policy.txt", "Returns within 30 days.");
        Assert.Equal(1, await VectorCountAsync(businessId, doomed.Id));

        (await client.DeleteAsync($"/api/assistants/{assistant}/documents/{doomed.Id}", _ct)).EnsureSuccessStatusCode();

        Assert.Equal(0, await VectorCountAsync(businessId, doomed.Id));
        Assert.Equal(1, await VectorCountAsync(businessId, kept.Id));
        Assert.All((await SearchAsync(client, assistant, "Returns within 14 days.")).Results, r => Assert.Equal("policy.txt", r.FileName));
    }

    [Fact]
    public async Task Deleting_an_assistant_deletes_all_its_vectors()
    {
        var (client, businessId) = await SignedInAsync("Delete Assistant Co");
        using var _ = client;
        var doomed = await client.CreateAssistantAsync("Doomed");
        var kept = await client.CreateAssistantAsync("Kept");
        await client.UploadReadyAsync(doomed, "a.txt", "First document.");
        await client.UploadReadyAsync(doomed, "b.txt", "Second document.");
        var keptDoc = await client.UploadReadyAsync(kept, "c.txt", "Third document.");
        Assert.Equal(3, await VectorCountAsync(businessId, null));

        (await client.DeleteAsync($"/api/assistants/{doomed}", _ct)).EnsureSuccessStatusCode();

        Assert.Equal(1, await VectorCountAsync(businessId, null));
        Assert.Equal(1, await VectorCountAsync(businessId, keptDoc.Id));
    }
}
