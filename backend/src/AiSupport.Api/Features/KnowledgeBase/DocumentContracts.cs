using AiSupport.Api.Domain;

namespace AiSupport.Api.Features.KnowledgeBase;

// What the admin UI sees about a document. Not exposed: StorageKey (an internal path detail).
public sealed record DocumentResponse(
    Guid Id,
    Guid AssistantId,
    string FileName,
    DocumentKind Kind,
    long SizeBytes,
    DocumentStatus Status,
    string? Error,
    int? CharacterCount,
    int? PageCount,
    int? ChunkCount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ProcessedAtUtc);
