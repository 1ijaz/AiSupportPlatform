using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace AiSupport.UnitTests.Agents;

// Pins the Agent Framework / M.E.AI behaviour the refund approval flow (10.3) relies on: an approval-required tool PAUSES
// the run with a ToolApprovalRequestContent, the session survives JSON serialization, and a later run on the restored
// session with the approval response executes the tool. If a package upgrade changes this, this test breaks first.
public sealed class AgentFrameworkApprovalContractTests
{
    private sealed class ScriptedClient : IChatClient
    {
        public List<List<ChatMessage>> Calls { get; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            Calls.Add(list);
            var result = list.SelectMany(m => m.Contents).OfType<FunctionResultContent>().LastOrDefault();
            return Task.FromResult(result is null
                ? new ChatResponse(new ChatMessage(ChatRole.Assistant,
                    [new FunctionCallContent("call_1", "refund", new Dictionary<string, object?> { ["order"] = "SS-1" })]))
                : new ChatResponse(new ChatMessage(ChatRole.Assistant, $"Final: {result.Result}")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var response = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var update in response.ToChatResponseUpdates())
                yield return update;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static (ChatClientAgent Agent, List<string> Ran) Build(ScriptedClient client)
    {
        var ran = new List<string>();
        var refund = new ApprovalRequiredAIFunction(AIFunctionFactory.Create(
            (string order) => { ran.Add(order); return $"refunded {order}"; }, "refund"));
        var agent = new ChatClientAgent(new FunctionInvokingChatClient(client), new ChatClientAgentOptions
        {
            Name = "contract",
            ChatOptions = new ChatOptions { Tools = [refund] },
        });
        return (agent, ran);
    }

    [Fact]
    public async Task Approval_required_tool_pauses_and_a_serialized_session_resumes_with_the_approval()
    {
        var ct = TestContext.Current.CancellationToken;
        var (agent, ran) = Build(new ScriptedClient());
        var session = await agent.CreateSessionAsync(ct);

        var contents = new List<AIContent>();
        await foreach (var update in agent.RunStreamingAsync(
            [new ChatMessage(ChatRole.System, "sys"), new ChatMessage(ChatRole.User, "refund SS-1")], session, cancellationToken: ct))
            contents.AddRange(update.Contents);

        var request = Assert.Single(contents.OfType<ToolApprovalRequestContent>());
        Assert.Equal("refund", Assert.IsType<FunctionCallContent>(request.ToolCall).Name);
        Assert.Empty(ran);

        var json = (await agent.SerializeSessionAsync(session, cancellationToken: ct)).GetRawText();

        // Later: a different agent instance (another request / a background job) restores the session.
        var client2 = new ScriptedClient();
        var (agent2, ran2) = Build(client2);
        var restored = await agent2.DeserializeSessionAsync(JsonDocument.Parse(json).RootElement, cancellationToken: ct);
        var response = await agent2.RunAsync(new ChatMessage(ChatRole.User, [request.CreateResponse(true)]), restored, cancellationToken: ct);

        Assert.Equal(["SS-1"], ran2);
        Assert.Equal("Final: refunded SS-1", response.Text);
        Assert.Contains(client2.Calls.Last(), m => m.Role == ChatRole.System); // history (incl. instructions) came back
    }

    [Fact]
    public async Task A_rejected_approval_does_not_run_the_tool()
    {
        var ct = TestContext.Current.CancellationToken;
        var (agent, ran) = Build(new ScriptedClient());
        var session = await agent.CreateSessionAsync(ct);
        var response = await agent.RunAsync(new ChatMessage(ChatRole.User, "refund SS-1"), session, cancellationToken: ct);
        var request = Assert.Single(response.Messages.SelectMany(m => m.Contents).OfType<ToolApprovalRequestContent>());

        await agent.RunAsync(new ChatMessage(ChatRole.User, [request.CreateResponse(false, "Not eligible")]), session, cancellationToken: ct);

        Assert.Empty(ran);
    }
}
