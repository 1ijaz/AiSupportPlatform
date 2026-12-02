using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using AiSupport.Api.AI;
using Microsoft.Extensions.AI;

namespace AiSupport.IntegrationTests.Infrastructure;

// Stands in for the real model in integration tests: instant, deterministic, no Ollama needed.
// It's possible because the app depends only on IChatClient (the provider abstraction paying off).
//
// Behaviour is chosen by the LAST user message, so parallel tests never share mutable settings:
//   contains "[fail]"     → AiUnavailableException before any output (like Ollama being down)
//   contains "[fail-mid]" → streams one word, then AiUnavailableException
//   anything else         → replies "Echo: <message>", streamed word by word
// Every request's messages are recorded under its last user message, so a test can inspect the prompt.
public sealed class FakeChatClient : IChatClient
{
    public const string ModelId = "fake-model";

    public ConcurrentDictionary<string, IReadOnlyList<ChatMessage>> Requests { get; } = new();

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var last = Record(messages);
        if (last.Contains("[fail"))
            throw new AiUnavailableException("The AI service is not reachable. Is Ollama running?");

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply(last)))
        {
            ModelId = ModelId,
            Usage = new UsageDetails { InputTokenCount = 42, OutputTokenCount = 7 },
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var last = Record(messages);
        if (last.Contains("[fail]"))
            throw new AiUnavailableException("The AI service is not reachable. Is Ollama running?");

        var words = Reply(last).Split(' ');
        for (var i = 0; i < words.Length; i++)
        {
            if (i == 1 && last.Contains("[fail-mid]"))
                throw new AiUnavailableException("The AI model took too long to answer.");

            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, i == 0 ? words[i] : " " + words[i]) { ModelId = ModelId };
        }

        yield return new ChatResponseUpdate
        {
            ModelId = ModelId,
            Contents = [new UsageContent(new UsageDetails { InputTokenCount = 42, OutputTokenCount = words.Length })],
        };
    }

    private string Record(IEnumerable<ChatMessage> messages)
    {
        var list = messages.ToList();
        var last = list.Last(m => m.Role == ChatRole.User).Text;
        Requests[last] = list;
        return last;
    }

    private static string Reply(string userMessage) => $"Echo: {userMessage}";

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
