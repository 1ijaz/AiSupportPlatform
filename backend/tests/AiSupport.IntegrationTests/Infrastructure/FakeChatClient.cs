using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiSupport.Api.AI;
using Microsoft.Extensions.AI;

namespace AiSupport.IntegrationTests.Infrastructure;

// Stands in for the real model in integration tests: instant, deterministic, no Ollama needed.
// It's possible because the app depends only on IChatClient (the provider abstraction paying off).
//
// Behaviour is chosen by the LAST user message, so parallel tests never share mutable settings:
//   contains "[fail]"     → AiUnavailableException before any output (like Ollama being down)
//   contains "[fail-mid]" → streams one word, then AiUnavailableException
//   contains "[tool:NAME {json}]" → if the tool NAME was offered: CALLS it with those arguments (Phase 9); once the
//                          result is in the conversation, replies "Tool result: <result JSON>". Not offered → echo.
//                          With "[repeat]" too, it makes the same call once more before answering (a looping model).
//                          Several markers → one call per round, in order (multi-step, 10.2).
//                          With "[say-first]", each call is preceded by the text "Checking now." in the same reply.
//   anything else         → replies "Echo: <message>", streamed word by word
// Every request's messages are recorded under its last user message, so a test can inspect the prompt, and so are the
// tools offered and the tool results the model saw.
public sealed partial class FakeChatClient : IChatClient
{
    public const string ModelId = "fake-model";

    public ConcurrentDictionary<string, IReadOnlyList<ChatMessage>> Requests { get; } = new();
    public ConcurrentDictionary<string, IReadOnlyList<string>> OfferedTools { get; } = new();
    public ConcurrentDictionary<string, IReadOnlyList<string>> ToolResults { get; } = new();
    public ConcurrentDictionary<string, string?> Instructions { get; } = new();   // ChatOptions.Instructions (agent memory)

    [GeneratedRegex(@"\[tool:(?<name>[a-z_]+)\s*(?<args>\{.*?\})?\]")]
    private static partial Regex ToolMarker();

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var last = Record(messages, options);
        if (last.Contains("[fail"))
            throw new AiUnavailableException("The AI service is not reachable. Is Ollama running?");

        if (ToolCall(messages, options, last) is { } call)
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, [call])) { ModelId = ModelId });

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply(messages, last)))
        {
            ModelId = ModelId,
            Usage = new UsageDetails { InputTokenCount = 42, OutputTokenCount = 7 },
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var last = Record(messages, options);
        if (last.Contains("[fail]"))
            throw new AiUnavailableException("The AI service is not reachable. Is Ollama running?");

        if (ToolCall(messages, options, last) is { } call)
        {
            await Task.Yield();
            if (last.Contains("[say-first]"))
                yield return new ChatResponseUpdate(ChatRole.Assistant, "Checking now.") { ModelId = ModelId };
            yield return new ChatResponseUpdate { Role = ChatRole.Assistant, Contents = [call], ModelId = ModelId };
            yield break;
        }

        var words = Reply(messages, last).Split(' ');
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

    private string Record(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var list = messages.ToList();
        var last = list.Last(m => m.Role == ChatRole.User).Text;
        Requests[last] = list;
        OfferedTools[last] = options?.Tools?.Select(t => t.Name).ToList() ?? [];
        Instructions[last] = options?.Instructions;
        var results = ResultsAfterLastUserMessage(list);
        if (results.Count > 0)
            ToolResults[last] = results;
        return last;
    }

    // The model "decides" to call a tool: marker number N in round N (N = results so far), only if it was offered.
    private static FunctionCallContent? ToolCall(IEnumerable<ChatMessage> messages, ChatOptions? options, string last)
    {
        var markers = ToolMarker().Matches(last);
        var results = ResultsAfterLastUserMessage(messages.ToList()).Count;
        var index = last.Contains("[repeat]") ? (results <= 1 ? 0 : -1) : results;
        if (index < 0 || index >= markers.Count)
            return null;
        var marker = markers[index];
        var name = marker.Groups["name"].Value;
        if (options?.Tools?.Any(t => t.Name == name) != true)
            return null;
        var args = marker.Groups["args"].Success
            ? JsonSerializer.Deserialize<Dictionary<string, object?>>(marker.Groups["args"].Value)
            : [];
        return new FunctionCallContent($"call_{Guid.NewGuid():N}", name, args);
    }

    private static List<string> ResultsAfterLastUserMessage(List<ChatMessage> messages)
    {
        var lastUser = messages.FindLastIndex(m => m.Role == ChatRole.User);
        return messages.Skip(lastUser + 1)
            .SelectMany(m => m.Contents.OfType<FunctionResultContent>())
            .Select(r => r.Result switch
            {
                string text => text,
                JsonElement json => json.GetRawText(),
                var other => JsonSerializer.Serialize(other, AIJsonUtilities.DefaultOptions),
            })
            .ToList();
    }

    private static string Reply(IEnumerable<ChatMessage> messages, string userMessage)
    {
        var results = ResultsAfterLastUserMessage(messages.ToList());
        return results.Count > 0 ? $"Tool result: {string.Join(" ", results)}" : $"Echo: {userMessage}";
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
