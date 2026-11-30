using System.ComponentModel.DataAnnotations;
using AiSupport.Api.Data.Configurations;

namespace AiSupport.Api.Features.Auth;

// Request/response DTOs for /api/auth. [ApiController] validates the DataAnnotations automatically
// and returns 400 ValidationProblemDetails before our code even runs.
//
// Gotcha (found by testing): on positional records, validation attributes must target the constructor
// PARAMETER (plain [Required]), not the property ([property: Required]); MVC rejects the latter with a 500.

public sealed record RegisterRequest(
    [Required, StringLength(BusinessConfiguration.NameMaxLength, MinimumLength = 2)] string BusinessName,
    [Required, EmailAddress, StringLength(256)] string Email,
    // Length only; the full policy (min 10, unique chars) is enforced by Identity's password validators.
    [Required, StringLength(128)] string Password);

public sealed record LoginRequest(
    [Required, EmailAddress, StringLength(256)] string Email,
    [Required, StringLength(128)] string Password);

public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAtUtc, CurrentUserResponse User);

// What the frontend needs to know about the signed-in user. Deliberately NOT the AppUser entity,
// which contains the password hash, security stamp and lockout data.
public sealed record CurrentUserResponse(Guid Id, string Email, Guid BusinessId, string BusinessName);
