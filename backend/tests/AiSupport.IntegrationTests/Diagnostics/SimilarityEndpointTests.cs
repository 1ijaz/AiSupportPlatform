using System.Net;
using System.Net.Http.Json;
using AiSupport.Api.Features.Diagnostics;
using AiSupport.IntegrationTests.Infrastructure;

namespace AiSupport.IntegrationTests.Diagnostics;

// The similarity demo endpoint end to end, with FakeEmbeddingGenerator (bag of words) in place of a real model.
public sealed class SimilarityEndpointTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private const string Url = "/api/diagnostics/similarity";

    private async Task<HttpClient> SignedInAsync() =>
        api.CreateClient((await api.RegisterAsync("Similarity Co")).AccessToken);

    [Fact]
    public async Task Texts_are_ranked_by_similarity_to_the_query()
    {
        using var client = await SignedInAsync();
        var marker = Guid.NewGuid().ToString("N");

        var response = await client.PostAsJsonAsync(Url, new SimilarityRequest(
            $"refund policy {marker}",
            ["We ship to Canada.", "Our refund policy: refunds within 5 days.", "Opening hours are 9 to 5."]), _ct);

        response.EnsureSuccessStatusCode();
        var body = (await response.Content.ReadFromJsonAsync<SimilarityResponse>(_ct))!;
        Assert.Equal("nomic-embed-text", body.Model);
        Assert.Equal(768, body.Dimensions);
        Assert.Equal(5, body.QueryVectorPreview.Count);
        Assert.Equal("Our refund policy: refunds within 5 days.", body.Results[0].Text);
        Assert.True(body.Results[0].Score > body.Results[1].Score);
        Assert.Equal(body.Results.OrderByDescending(r => r.Score), body.Results);

        // The query and the texts went to the model with their own task prefixes.
        Assert.Contains($"search_query: refund policy {marker}", api.FakeEmbeddings.Inputs);
        Assert.Contains("search_document: We ship to Canada.", api.FakeEmbeddings.Inputs);
    }

    [Fact]
    public async Task Requires_a_signed_in_user()
    {
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync(Url, new SimilarityRequest("q", ["t"]), _ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("", "Query")]
    [InlineData("ok", "Texts")]
    [InlineData("ok", "Texts[1]")]
    public async Task Invalid_input_is_a_400(string query, string field)
    {
        using var client = await SignedInAsync();
        string[] texts = field switch
        {
            "Texts" => [],
            "Texts[1]" => ["fine", "   "],
            _ => ["fine"],
        };

        var response = await client.PostAsJsonAsync(Url, new SimilarityRequest(query, texts), _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await response.Content.ReadAsStringAsync(_ct));
    }

    [Fact]
    public async Task Embedding_model_unavailable_is_a_503()
    {
        using var client = await SignedInAsync();

        var response = await client.PostAsJsonAsync(Url, new SimilarityRequest("[fail] anything", ["t"]), _ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
