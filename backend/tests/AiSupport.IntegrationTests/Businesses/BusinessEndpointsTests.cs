using System.Net;
using System.Net.Http.Json;
using AiSupport.Api.Features.Businesses;
using AiSupport.IntegrationTests.Infrastructure;

namespace AiSupport.IntegrationTests.Businesses;

public sealed class BusinessEndpointsTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_returns_the_callers_business()
    {
        var owner = await api.RegisterAsync("Profile Co");
        using var client = api.CreateClient(owner.AccessToken);

        var business = await client.GetFromJsonAsync<BusinessResponse>("/api/business", _ct);

        Assert.Equal(owner.User.BusinessId, business!.Id);
        Assert.Equal("Profile Co", business.Name);
    }

    [Fact]
    public async Task Update_renames_the_business_and_trims_whitespace()
    {
        var owner = await api.RegisterAsync("Old Name");
        using var client = api.CreateClient(owner.AccessToken);

        var response = await client.PutAsJsonAsync("/api/business", new UpdateBusinessRequest("  New Name  "), _ct);

        response.EnsureSuccessStatusCode();
        var reloaded = await client.GetFromJsonAsync<BusinessResponse>("/api/business", _ct);
        Assert.Equal("New Name", reloaded!.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("X")]
    public async Task Update_with_invalid_name_returns_400(string name)
    {
        var owner = await api.RegisterAsync("Valid Co");
        using var client = api.CreateClient(owner.AccessToken);

        var response = await client.PutAsJsonAsync("/api/business", new UpdateBusinessRequest(name), _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Renaming_one_business_never_affects_another()
    {
        var a = await api.RegisterAsync("Tenant A Original");
        var b = await api.RegisterAsync("Tenant B Original");
        using var clientA = api.CreateClient(a.AccessToken);
        using var clientB = api.CreateClient(b.AccessToken);

        (await clientB.PutAsJsonAsync("/api/business", new UpdateBusinessRequest("B Renamed"), _ct)).EnsureSuccessStatusCode();

        var businessA = await clientA.GetFromJsonAsync<BusinessResponse>("/api/business", _ct);
        var businessB = await clientB.GetFromJsonAsync<BusinessResponse>("/api/business", _ct);
        Assert.Equal("Tenant A Original", businessA!.Name);
        Assert.Equal("B Renamed", businessB!.Name);
    }

    [Fact]
    public async Task Requires_a_token()
    {
        using var client = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/business", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PutAsJsonAsync("/api/business", new UpdateBusinessRequest("Nope"), _ct)).StatusCode);
    }
}
