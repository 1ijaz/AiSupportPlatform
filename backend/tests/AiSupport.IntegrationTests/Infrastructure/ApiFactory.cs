using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using AiSupport.Api.Data;
using AiSupport.Api.Features.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;
using Testcontainers.Qdrant;

namespace AiSupport.IntegrationTests.Infrastructure;

// Runs the REAL API in memory (WebApplicationFactory: no ports, no separate process) against a REAL,
// throwaway PostgreSQL 18 started in Docker by Testcontainers. Real Postgres matters here: tenant filters,
// unique indexes and snake_case SQL are exactly what an in-memory fake would NOT test faithfully.
//
// One container + one migrated database for the whole test run (assembly fixture, see AssemblyInfo.cs);
// tests stay independent by using unique emails/businesses instead of resetting the database.
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Same major version as the dev database. The image is already in the local Docker cache.
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    // A real, throwaway Qdrant (same version as docker-compose.yml): filters, payload indexes and scores are
    // exactly what a fake vector store would not test faithfully.
    private readonly QdrantContainer _qdrant = new QdrantBuilder("qdrant/qdrant:v1.20.2").Build();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _qdrant.StartAsync());

        // Apply the real migrations, the same ones `dotnet ef database update` runs.
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing" environment: no user-secrets, no dev-only logging; everything comes from here.
        builder.UseEnvironment("Testing");

        // UseSetting (not ConfigureAppConfiguration) because Program.cs reads some values while the
        // builder is still being configured, before app-configuration callbacks would apply.
        builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString());
        builder.UseSetting("Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        builder.UseSetting("RateLimiting:AuthRequestsPerMinute", "10000");
        builder.UseSetting("RateLimiting:PublicChatRequestsPerMinute", "10000");
        builder.UseSetting("RateLimiting:PlaygroundRequestsPerMinute", "10000");
        builder.UseSetting("RateLimiting:RequestsPerMinute", "100000");
        builder.UseSetting("Cors:AllowedOrigins:0", CorsOrigin);   // 12.2: so the CORS policy can be tested
        builder.UseSetting("Qdrant:Host", _qdrant.Hostname);
        builder.UseSetting("Qdrant:HttpPort", _qdrant.GetMappedPublicPort(6333).ToString());
        builder.UseSetting("Qdrant:GrpcPort", _qdrant.GetMappedPublicPort(6334).ToString());

        // Keep test output readable: only warnings and errors from the app.
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.UseSetting("Logging:LogLevel:Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware", "Warning");

        // No real AI in integration tests: replace the whole IChatClient pipeline with a fast, deterministic fake.
        // (Point Ollama at a closed port too, so nothing accidentally reaches a locally running Ollama.)
        builder.UseSetting("Ai:OllamaEndpoint", "http://127.0.0.1:1");
        builder.UseSetting("Ai:WarmUpOnStart", "false");
        // Phase 13: no real web search either (a closed port; tests that need search use fakes).
        builder.UseSetting("WebSearch:SearxngEndpoint", "http://127.0.0.1:1");

        // Uploaded files go to a throwaway folder, deleted in DisposeAsync.
        builder.UseSetting("Storage:RootPath", StorageRoot);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IChatClient>();
            services.AddSingleton<IChatClient>(FakeChat);
            services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
            services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(FakeEmbeddings);
            services.RemoveAll<AiSupport.Api.Features.WebSearch.IWebSearchClient>();
            services.AddSingleton<AiSupport.Api.Features.WebSearch.IWebSearchClient>(FakeWeb);
            services.RemoveAll<AiSupport.Api.Features.WebSearch.IWebPageFetcher>();
            services.AddSingleton<AiSupport.Api.Features.WebSearch.IWebPageFetcher>(FakeWeb);
        });
    }

    public FakeChatClient FakeChat { get; } = new();

    public FakeEmbeddingGenerator FakeEmbeddings { get; } = new();

    public FakeWeb FakeWeb { get; } = new();

    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "aisupport-tests", Guid.NewGuid().ToString("N"));

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _qdrant.DisposeAsync();
        if (Directory.Exists(StorageRoot))
            Directory.Delete(StorageRoot, recursive: true);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    public const string CorsOrigin = "https://app.example";

    public const string Password = "correct horse battery";

    public static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@test.example";

    // Registers a new business + owner and returns the auth response (token + user).
    public async Task<AuthResponse> RegisterAsync(string businessName, string? email = null)
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(businessName, email ?? UniqueEmail("owner"), Password));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    public TenantScopedDb CreateDbContext(Guid? tenant) => new(Services, tenant);

    // A DI scope acting for one tenant, the way a background job does (TenantContext.RunAs), without HTTP.
    public AsyncServiceScope CreateTenantScope(Guid tenant)
    {
        var scope = Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<AiSupport.Api.Common.Tenancy.TenantContext>().RunAs(tenant);
        return scope;
    }

    public HttpClient CreateClient(string accessToken)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }
}
