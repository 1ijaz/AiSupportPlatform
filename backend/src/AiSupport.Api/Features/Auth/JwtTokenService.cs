using System.Security.Claims;
using AiSupport.Api.Common.Auth;
using AiSupport.Api.Common.Configuration;
using AiSupport.Api.Domain;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AiSupport.Api.Features.Auth;

public interface ITokenService
{
    AccessToken CreateAccessToken(AppUser user);
}

public sealed record AccessToken(string Token, DateTimeOffset ExpiresAtUtc);

// Creates signed JWT access tokens.
//
// A JWT is three Base64Url parts: header.payload.signature.
//   • header:    {"alg":"HS256","typ":"JWT"}
//   • payload:   the CLAIMS (sub, email, business_id, exp...). Only encoded, NOT encrypted:
//                anyone holding the token can read it, so never put secrets in it.
//   • signature: HMAC-SHA256(header.payload, SigningKey). Changing any claim (e.g. business_id)
//                invalidates the signature, and only the server knows the key.
public sealed class JwtTokenService(IOptions<JwtSettings> options, TimeProvider timeProvider) : ITokenService
{
    private readonly JwtSettings _settings = options.Value;

    // JsonWebTokenHandler is the newer, faster replacement for JwtSecurityTokenHandler
    // (it's what the JwtBearer middleware uses to validate tokens since .NET 8). Thread-safe.
    private static readonly JsonWebTokenHandler Handler = new();

    public AccessToken CreateAccessToken(AppUser user)
    {
        var now = timeProvider.GetUtcNow();
        var expires = now.AddMinutes(_settings.AccessTokenLifetimeMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _settings.Issuer,
            Audience = _settings.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),   // WHO
                new Claim(JwtRegisteredClaimNames.Email, user.Email!),
                new Claim(AppClaimTypes.BusinessId, user.BusinessId.ToString()), // WHICH TENANT
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()), // unique token id (future revocation lists)
            ]),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(_settings.SigningKeyBytes), SecurityAlgorithms.HmacSha256),
        };

        return new AccessToken(Handler.CreateToken(descriptor), expires);
    }
}
