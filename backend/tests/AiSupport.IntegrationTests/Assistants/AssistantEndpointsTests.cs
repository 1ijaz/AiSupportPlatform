using System.Net;
using System.Net.Http.Json;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AiSupport.IntegrationTests.Assistants;

public sealed class AssistantEndpointsTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static AssistantRequest Request(string name = "Returns Helper", bool isActive = false) => new(
        name,
        "Handles return questions",
        "Hi! How can I help with your return?",
        "You help customers of an online shoe shop with returns. Be brief and friendly.",
        isActive);

    private async Task<(HttpClient Client, AssistantResponse Assistant)> OwnerWithAssistantAsync(string business)
    {
        var owner = await api.RegisterAsync(business);
        var client = api.CreateClient(owner.AccessToken);
        var response = await client.PostAsJsonAsync("/api/assistants", Request(), _ct);
        response.EnsureSuccessStatusCode();
        return (client, (await response.Content.ReadFromJsonAsync<AssistantResponse>(_ct))!);
    }

    // ── CRUD ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Create_returns_201_with_location_and_a_draft_assistant()
    {
        var owner = await api.RegisterAsync("Create Co");
        using var client = api.CreateClient(owner.AccessToken);

        var response = await client.PostAsJsonAsync("/api/assistants",
            Request("  Returns Helper  ") with { Description = "   " }, _ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<AssistantResponse>(_ct);
        Assert.Equal($"/api/assistants/{created!.Id}", response.Headers.Location!.AbsolutePath);
        Assert.Equal("Returns Helper", created.Name);       // trimmed
        Assert.Null(created.Description);                    // whitespace-only → null
        Assert.False(created.IsActive);
        Assert.Equal(Assistant.PublicKeyLength, created.PublicKey.Length);
    }

    [Fact]
    public async Task Get_list_update_and_delete_round_trip()
    {
        var (client, assistant) = await OwnerWithAssistantAsync("Crud Co");
        using var _ = client;

        var fetched = await client.GetFromJsonAsync<AssistantResponse>($"/api/assistants/{assistant.Id}", _ct);
        Assert.Equal(assistant.SystemInstructions, fetched!.SystemInstructions);

        var updateResponse = await client.PutAsJsonAsync($"/api/assistants/{assistant.Id}",
            Request("Returns & Exchanges", isActive: true), _ct);
        updateResponse.EnsureSuccessStatusCode();
        var updated = await updateResponse.Content.ReadFromJsonAsync<AssistantResponse>(_ct);
        Assert.Equal("Returns & Exchanges", updated!.Name);
        Assert.True(updated.IsActive);
        Assert.Equal(assistant.PublicKey, updated.PublicKey);      // key is stable across edits
        Assert.True(updated.UpdatedAtUtc > assistant.UpdatedAtUtc);

        var list = await client.GetFromJsonAsync<List<AssistantSummaryResponse>>("/api/assistants", _ct);
        Assert.Equal([assistant.Id], list!.Select(a => a.Id));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/assistants/{assistant.Id}", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/assistants/{assistant.Id}", _ct)).StatusCode);
    }

    [Fact]
    public async Task List_is_sorted_by_name()
    {
        var owner = await api.RegisterAsync("Sort Co");
        using var client = api.CreateClient(owner.AccessToken);
        foreach (var name in new[] { "Charlie", "Alpha", "Bravo" })
            (await client.PostAsJsonAsync("/api/assistants", Request(name), _ct)).EnsureSuccessStatusCode();

        var list = await client.GetFromJsonAsync<List<AssistantSummaryResponse>>("/api/assistants", _ct);

        Assert.Equal(["Alpha", "Bravo", "Charlie"], list!.Select(a => a.Name));
    }

    [Fact]
    public async Task Public_keys_are_unique()
    {
        var owner = await api.RegisterAsync("Keys Co");
        using var client = api.CreateClient(owner.AccessToken);

        var keys = new HashSet<string>();
        for (var i = 0; i < 5; i++)
        {
            var response = await client.PostAsJsonAsync("/api/assistants", Request($"Assistant {i}"), _ct);
            keys.Add((await response.Content.ReadFromJsonAsync<AssistantResponse>(_ct))!.PublicKey);
        }

        Assert.Equal(5, keys.Count);
    }

    [Fact]
    public async Task Invalid_request_returns_400_with_field_errors()
    {
        var owner = await api.RegisterAsync("Invalid Co");
        using var client = api.CreateClient(owner.AccessToken);

        var response = await client.PostAsJsonAsync("/api/assistants", Request() with
        {
            Name = "",
            SystemInstructions = new string('x', Assistant.SystemInstructionsMaxLength + 1),
        }, _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(_ct);
        Assert.Contains("Name", problem!.Errors.Keys);
        Assert.Contains("SystemInstructions", problem.Errors.Keys);
    }

    [Fact]
    public async Task Unknown_id_returns_404()
    {
        var owner = await api.RegisterAsync("Unknown Co");
        using var client = api.CreateClient(owner.AccessToken);
        var id = Guid.CreateVersion7();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/assistants/{id}", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/assistants/{id}", Request(), _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/assistants/{id}", _ct)).StatusCode);
    }

    // ── Tenant isolation ────────────────────────────────────────────────────

    [Fact]
    public async Task Another_business_cannot_list_read_update_or_delete_my_assistant()
    {
        var (clientA, assistantA) = await OwnerWithAssistantAsync("Owner A");
        var b = await api.RegisterAsync("Intruder B");
        using var _ = clientA;
        using var clientB = api.CreateClient(b.AccessToken);
        var url = $"/api/assistants/{assistantA.Id}";

        var listB = await clientB.GetFromJsonAsync<List<AssistantSummaryResponse>>("/api/assistants", _ct);
        Assert.Empty(listB!);

        // 404, not 403: B can't even learn that the id exists.
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync(url, _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.PutAsJsonAsync(url, Request("Hijacked", true), _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.DeleteAsync(url, _ct)).StatusCode);

        // A's assistant is untouched.
        var stillA = await clientA.GetFromJsonAsync<AssistantResponse>(url, _ct);
        Assert.Equal(assistantA.Name, stillA!.Name);
        Assert.False(stillA.IsActive);
    }

    [Fact]
    public async Task Requires_a_token()
    {
        using var client = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/assistants", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/assistants", Request(), _ct)).StatusCode);
    }
}
