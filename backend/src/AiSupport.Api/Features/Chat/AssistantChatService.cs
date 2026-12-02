using System.Diagnostics;
using System.Runtime.CompilerServices;
using AiSupport.Api.AI;
using AiSupport.Api.AI.Prompts;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.Features.Chat;

public interface IAssistantChatService
{
    // null = assistant not found (or another business's): the controller returns 404 BEFORE any AI work starts.
    Task<IReadOnlyList<ChatMessage>?> BuildConversationAsync(
        Guid assistantId, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken);

    Task<PlaygroundChatResponse> CompleteAsync(IReadOnlyList<ChatMessage> conversation, CancellationToken cancellationToken);

    IAsyncEnumerable<ChatResponseUpdate> StreamAsync(IReadOnlyList<ChatMessage> conversation, CancellationToken cancellationToken);
}

// Turns "assistant config + conversation so far" into a request for the AI model.
//
// MESSAGE ROLES (the core idea of chat models):
//   system    → instructions from US (built by SystemPromptBuilder); the model treats it as its rules
//   user      → what the customer typed
//   assistant → what the model answered earlier (so it can stay consistent)
// A chat model is STATELESS: each request must contain the whole conversation, every time.
public sealed class AssistantChatService(AppDbContext db, IChatClient chatClient, IOptions<AiSettings> aiOptions)
    : IAssistantChatService
{
    private readonly AiSettings _settings = aiOptions.Value;

    public async Task<IReadOnlyList<ChatMessage>?> BuildConversationAsync(
        Guid assistantId, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken)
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

        var messages = new List<ChatMessage>(turns.Count + 1)
        {
            new(ChatRole.System, SystemPromptBuilder.Build(assistant.Name, assistant.BusinessName, assistant.SystemInstructions)),
        };
        messages.AddRange(turns.Select(t => new ChatMessage(t.Role == "user" ? ChatRole.User : ChatRole.Assistant, t.Content)));
        return messages;
    }

    public async Task<PlaygroundChatResponse> CompleteAsync(
        IReadOnlyList<ChatMessage> conversation, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var response = await chatClient.GetResponseAsync(conversation, AiServiceRegistration.CreateChatOptions(_settings), cancellationToken);

        return new PlaygroundChatResponse(
            Reply: response.Text.Trim(),
            Model: response.ModelId ?? _settings.ChatModel,
            DurationMs: stopwatch.ElapsedMilliseconds,
            InputTokens: response.Usage?.InputTokenCount,
            OutputTokens: response.Usage?.OutputTokenCount);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> StreamAsync(
        IReadOnlyList<ChatMessage> conversation, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Tokens arrive one by one as the model generates them (see Chunk 4.6).
        await foreach (var update in chatClient.GetStreamingResponseAsync(
                           conversation, AiServiceRegistration.CreateChatOptions(_settings), cancellationToken))
        {
            yield return update;
        }
    }
}
