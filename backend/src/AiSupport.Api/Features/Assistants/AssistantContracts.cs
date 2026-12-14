using System.ComponentModel.DataAnnotations;
using AiSupport.Api.Domain;

namespace AiSupport.Api.Features.Assistants;

// Used for both create (POST) and full update (PUT). No BusinessId: that comes from the token.
// TWO validation layers (Chunk 3.4):
//   1. These attributes: checked by [ApiController] before the action runs; all errors at once, readable messages,
//      and documented in OpenAPI.
//   2. The Assistant entity's invariants: trim first, then validate; the guarantee for every code path.
// In the attribute messages, {1} = maximum length and {2} = minimum length.
public sealed record AssistantRequest(
    [Required(ErrorMessage = "Name is required.")]
    [StringLength(Assistant.NameMaxLength, MinimumLength = Assistant.NameMinLength,
        ErrorMessage = "Name must be between {2} and {1} characters.")]
    string Name,

    [StringLength(Assistant.DescriptionMaxLength, ErrorMessage = "Description can be at most {1} characters.")]
    string? Description,

    [Required(ErrorMessage = "Welcome message is required.")]
    [StringLength(Assistant.WelcomeMessageMaxLength, ErrorMessage = "Welcome message can be at most {1} characters.")]
    string WelcomeMessage,

    [Required(ErrorMessage = "System prompt is required.")]
    [StringLength(Assistant.SystemInstructionsMaxLength, ErrorMessage = "System prompt can be at most {1} characters.")]
    string SystemInstructions,

    bool IsActive,

    bool CanCreateTickets = false,    // optional in JSON: older clients leave the ticket tool off
    bool CanRequestRefunds = false,   // 10.3: same for refund requests (each one still needs a person's approval)

    bool CanSearchWeb = false,        // Phase 13: live web search, only on the listed websites
    IReadOnlyList<string>? WebSearchDomains = null);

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
    bool CanCreateTickets,
    bool CanRequestRefunds,
    string PublicKey,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    bool CanSearchWeb,
    IReadOnlyList<string> WebSearchDomains);
