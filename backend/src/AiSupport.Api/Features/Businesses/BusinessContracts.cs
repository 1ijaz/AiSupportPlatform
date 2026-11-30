using System.ComponentModel.DataAnnotations;
using AiSupport.Api.Domain;

namespace AiSupport.Api.Features.Businesses;

public sealed record BusinessResponse(Guid Id, string Name, DateTimeOffset CreatedAtUtc);

// Note what's NOT here: a business id. The business being updated is always the caller's own,
// taken from the token (tenant filter), so a client can't even ask to update someone else's.
public sealed record UpdateBusinessRequest(
    [Required(ErrorMessage = "Business name is required.")]
    [StringLength(Business.NameMaxLength, MinimumLength = Business.NameMinLength,
        ErrorMessage = "Business name must be between {2} and {1} characters.")]
    string Name);
