using System.ComponentModel.DataAnnotations;
using AiSupport.Api.Domain;

namespace AiSupport.Api.Features.Assistants;

// Used for both create (POST) and full update (PUT). No BusinessId: that comes from the token.
public sealed record AssistantRequest(
    [Required, StringLength(Assistant.NameMaxLength, MinimumLength = 2)] string Name,
    [StringLength(Assistant.DescriptionMaxLength)] string? Description,
    [Required, StringLength(Assistant.WelcomeMessageMaxLength)] string WelcomeMessage,
    [Required, StringLength(Assistant.SystemInstructionsMaxLength)] string SystemInstructions,
    bool IsActive);

// List view: just enough for a table. SystemInstructions can be long, so it's left out.
public sealed record AssistantSummaryResponse(
    Guid Id, string Name, string? Description, bool IsActive, DateTimeOffset UpdatedAtUtc);

// Full admin view, including the confidential SystemInstructions. Admin (JWT) endpoints only;
// the public customer endpoints in Phase 7 get their own DTO WITHOUT it.
public sealed record AssistantResponse(
    Guid Id,
    string Name,
    string? Description,
    string WelcomeMessage,
    string SystemInstructions,
    bool IsActive,
    string PublicKey,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);
