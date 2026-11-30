using System.ComponentModel.DataAnnotations;
using AiSupport.Api.Domain;

namespace AiSupport.Api.Features.Auth;

// Request/response DTOs for /api/auth. [ApiController] validates the DataAnnotations automatically
// and returns 400 ValidationProblemDetails before our code even runs.
//
// Gotcha (found by testing): on positional records, validation attributes must target the constructor
// PARAMETER (plain [Required]), not the property ([property: Required]); MVC rejects the latter with a 500.

public sealed record RegisterRequest(
    [Required(ErrorMessage = "Business name is required.")]
    [StringLength(Business.NameMaxLength, MinimumLength = Business.NameMinLength,
        ErrorMessage = "Business name must be between {2} and {1} characters.")]
    string BusinessName,

    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(256, ErrorMessage = "Email can be at most {1} characters.")]
    string Email,

    // Length only; the full policy (min 10, unique chars) is enforced by Identity's password validators.
    [Required(ErrorMessage = "Password is required.")]
    [StringLength(128, ErrorMessage = "Password can be at most {1} characters.")]
    string Password);

public sealed record LoginRequest(
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(256)]
    string Email,

    [Required(ErrorMessage = "Password is required.")]
    [StringLength(128)]
    string Password);

public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAtUtc, CurrentUserResponse User);

// What the frontend needs to know about the signed-in user. Deliberately NOT the AppUser entity,
// which contains the password hash, security stamp and lockout data.
public sealed record CurrentUserResponse(Guid Id, string Email, Guid BusinessId, string BusinessName);
