using System.Net;
using System.Net.Http.Json;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.Auth;
using AiSupport.Api.Features.Businesses;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.IntegrationTests.Validation;

// The two validation layers working together through the real pipeline (Chunk 3.4).
public sealed class ValidationEndpointsTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<ValidationProblemDetails> ExpectValidationProblem(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(_ct))!;
    }

    [Fact]
    public async Task Dto_validation_returns_friendly_messages()
    {
        var owner = await api.RegisterAsync("Friendly Co");
        using var client = api.CreateClient(owner.AccessToken);

        var problem = await ExpectValidationProblem(
            await client.PutAsJsonAsync("/api/business", new UpdateBusinessRequest("X"), _ct));

        Assert.Equal(["Business name must be between 2 and 200 characters."], problem.Errors["Name"]);
    }

    [Fact]
    public async Task Domain_validation_catches_what_dto_validation_misses()
    {
        var owner = await api.RegisterAsync("Domain Co");
        using var client = api.CreateClient(owner.AccessToken);

        // "  X  " is 5 characters, so [StringLength(MinimumLength = 2)] passes; after trimming it's "X".
        // The entity rejects it, and DomainValidationExceptionHandler returns the same 400 shape.
        var problem = await ExpectValidationProblem(
            await client.PutAsJsonAsync("/api/business", new UpdateBusinessRequest("  X  "), _ct));

        Assert.Equal(["Business name must be between 2 and 200 characters."], problem.Errors["Name"]);
        Assert.Equal("Domain Co", (await client.GetFromJsonAsync<BusinessResponse>("/api/business", _ct))!.Name);
    }

    [Fact]
    public async Task Domain_validation_on_assistants_maps_to_the_request_field()
    {
        var owner = await api.RegisterAsync("Assistant Domain Co");
        using var client = api.CreateClient(owner.AccessToken);

        var problem = await ExpectValidationProblem(await client.PostAsJsonAsync("/api/assistants",
            new AssistantRequest(" A ", null, "Hi", "Rules", false), _ct));

        Assert.Equal(["Name must be between 2 and 100 characters."], problem.Errors["Name"]);
    }

    [Fact]
    public async Task Register_reports_entity_errors_on_the_BusinessName_field()
    {
        using var client = api.CreateClient();

        var problem = await ExpectValidationProblem(await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("  X  ", ApiFactory.UniqueEmail("trim"), ApiFactory.Password), _ct));

        Assert.Contains("BusinessName", problem.Errors.Keys);
    }

    [Fact]
    public async Task Loading_rows_does_not_re_run_entity_validation()
    {
        // A row that breaks today's rules (e.g. written before a rule got stricter) must still load:
        // EF uses the private parameterless constructor, not the validating public one.
        var owner = await api.RegisterAsync("Legacy Co");
        await using var scoped = api.CreateDbContext(owner.User.BusinessId);
        var id = Guid.CreateVersion7();
        await scoped.Db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO assistants (id, business_id, name, welcome_message, system_instructions, is_active, public_key, created_at_utc, updated_at_utc)
            VALUES ({id}, {owner.User.BusinessId}, 'X', 'Hi', 'Rules', false, {"legacykey000000000000a"}, now(), now())
            """, _ct);

        var loaded = await scoped.Db.Assistants.SingleAsync(a => a.Id == id, _ct);

        Assert.Equal("X", loaded.Name);
        Assert.Throws<DomainValidationException>(() => loaded.Update("X", null, "Hi", "Rules", false));
    }
}
