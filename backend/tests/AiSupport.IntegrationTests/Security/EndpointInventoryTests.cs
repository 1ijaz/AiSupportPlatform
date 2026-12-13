using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace AiSupport.IntegrationTests.Security;

// 12.1: an AUTOMATIC inventory of every endpoint the API exposes. Instead of hand-writing one "returns 401" test per
// route (and forgetting the next one somebody adds), the test asks ASP.NET Core's routing for ALL endpoints and checks:
//   1. only the endpoints on a short, reviewed allowlist are anonymous;
//   2. every other endpoint really answers 401 without a token.
// Adding a new [AllowAnonymous] endpoint therefore fails this test until someone consciously adds it to the list.
public sealed partial class EndpointInventoryTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // "METHOD route". Everything else must require a signed-in user.
    private static readonly HashSet<string> AnonymousAllowlist =
    [
        "POST api/auth/register",
        "POST api/auth/login",
        "GET api/system/info",
        "GET api/system/throw",   // anonymous but returns 404 outside Development
        "GET api/public/assistants/{publicKey}",
        "GET api/public/assistants/{publicKey}/conversations/{conversationId:guid}",
        "POST api/public/assistants/{publicKey}/chat/stream",
        "* health/live",
        "* health",
    ];

    private sealed record EndpointInfo(string Method, string Route, bool Anonymous)
    {
        public string Key => $"{Method} {Route}";
    }

    private List<EndpointInfo> Endpoints()
    {
        var source = api.Services.GetRequiredService<EndpointDataSource>();
        return [.. source.Endpoints.OfType<RouteEndpoint>().SelectMany(e =>
        {
            var methods = e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"];
            var anonymous = e.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var route = e.RoutePattern.RawText!.Trim('/');
            return methods.Select(m => new EndpointInfo(m, route, anonymous));
        })];
    }

    [Fact]
    public void The_inventory_finds_the_api()
    {
        var endpoints = Endpoints();

        // A sanity check, so a broken inventory can't make the other tests pass vacuously.
        Assert.True(endpoints.Count >= 40, $"Only {endpoints.Count} endpoints found.");
        Assert.Contains(endpoints, e => e.Key == "GET api/assistants");
        Assert.Contains(endpoints, e => e.Key == "POST api/refunds/{id:guid}/approve");
    }

    [Fact]
    public void Only_allowlisted_endpoints_are_anonymous()
    {
        var anonymous = Endpoints().Where(e => e.Anonymous).Select(e => e.Key).Order().ToList();

        Assert.Equal(AnonymousAllowlist.Order(), anonymous);
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex RouteParameter();

    [Fact]
    public async Task Every_other_endpoint_answers_401_without_a_token()
    {
        using var anonymous = api.CreateClient();
        var protectedEndpoints = Endpoints().Where(e => !e.Anonymous).ToList();
        var failures = new List<string>();

        foreach (var endpoint in protectedEndpoints)
        {
            // Route parameters get a random (non-existent) id: authorization must reject BEFORE any lookup happens.
            var url = "/" + RouteParameter().Replace(endpoint.Route, _ => Guid.NewGuid().ToString());
            using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), url);
            if (endpoint.Method is "POST" or "PUT")
                request.Content = new StringContent("{}", Encoding.UTF8, "application/json");

            var response = await anonymous.SendAsync(request, _ct);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
                failures.Add($"{endpoint.Key} → {(int)response.StatusCode}");
        }

        Assert.NotEmpty(protectedEndpoints);
        Assert.Empty(failures);
    }

    [Fact]
    public async Task A_garbage_token_is_rejected_everywhere()
    {
        using var client = api.CreateClient("not.a.jwt");

        foreach (var url in new[] { "/api/assistants", "/api/conversations", "/api/refunds", "/api/analytics/overview" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(url, _ct)).StatusCode);
    }
}
