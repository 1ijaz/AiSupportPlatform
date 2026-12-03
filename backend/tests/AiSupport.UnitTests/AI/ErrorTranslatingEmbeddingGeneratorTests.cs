using AiSupport.Api.AI;
using Microsoft.Extensions.AI;
using OllamaSharp.Models.Exceptions;

namespace AiSupport.UnitTests.AI;

public sealed class ErrorTranslatingEmbeddingGeneratorTests
{
    private sealed class ThrowingGenerator(Exception toThrow) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromException<GeneratedEmbeddings<Embedding<float>>>(toThrow);

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    public static TheoryData<Exception, string> ProviderErrors => new()
    {
        { new HttpRequestException("Connection refused"), "not reachable" },
        { new TaskCanceledException("HttpClient.Timeout elapsed"), "took too long" },
        { new OllamaException("model 'nomic-embed-text' not found"), "returned an error" },
    };

    [Theory]
    [MemberData(nameof(ProviderErrors))]
    public async Task Provider_errors_become_AiUnavailableException(Exception providerError, string expectedText)
    {
        var generator = new ErrorTranslatingEmbeddingGenerator(new ThrowingGenerator(providerError));

        var ex = await Assert.ThrowsAsync<AiUnavailableException>(
            () => generator.GenerateAsync(["hello"], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains(expectedText, ex.Message);
        Assert.Same(providerError, ex.InnerException);
    }

    [Fact]
    public async Task Cancellation_by_the_caller_is_not_an_AI_failure()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var generator = new ErrorTranslatingEmbeddingGenerator(new ThrowingGenerator(new OperationCanceledException(cts.Token)));

        await Assert.ThrowsAsync<OperationCanceledException>(() => generator.GenerateAsync(["hello"], cancellationToken: cts.Token));
    }

    [Fact]
    public async Task Unrelated_exceptions_pass_through_unchanged()
    {
        var generator = new ErrorTranslatingEmbeddingGenerator(new ThrowingGenerator(new InvalidOperationException("bug")));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => generator.GenerateAsync(["hello"], cancellationToken: TestContext.Current.CancellationToken));
    }
}
