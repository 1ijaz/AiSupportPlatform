using System.Diagnostics;
using System.Runtime.CompilerServices;
using AiSupport.Api.AI;
using AiSupport.Api.AI.Prompts;
using AiSupport.Api.AI.Retrieval;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Agents;
using AiSupport.Api.Features.Refunds;
using AiSupport.Api.Features.Tools;
using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.Features.Chat;

public interface IAssistantChatService
{
    // null = assistant not found (or another business's): the controller returns 404 BEFORE any AI work starts.
    Task<PreparedChat?> BuildConversationAsync(
        Guid assistantId, IReadOnlyList<ChatTurn> turns, ToolChannel channel, CancellationToken cancellationToken);

    Task<PlaygroundChatResponse> CompleteAsync(PreparedChat chat, CancellationToken cancellationToken);

    IAsyncEnumerable<ChatResponseUpdate> StreamAsync(PreparedChat chat, CancellationToken cancellationToken);
}

// Turns "assistant config + conversation so far" into a request for the AI model.
//
// MESSAGE ROLES (the core idea of chat models):
//   system    → instructions from US (built by SystemPromptBuilder); the model treats it as its rules
//   user      → what the customer typed
//   assistant → what the model answered earlier (so it can stay consistent)
// A chat model is STATELESS: each request must contain the whole conversation, every time.
//
// RAG (7.2): before the model is called, the customer's latest message is used to RETRIEVE the most relevant excerpts of
// the assistant's documents, which go into the system prompt as numbered sources. The sources are returned with the
// reply, so the UI can show where an answer came from.
//
// TOOLS (Phase 9): the request also carries the functions the model may call (IAssistantToolbox).
// AGENT (Phase 10): the model runs as a ChatClientAgent (SupportAgentFactory), which runs the "model asks → we execute →
// model answers" loop with those tools.
public sealed class AssistantChatService(
    AppDbContext db, IKnowledgeRetriever retriever, IAssistantToolbox toolbox, SupportAgentFactory agents,
    RefundApprovalFlow approvals, IOptions<AiSettings> aiOptions)
    : IAssistantChatService
{
    private readonly AiSettings _settings = aiOptions.Value;

    // How often one customer message may go "model asks approval → policy says no → model tries again". A model that keeps
    // asking for a refund the rules refuse is stopped with a fixed answer.
    public const int MaxApprovalRounds = 2;

    public const string ApprovalLoopMessage =
        "I can't request that refund. If you think this is wrong, I can create a support ticket for the team.";

    public async Task<PreparedChat?> BuildConversationAsync(
        Guid assistantId, IReadOnlyList<ChatTurn> turns, ToolChannel channel, CancellationToken cancellationToken)
    {
        if (turns.Count == 0 || turns[^1].Role != "user")
            throw new DomainValidationException("Messages", "The last message must be the user's.");

        // Tenant-filtered: another business's assistant id simply isn't found. The join to businesses is
        // filtered too, and it's the same tenant, so the business name always comes along.
        var assistant = await db.Assistants
            .Where(a => a.Id == assistantId)
            .Select(a => new
            {
                a.Name,
                a.SystemInstructions,
                BusinessName = db.Businesses.Where(b => b.Id == a.BusinessId).Select(b => b.Name).Single(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (assistant is null)
            return null;

        // Retrieval uses the latest message only. A follow-up like "and for express?" retrieves poorly on its own;
        // rewriting it into a standalone question is a known improvement (see DEVELOPMENT-HANDOFF, known issues).
        // No Ready document = no knowledge base: skip the embedding call entirely.
        IReadOnlyList<RetrievedChunk>? chunks = null;
        if (await db.Documents.AnyAsync(d => d.AssistantId == assistantId && d.Status == DocumentStatus.Ready, cancellationToken))
            chunks = await retriever.RetrieveAsync(assistantId, turns[^1].Content, cancellationToken);

        var sources = chunks?
            .Select((c, i) => new ChatSource(i + 1, c.DocumentId, c.FileName, c.ChunkIndex, MathF.Round(c.Score, 4)))
            .ToList() ?? [];
        var knowledge = chunks?.Select((c, i) => new PromptSource(i + 1, c.FileName, c.Text)).ToList();

        var toolContext = new ToolContext(assistantId, channel);
        var tools = await toolbox.CreateToolsAsync(toolContext, cancellationToken);

        var messages = new List<ChatMessage>(turns.Count + 1)
        {
            new(ChatRole.System, SystemPromptBuilder.Build(
                assistant.Name, assistant.BusinessName, assistant.SystemInstructions, knowledge, hasTools: tools.Count > 0)),
        };
        messages.AddRange(turns.Select(t => new ChatMessage(t.Role == "user" ? ChatRole.User : ChatRole.Assistant, t.Content)));
        return new PreparedChat(assistant.Name, messages, sources, tools, toolContext);
    }

    public async Task<PlaygroundChatResponse> CompleteAsync(PreparedChat chat, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        // No session: the conversation so far comes in with the messages (the playground sends it; customer chats load it
        // from the database), so the agent keeps nothing between requests.
        var response = (await agents.Create(chat).RunAsync(chat.Messages, cancellationToken: cancellationToken)).AsChatResponse();

        return new PlaygroundChatResponse(
            Reply: response.Text.Trim(),
            Model: response.ModelId ?? _settings.ChatModel,
            DurationMs: stopwatch.ElapsedMilliseconds,
            InputTokens: response.Usage?.InputTokenCount,
            OutputTokens: response.Usage?.OutputTokenCount,
            Sources: ChatSource.MarkCited(chat.Sources, response.Text));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> StreamAsync(
        PreparedChat chat, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Tokens arrive one by one as the model generates them (see Chunk 4.6).
        // With tools, the stream also carries the function calls and their results (no text) between the text parts.
        // The agent's updates carry the same contents as the model's (text, function calls, usage), so they convert back to
        // ChatResponseUpdates for the shared SSE helper.
        var agent = agents.Create(chat);
        if (!chat.Tools.Any(t => t.Name == ToolNames.RequestRefund))
        {
            await foreach (var update in agent.RunStreamingAsync(chat.Messages, cancellationToken: cancellationToken))
                yield return update.AsChatResponseUpdate();
            yield break;
        }

        // 10.3: an approval-required tool is offered, so the run may PAUSE. Run inside a session: the session is what gets
        // stored when it pauses, and what a policy refusal continues in.
        var session = await agent.CreateSessionAsync(cancellationToken);
        IEnumerable<ChatMessage> input = chat.Messages;
        for (var round = 0; ; round++)
        {
            var requests = new List<ToolApprovalRequestContent>();
            await foreach (var update in agent.RunStreamingAsync(input, session, cancellationToken: cancellationToken))
            {
                requests.AddRange(update.Contents.OfType<ToolApprovalRequestContent>());
                yield return update.AsChatResponseUpdate();   // the SSE helper shows "Requesting a refund"
            }
            if (requests.Count == 0)
                yield break;

            if (round == MaxApprovalRounds)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, ApprovalLoopMessage);
                yield break;
            }

            var decision = await approvals.DecideAsync(agent, session, chat.ToolContext, requests, cancellationToken);
            if (decision.PausedMessage is { } paused)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, paused);
                yield break;
            }
            input = [new ChatMessage(ChatRole.User, [.. decision.Responses])];
        }
    }
}

// The request for the model (system prompt with sources + conversation), the sources that went into it, and the tools
// it may call (with the context they act in).
public sealed record PreparedChat(
    string AssistantName, IReadOnlyList<ChatMessage> Messages, IReadOnlyList<ChatSource> Sources, IReadOnlyList<AITool> Tools, ToolContext ToolContext);
