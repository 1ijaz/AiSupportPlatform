using System.Net;
using System.Net.Http.Json;
using AiSupport.Api.Features.Auth;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AiSupport.IntegrationTests.Auth;

// Integration tests: real HTTP pipeline (routing, validation, auth, rate limiting) + real PostgreSQL.
public sealed class AuthEndpointsTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_returns_token_for_new_business_and_owner()
    {
        var email = ApiFactory.UniqueEmail("reg");

        var auth = await api.RegisterAsync("Acme Shoes", email);

        Assert.False(string.IsNullOrWhiteSpace(auth.AccessToken));
        Assert.Equal(email, auth.User.Email);
        Assert.Equal("Acme Shoes", auth.User.BusinessName);
        Assert.NotEqual(Guid.Empty, auth.User.BusinessId);
    }

    [Fact]
    public async Task Register_with_existing_email_in_different_case_returns_400()
    {
        var email = ApiFactory.UniqueEmail("dup");
        await api.RegisterAsync("First", email);
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("Second", email.ToUpperInvariant(), ApiFactory.Password), _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(_ct);
        Assert.Contains("Email", problem!.Errors.Keys);
    }

    [Theory]
    [InlineData("short")]          // < 10 characters
    [InlineData("aaaaaaaaaaaa")]   // < 4 unique characters
    public async Task Register_with_weak_password_returns_400(string password)
    {
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("Weak Co", ApiFactory.UniqueEmail("weak"), password), _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(_ct);
        Assert.Contains("Password", problem!.Errors.Keys);
    }

    [Fact]
    public async Task Login_with_correct_password_returns_token()
    {
        var email = ApiFactory.UniqueEmail("login");
        await api.RegisterAsync("Login Co", email);
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, ApiFactory.Password), _ct);

        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(_ct);
        Assert.Equal("Login Co", auth!.User.BusinessName);
    }

    [Fact]
    public async Task Login_gives_same_answer_for_wrong_password_and_unknown_email()
    {
        var email = ApiFactory.UniqueEmail("enum");
        await api.RegisterAsync("Enum Co", email);
        using var client = api.CreateClient();

        var wrongPassword = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "wrong password!!"), _ct);
        var unknownEmail = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(ApiFactory.UniqueEmail("nobody"), "wrong password!!"), _ct);

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        var a = await wrongPassword.Content.ReadFromJsonAsync<ProblemDetails>(_ct);
        var b = await unknownEmail.Content.ReadFromJsonAsync<ProblemDetails>(_ct);
        Assert.Equal(a!.Detail, b!.Detail);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_for_the_correct_password()
    {
        var email = ApiFactory.UniqueEmail("lock");
        await api.RegisterAsync("Lock Co", email);
        using var client = api.CreateClient();

        for (var i = 0; i < 5; i++)
            await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "wrong password!!"), _ct);
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, ApiFactory.Password), _ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task Me_requires_a_token()
    {
        using var client = api.CreateClient();

        var response = await client.GetAsync("/api/auth/me", _ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Public_endpoints_need_no_token()
    {
        using var client = api.CreateClient();

        var live = await client.GetAsync("/health/live", _ct);
        var info = await client.GetAsync("/api/system/info", _ct);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, info.StatusCode);
    }
}
