using System.ComponentModel.DataAnnotations;

namespace AiSupport.Api.Features.Chat;

// One message of a conversation as the client sends it. Role is "user" (the customer / tester)
// or "assistant" (an earlier AI reply). "system" is NOT accepted from clients: the system prompt is
// always built by the server, otherwise a caller could replace the assistant's instructions.
public sealed record ChatTurn(
    [Required(ErrorMessage = "Role is required.")]
    [RegularExpression("^(user|assistant)$", ErrorMessage = "Role must be 'user' or 'assistant'.")]
    string Role,

    [Required(ErrorMessage = "Message text is required.")]
    [StringLength(ChatLimits.MaxMessageLength, ErrorMessage = "A message can be at most {1} characters.")]
    string Content);

// The playground is stateless for now: the client sends the whole conversation each time
// (conversations are stored server-side in a later phase). The last message must be the user's.
public sealed record PlaygroundChatRequest(
    [Required]
    [MinLength(1, ErrorMessage = "Send at least one message.")]
    [MaxLength(ChatLimits.MaxMessages, ErrorMessage = "A conversation can have at most {1} messages.")]
    IReadOnlyList<ChatTurn> Messages);

public sealed record PlaygroundChatResponse(
    string Reply,
    string Model,
    long DurationMs,
    long? InputTokens,
    long? OutputTokens,
    IReadOnlyList<ChatSource> Sources);

// A knowledge base excerpt the model was given for this reply. Number = its id in the prompt ("[1]").
// Cited = the answer referred to it (filled in once the answer is complete; see Citations).
public sealed record ChatSource(int Number, Guid DocumentId, string FileName, int ChunkIndex, float Score, bool Cited = false)
{
    public static IReadOnlyList<ChatSource> MarkCited(IReadOnlyList<ChatSource> sources, string answer)
    {
        var cited = Citations.Find(answer, sources);
        return sources.Select(s => s with { Cited = cited.Contains(s.Number) }).ToList();
    }
}

public static class ChatLimits
{
    // Every message is resent on every turn and the model's context window is limited, so both are capped.
    public const int MaxMessageLength = 2000;
    public const int MaxMessages = 20;
}
