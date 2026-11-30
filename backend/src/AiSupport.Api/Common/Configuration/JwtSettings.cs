using System.ComponentModel.DataAnnotations;

namespace AiSupport.Api.Common.Configuration;

// Settings for issuing and validating JWT access tokens ("Jwt" section).
// Issuer/Audience/lifetime live in appsettings.json; the SigningKey is a SECRET and comes from
// user-secrets locally (environment variable Jwt__SigningKey in production).
public sealed class JwtSettings
{
    public const string SectionName = "Jwt";

    // Who created the token. The API rejects tokens issued by anyone else.
    [Required]
    public string Issuer { get; init; } = "";

    // Who the token is FOR. Stops a token minted for another app (sharing the key) being replayed here.
    [Required]
    public string Audience { get; init; } = "";

    // Base64 random bytes. HMAC-SHA256 needs a key of at least 256 bits (32 bytes); shorter keys
    // can be brute-forced, and anyone who knows the key can mint tokens for ANY business.
    [Required(ErrorMessage =
        "Jwt:SigningKey is missing. Generate one: see README 'Local infrastructure' (dotnet user-secrets set \"Jwt:SigningKey\" ...).")]
    public string SigningKey { get; init; } = "";

    // Short-lived on purpose: a stolen token works only until it expires (no refresh tokens yet).
    [Range(5, 24 * 60)]
    public int AccessTokenLifetimeMinutes { get; init; } = 60;

    public byte[] SigningKeyBytes => Convert.FromBase64String(SigningKey);

    public static bool HasStrongKey(JwtSettings settings)
    {
        try
        {
            return settings.SigningKeyBytes.Length >= 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
