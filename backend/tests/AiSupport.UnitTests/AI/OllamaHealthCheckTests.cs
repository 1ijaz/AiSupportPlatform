using System.Net;
using System.Text;
using AiSupport.Api.AI;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace AiSupport.UnitTests.AI;

public sealed class OllamaHealthCheckTests
{
    private sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond());
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = new Uri("http://ollama") };
    }

    private static Task<HealthCheckResult> CheckAsync(Func<HttpResponseMessage> respond) =>
        new OllamaHealthCheck(new Factory(new StubHandler(respond)),
                Options.Create(new AiSettings { ChatModel = "qwen3.5:2b", EmbeddingModel = "nomic-embed-text" }))
            .CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    private static Func<HttpResponseMessage> Tags(params string[] names) => () => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(
            "{\"models\":[" + string.Join(",", names.Select(n => "{\"name\":\"" + n + "\"}")) + "]}",
            Encoding.UTF8, "application/json"),
    };

    [Fact]
    public async Task Healthy_when_both_models_are_pulled()
    {
        // Ollama lists tag-less names with ":latest".
        var result = await CheckAsync(Tags("qwen3.5:2b", "nomic-embed-text:latest"));

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task Degraded_with_a_pull_hint_when_the_embedding_model_is_missing()
    {
        var result = await CheckAsync(Tags("qwen3.5:2b"));

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Contains("'nomic-embed-text' isn't downloaded", result.Description);
        Assert.Contains("ollama pull nomic-embed-text", result.Description);
    }

    [Fact]
    public async Task Degraded_naming_both_when_both_are_missing()
    {
        var result = await CheckAsync(Tags());

        Assert.Contains("aren't downloaded", result.Description);
        Assert.Contains("ollama pull qwen3.5:2b and ollama pull nomic-embed-text", result.Description);
    }

    [Fact]
    public async Task Degraded_when_Ollama_is_not_running()
    {
        var result = await CheckAsync(() => throw new HttpRequestException("Connection refused"));

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Contains("not reachable", result.Description);
    }
}
