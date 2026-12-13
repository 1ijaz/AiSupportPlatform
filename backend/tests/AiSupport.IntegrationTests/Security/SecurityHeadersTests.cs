using System.Net;
using System.Text;
using AiSupport.Api.Common.Security;
using AiSupport.Api.Features.PublicChat;
using AiSupport.IntegrationTests.Infrastructure;

namespace AiSupport.IntegrationTests.Security;

// 12.2: browser-facing hardening: security headers on every kind of response, and a CORS policy that allows only the
// configured origin, the methods and the headers the frontend really uses.
public sealed class SecurityHeadersTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static void AssertHardened(HttpResponseMessage response)
    {
        var what = $"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri!.AbsolutePath} ({(int)response.StatusCode})";
        Assert.True(response.Headers.TryGetValues("X-Content-Type-Options", out var nosniff), what);
        Assert.Equal("nosniff", Assert.Single(nosniff));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Cross-Origin-Resource-Policy")));
    }

    [Fact]
    public async Task Every_kind_of_response_carries_the_security_headers()
    {
        using var anonymous = api.CreateClient();
        var auth = await api.RegisterAsync("Headers Shoes");
        using var owner = api.CreateClient(auth.AccessToken);

        AssertHardened(await anonymous.GetAsync("/api/system/info", _ct));                    // 200
        AssertHardened(await anonymous.GetAsync("/api/assistants", _ct));                     // 401
        AssertHardened(await anonymous.GetAsync("/api/does-not-exist", _ct));                 // 404 (status-code pages)
        AssertHardened(await owner.PostAsync("/api/assistants",                               // 400 (validation)
            new StringContent("{}", Encoding.UTF8, "application/json"), _ct));
        AssertHardened(await anonymous.GetAsync("/health/live", _ct));                        // health
    }

    private async Task<HttpResponseMessage> PreflightAsync(string origin, string method, string headers = "content-type")
    {
        using var anonymous = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/assistants");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", method);
        request.Headers.Add("Access-Control-Request-Headers", headers);
        return await anonymous.SendAsync(request, _ct);
    }

    [Fact]
    public async Task Cors_allows_the_configured_origin_with_the_frontends_methods_and_headers()
    {
        var response = await PreflightAsync(ApiFactory.CorsOrigin, "PUT",
            $"authorization,content-type,{PublicChatController.AccessTokenHeader.ToLowerInvariant()}");

        Assert.Equal(ApiFactory.CorsOrigin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));   // JWT in a header, never cookies
    }

    [Fact]
    public async Task Cors_refuses_other_origins()
    {
        var response = await PreflightAsync("https://evil.example", "GET");

        // Without Access-Control-Allow-Origin the BROWSER blocks the real request.
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Cors_does_not_allow_methods_or_headers_the_frontend_doesnt_use()
    {
        // For an allowed origin ASP.NET Core still answers, but leaves the method/header out of the allow lists; the
        // browser compares those lists with what it asked for and blocks the real request.
        var method = await PreflightAsync(ApiFactory.CorsOrigin, "PATCH");
        var header = await PreflightAsync(ApiFactory.CorsOrigin, "GET", "x-debug-override");

        Assert.DoesNotContain("PATCH", AllowList(method, "Access-Control-Allow-Methods"));
        Assert.DoesNotContain("x-debug-override", AllowList(header, "Access-Control-Allow-Headers"));
    }

    private static string AllowList(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(',', values) : "";
}
