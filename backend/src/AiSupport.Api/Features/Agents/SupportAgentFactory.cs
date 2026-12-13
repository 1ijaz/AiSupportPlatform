using AiSupport.Api.AI;
using AiSupport.Api.Data;
using AiSupport.Api.Features.Chat;
using AiSupport.Api.Features.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.Features.Agents;

// AGENT vs CHATBOT (Phase 10). A chatbot maps a message to an answer. An AGENT pursues a goal: it decides which tools to
// use, runs several steps, keeps state between turns (a session), and can stop to ask a human. Microsoft Agent Framework
// gives that shape a type: an AIAgent with RunAsync / RunStreamingAsync and an AgentSession. ChatClientAgent is the
// agent built on any IChatClient, so the model (Ollama), our tools and our prompts stay exactly as they were.
//
// What we configure ourselves (and why the agent gets a ready-made client):
//   - our FunctionInvokingChatClient, with the audit-logging FunctionInvoker and the round limit. The agent only adds its
//     own function-invocation layer when the client doesn't already have one, so ours stays in charge of tools.
//   - the agent's other default layers stay on (UseProvidedChatClientAsIs = false): they handle tool APPROVALS (10.3).
// One agent per request: tools are closures over this request's scoped services (DbContext, tenant, conversation).
public sealed class SupportAgentFactory(
    AppDbContext db, IChatClient chatClient, ToolInvoker toolInvoker, IOptions<AiSettings> aiOptions, ILoggerFactory loggerFactory,
    IServiceProvider services)
{
    // Each round = one more model call (seconds on a CPU). The count includes the final round, in which the tools are
    // withdrawn so the model must answer: 4 = up to three steps in one turn (10.2: e.g. check the order, then open a
    // ticket). A model stuck calling tools is cut off.
    public const int MaxToolRounds = 4;

    // memory: false for the job that resumes a paused run (10.3): it continues a stored session, nothing to add.
    public ChatClientAgent Create(PreparedChat chat, bool memory = true)
    {
        var options = AiServiceRegistration.CreateChatOptions(aiOptions.Value);
        if (chat.Tools.Count > 0)
        {
            options.Tools = [.. chat.Tools];
            options.ToolMode = ChatToolMode.Auto;   // the model decides whether a tool is needed
        }

        return new ChatClientAgent(ClientFor(chat), new ChatClientAgentOptions
        {
            Name = chat.AssistantName,
            Description = "Customer support agent",
            ChatOptions = options,
            // Memory only where there's a conversation to remember (customer chat); the playground is stateless.
            AIContextProviders = memory && chat.ToolContext.Channel == ToolChannel.CustomerChat && chat.Tools.Count > 0
                ? [new ConversationMemory(db, chat.ToolContext)]
                : null,
        }, loggerFactory, services);
    }

    // No tools → the plain client. With tools → a function-invoking client for this request only.
    private IChatClient ClientFor(PreparedChat chat) =>
        chat.Tools.Count == 0
            ? chatClient
            : new FunctionInvokingChatClient(chatClient, loggerFactory, services)
            {
                MaximumIterationsPerRequest = MaxToolRounds,
                IncludeDetailedErrors = false,   // a failing tool's exception text never reaches the model (or the customer)
                FunctionInvoker = toolInvoker.For(chat.ToolContext),   // audit log, repeat guard
            };
}
