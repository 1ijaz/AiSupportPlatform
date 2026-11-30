using System.Security.Cryptography;
using AiSupport.Api.Common.Auth;
using AiSupport.Api.Common.Configuration;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Auth;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AiSupport.UnitTests.Auth;

// A service unit test: JwtTokenService gets its dependencies (settings, clock) through the constructor,
// so the test can hand it fake ones. FakeTimeProvider lets us set "now" and move time forward
// without waiting: the reason the service takes a TimeProvider instead of calling DateTime.UtcNow.
public sealed class JwtTokenServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly JwtSettings _settings = new()
    {
        Issuer = "AiSupport.Api",
        Audience = "AiSupport.Web",
        SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        AccessTokenLifetimeMinutes = 60,
    };

    private readonly FakeTimeProvider _clock = new(Now);

    private JwtTokenService Service() => new(Options.Create(_settings), _clock);

    private static AppUser User() => new() { Email = "owner@acme.example", BusinessId = Guid.CreateVersion7() };

    // Validates exactly like the API's JwtBearer setup (Program.cs), but at the fake clock's time.
    private TokenValidationParameters ValidationParameters(string? signingKey = null) => new()
    {
        ValidIssuer = _settings.Issuer,
        ValidAudience = _settings.Audience,
        IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(signingKey ?? _settings.SigningKey)),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.FromSeconds(30),
        LifetimeValidator = (notBefore, expires, _, _) =>
            notBefore <= _clock.GetUtcNow().UtcDateTime.AddSeconds(30) && expires > _clock.GetUtcNow().UtcDateTime.AddSeconds(-30),
    };

    [Fact]
    public async Task Token_carries_user_tenant_and_expiry_claims()
    {
        var user = User();

        var token = Service().CreateAccessToken(user);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, ValidationParameters());

        Assert.True(result.IsValid, result.Exception?.Message);
        var jwt = (JsonWebToken)result.SecurityToken;
        Assert.Equal(user.Id.ToString(), jwt.Subject);
        Assert.Equal(user.Email, jwt.GetClaim(JwtRegisteredClaimNames.Email).Value);
        Assert.Equal(user.BusinessId.ToString(), jwt.GetClaim(AppClaimTypes.BusinessId).Value);
        Assert.Equal("HS256", jwt.Alg);
        Assert.Equal(Now.AddMinutes(60), token.ExpiresAtUtc);
        Assert.Equal(Now.AddMinutes(60).UtcDateTime, jwt.ValidTo);
    }

    [Fact]
    public void Every_token_has_a_unique_id()
    {
        var service = Service();
        var user = User();

        var jti1 = new JsonWebToken(service.CreateAccessToken(user).Token).Id;
        var jti2 = new JsonWebToken(service.CreateAccessToken(user).Token).Id;

        Assert.NotEqual(jti1, jti2);
    }

    [Fact]
    public async Task Token_is_rejected_after_it_expires()
    {
        var token = Service().CreateAccessToken(User());

        _clock.Advance(TimeSpan.FromMinutes(61));   // jump past expiry (+ the 30 s skew) instantly
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, ValidationParameters());

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        var token = Service().CreateAccessToken(User());
        var otherKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, ValidationParameters(otherKey));

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("c2hvcnQ=", false)]                                       // "short": 5 bytes
    [InlineData("not base64!", false)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", true)]    // 32 bytes
    public void Signing_key_must_be_base64_and_at_least_256_bits(string key, bool expected)
    {
        Assert.Equal(expected, JwtSettings.HasStrongKey(new JwtSettings { SigningKey = key }));
    }
}
