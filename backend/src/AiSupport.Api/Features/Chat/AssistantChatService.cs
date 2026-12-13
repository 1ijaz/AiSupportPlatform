using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AiSupport.Api.AI;
using AiSupport.Api.AI.Prompts;
using AiSupport.Api.AI.Retrieval;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Tools;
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
// TOOLS (Phase 9): the request also carries the functions the model may call (IAssistantToolbox). Then the client is
// wrapped in a FunctionInvokingChatClient, which runs the "model asks → we execute → model answers" loop.
public sealed class AssistantChatService(
    AppDbContext db, IChatClient chatClient, IKnowledgeRetriever retriever, IAssistantToolbox toolbox,
    IOptions<AiSettings> aiOptions, ILoggerFactory loggerFactory, IServiceProvider services)
    : IAssistantChatService
{
    // Each round = one more model call (seconds on a CPU). The count includes the final round, in which the tools are
    // withdrawn so the model must answer: 3 = at most two rounds of lookups. A model stuck calling tools is cut off.
    public const int MaxToolRounds = 3;

    // What the model gets instead of running the same call twice in one request. Small models sometimes repeat a call
    // they already have the result of (measured in 9.1: three identical searches, each followed by the same text).
    public const string RepeatedCallResult =
        "You already called this tool with these arguments; the result is above. Answer the customer now.";

    private readonly AiSettings _settings = aiOptions.Value;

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
        return new PreparedChat(messages, sources, tools, toolContext);
    }

    public async Task<PlaygroundChatResponse> CompleteAsync(PreparedChat chat, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var response = await ClientFor(chat).GetResponseAsync(chat.Messages, OptionsFor(chat), cancellationToken);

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
        await foreach (var update in ClientFor(chat).GetStreamingResponseAsync(chat.Messages, OptionsFor(chat), cancellationToken))
        {
            yield return update;
        }
    }

    // No tools → the plain client (nothing changes for assistants without store data). With tools → a function-invoking
    // client for this request only, so the tools' scoped services (DbContext, tenant) belong to this request.
    private IChatClient ClientFor(PreparedChat chat) =>
        chat.Tools.Count == 0
            ? chatClient
            : new FunctionInvokingChatClient(chatClient, loggerFactory, services)
            {
                MaximumIterationsPerRequest = MaxToolRounds,
                IncludeDetailedErrors = false,   // a failing tool's exception text never reaches the model (or the customer)
                FunctionInvoker = InvokerFor(),
            };

    // Runs every tool call of one request. The hook where the platform, not the model, has the last word.
    private static Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> InvokerFor()
    {
        var calls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return async (context, cancellationToken) =>
        {
            var key = context.Function.Name + JsonSerializer.Serialize(context.Arguments, AIJsonUtilities.DefaultOptions);
            if (!calls.Add(key))
                return RepeatedCallResult;
            return await context.Function.InvokeAsync(context.Arguments, cancellationToken);
        };
    }

    private ChatOptions OptionsFor(PreparedChat chat)
    {
        var options = AiServiceRegistration.CreateChatOptions(_settings);
        if (chat.Tools.Count > 0)
        {
            options.Tools = [.. chat.Tools];
            options.ToolMode = ChatToolMode.Auto;   // the model decides whether a tool is needed
        }
        return options;
    }
}

// The request for the model (system prompt with sources + conversation), the sources that went into it, and the tools
// it may call (with the context they act in).
public sealed record PreparedChat(
    IReadOnlyList<ChatMessage> Messages, IReadOnlyList<ChatSource> Sources, IReadOnlyList<AITool> Tools, ToolContext ToolContext);
