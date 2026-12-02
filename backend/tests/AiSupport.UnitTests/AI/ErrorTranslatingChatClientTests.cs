using System.Runtime.CompilerServices;
using AiSupport.Api.AI;
using Microsoft.Extensions.AI;
using OllamaSharp.Models.Exceptions;

namespace AiSupport.UnitTests.AI;

// The IChatClient middleware that hides provider-specific errors, tested with a throwing inner client.
public sealed class ErrorTranslatingChatClientTests
{
    private sealed class ThrowingClient(Exception toThrow, int yieldBeforeThrow = 0) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => Task.FromException<ChatResponse>(toThrow);

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            for (var i = 0; i < yieldBeforeThrow; i++)
            {
                await Task.Yield();
                yield return new ChatResponseUpdate(ChatRole.Assistant, $"t{i}");
            }
            throw toThrow;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static readonly ChatMessage[] Hello = [new(ChatRole.User, "Hello")];

    public static TheoryData<Exception, string> ProviderErrors => new()
    {
        { new HttpRequestException("Connection refused"), "not reachable" },
        { new TaskCanceledException("HttpClient.Timeout elapsed"), "took too long" },
        { new OllamaException("model 'x' not found"), "returned an error" },
    };

    [Theory]
    [MemberData(nameof(ProviderErrors))]
    public async Task Provider_errors_become_AiUnavailableException(Exception providerError, string expectedText)
    {
        var client = new ErrorTranslatingChatClient(new ThrowingClient(providerError));

        var ex = await Assert.ThrowsAsync<AiUnavailableException>(() => client.GetResponseAsync(Hello, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains(expectedText, ex.Message);
        Assert.Same(providerError, ex.InnerException);   // the original stays available for logs
    }

    [Fact]
    public async Task Streaming_errors_after_some_tokens_are_translated_too()
    {
        var client = new ErrorTranslatingChatClient(new ThrowingClient(new HttpRequestException("reset"), yieldBeforeThrow: 2));
        var received = new List<string>();

        await Assert.ThrowsAsync<AiUnavailableException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(Hello, cancellationToken: TestContext.Current.CancellationToken))
                received.Add(update.Text);
        });

        Assert.Equal(["t0", "t1"], received);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_turned_into_an_AI_error()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var client = new ErrorTranslatingChatClient(new ThrowingClient(new OperationCanceledException(cts.Token)));

        await Assert.ThrowsAsync<OperationCanceledException>(() => client.GetResponseAsync(Hello, cancellationToken: cts.Token));
    }

    [Fact]
    public async Task Unrelated_exceptions_pass_through_unchanged()
    {
        var client = new ErrorTranslatingChatClient(new ThrowingClient(new InvalidOperationException("bug")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync(Hello, cancellationToken: TestContext.Current.CancellationToken));
    }
}
