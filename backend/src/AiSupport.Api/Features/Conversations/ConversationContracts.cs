using System.ComponentModel.DataAnnotations;
using AiSupport.Api.Domain;

namespace AiSupport.Api.Features.Conversations;

// GET /api/conversations?assistantId=&status=&q=&page=&pageSize=
// q searches the preview (the customer's first message), case-insensitively.
public sealed record ConversationListQuery(
    Guid? AssistantId = null,
    ConversationStatus? Status = null,
    [StringLength(100)] string? Q = null,
    [Range(1, 100_000)] int Page = 1,
    [Range(1, ConversationListQuery.MaxPageSize)] int PageSize = ConversationListQuery.DefaultPageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
}

public sealed record ConversationSummaryResponse(
    Guid Id,
    Guid AssistantId,
    string AssistantName,
    ConversationStatus Status,
    string Preview,
    int MessageCount,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset LastMessageAtUtc);

// One page plus the total, so the UI can show "41–60 of 137" and page links.
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

// The business sees everything stored, including the internals customers don't (document ids, chunk numbers, scores).
public sealed record ConversationDetailResponse(
    Guid Id,
    Guid AssistantId,
    string AssistantName,
    ConversationStatus Status,
    string Preview,
    int MessageCount,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset LastMessageAtUtc,
    DateTimeOffset? StatusChangedAtUtc,
    IReadOnlyList<ConversationMessageResponse> Messages);

public sealed record ConversationMessageResponse(
    Guid Id,
    int Sequence,
    MessageRole Role,
    string Content,
    MessageOutcome? Outcome,
    IReadOnlyList<MessageSource> Sources,
    DateTimeOffset CreatedAtUtc);

public sealed record ChangeStatusRequest([Required] ConversationStatus? Status);

// 9.4: the assistant's tool use in one conversation, from the audit log. Arguments are already masked (emails).
public sealed record ConversationActivityResponse(IReadOnlyList<ToolCallResponse> ToolCalls, ConversationTicketResponse? Ticket);

public sealed record ToolCallResponse(
    Guid Id, string ToolName, string Label, ToolCallOutcome Outcome, string? Summary, string Arguments, int DurationMs,
    DateTimeOffset CreatedAtUtc);

public sealed record ConversationTicketResponse(Guid Id, string Reference, TicketStatus Status, string Subject);
