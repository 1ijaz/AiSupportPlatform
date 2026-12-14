using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using AiSupport.Api.AI;
using AiSupport.Api.AI.Retrieval;
using AiSupport.Api.AI.VectorStore;
using AiSupport.Api.Common.Configuration;
using AiSupport.Api.Common.Errors;
using AiSupport.Api.Common.Health;
using AiSupport.Api.Common.OpenApi;
using AiSupport.Api.Common.Security;
using AiSupport.Api.Common.Storage;
using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Agents;
using AiSupport.Api.Features.Analytics;
using AiSupport.Api.Features.Refunds;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.Auth;
using AiSupport.Api.Features.Businesses;
using AiSupport.Api.Features.Chat;
using AiSupport.Api.Features.Conversations;
using AiSupport.Api.Features.KnowledgeBase;
using AiSupport.Api.Features.KnowledgeBase.Chunking;
using AiSupport.Api.Features.KnowledgeBase.Extraction;
using AiSupport.Api.Features.KnowledgeBase.Processing;
using AiSupport.Api.Features.KnowledgeBase.Search;
using AiSupport.Api.Features.PublicChat;
using AiSupport.Api.Features.Tools;
using AiSupport.Api.Features.WebSearch;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Qdrant.Client;
using Scalar.AspNetCore;

// ─────────────────────────────────────────────────────────────────────────────
// Program.cs has two halves:
//   1. "builder" phase: register SERVICES in the dependency-injection (DI) container.
//      Nothing runs yet; we only describe what the app *can* create.
//   2. "app" phase: build the MIDDLEWARE PIPELINE, the ordered chain every HTTP
//      request passes through (and the response passes back through in reverse).
// Later chunks add AI services here (IChatClient, IEmbeddingGenerator, Qdrant) in the
// builder phase, so the rest of the app only ever asks DI for an interface.
// ─────────────────────────────────────────────────────────────────────────────
var builder = WebApplication.CreateBuilder(args);

// CONFIGURATION LAYERING: CreateBuilder already loads these sources, and later ones override earlier ones:
//   appsettings.json → appsettings.{Environment}.json → user-secrets (Development only)
//   → environment variables → command-line args.
// So a secret like a DB password lives in user-secrets on your machine and in an env var
// in production, and is NEVER committed in appsettings.json.

// ── Logging ─────────────────────────────────────────────────────────────────
// One line per log entry with a timestamp: easier to follow when watching slow AI calls.
builder.Logging.AddSimpleConsole(options =>
{
    options.SingleLine = true;
    options.TimestampFormat = "HH:mm:ss ";
});

// Logs one line per request: method, path, status code and duration.
// Deliberately NOT logging headers or bodies: they would contain JWTs (Phase 2),
// customer chat messages and uploaded document text (sensitive data).
builder.Services.AddHttpLogging(options =>
{
    options.LoggingFields = HttpLoggingFields.RequestMethod
                          | HttpLoggingFields.RequestPath
                          | HttpLoggingFields.ResponseStatusCode
                          | HttpLoggingFields.Duration;
    options.CombineLogs = true;
});

// ── Error handling ──────────────────────────────────────────────────────────
// AddProblemDetails = the standard error JSON format; GlobalExceptionHandler = what to
// do with unhandled exceptions. Both are activated by UseExceptionHandler() below.
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Instance = $"{context.HttpContext.Request.Method} {context.HttpContext.Request.Path}";
});
// Handlers are tried in registration order: specific ones first, the catch-all last.
builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();          // body too large / malformed → 413/400
builder.Services.AddExceptionHandler<DomainValidationExceptionHandler>();   // entity validation → 400
builder.Services.AddExceptionHandler<AiUnavailableExceptionHandler>();      // AI down/slow/missing model → 503
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();             // everything else → 500

// ── Typed configuration (options pattern) + CORS ────────────────────────────
// Bind the "Cors" section to CorsSettings and validate it when the app STARTS,
// so a bad value fails fast with a clear message instead of failing on the first request.
builder.Services.AddOptions<CorsSettings>()
    .Bind(builder.Configuration.GetSection(CorsSettings.SectionName))
    .Validate(CorsSettings.IsValid,
        "Cors:AllowedOrigins must contain origins like 'http://localhost:5173' (no path, no trailing slash).")
    .ValidateOnStart();

const string FrontendCorsPolicy = "Frontend";
builder.Services.AddCors();
// Configure the CORS policy FROM our typed settings. DI hands us IOptions<CorsSettings>
// when ASP.NET Core first needs CorsOptions, so no hardcoded origins anywhere.
builder.Services.AddOptions<CorsOptions>()
    .Configure<IOptions<CorsSettings>>((cors, settings) =>
        cors.AddPolicy(FrontendCorsPolicy, policy => policy
            .WithOrigins(settings.Value.AllowedOrigins)
            // 12.2: only what the frontend really sends. No AllowCredentials: the JWT travels in a header, not a cookie,
            // so another site can't make a browser send it along.
            .WithMethods("GET", "POST", "PUT", "DELETE")
            .WithHeaders("Authorization", "Content-Type", "Accept", PublicChatController.AccessTokenHeader)
            .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));

// Enums travel as names ("Ready"), not numbers (2): readable, and stable if enum members are reordered.
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Generates an OpenAPI (Swagger) JSON description of every endpoint at /openapi/v1.json.
// This is built into .NET 9+, so the Swashbuckle package is no longer needed.
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecuritySchemeTransformer>());

// ── Infrastructure: PostgreSQL + Qdrant ─────────────────────────────────────
// The connection string (with password) comes from user-secrets, written by
// infra/postgres/setup-database.ps1. It is never stored in appsettings.json.
// Fail fast with a helpful message rather than a cryptic error on the first DB call.
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException(
        "Connection string 'ConnectionStrings:Default' is missing. " +
        "Run infra/postgres/setup-database.ps1 once to create the database and store it in user-secrets.");

// EF Core: AppDbContext is registered as SCOPED (one per request) and talks to PostgreSQL via Npgsql.
//   • UseSnakeCaseNamingConvention: CreatedAtUtc → created_at_utc. PostgreSQL folds unquoted names
//     to lower case, so PascalCase names would need "quotes" in every hand-written SQL query.
//   • EnableRetryOnFailure: transient errors (DB restarting, network blip) are retried automatically.
//   • Detailed errors + sensitive data logging only in Development: they can log parameter VALUES
//     (later: customer messages, emails), which must never reach production logs.
// Multi-tenancy: which business is this request for? (from the JWT's business_id claim)
builder.Services.AddHttpContextAccessor();
// One TenantContext per scope; ITenantContext (read-only) for everyone, TenantContext itself for jobs that call RunAs.
builder.Services.AddScoped<TenantContext>();
builder.Services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

builder.Services.AddDbContext<AppDbContext>(options =>
{
    options.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(maxRetryCount: 3))
           .UseSnakeCaseNamingConvention()
           // EF warns that Business has a tenant filter but is the REQUIRED end of AppUser → Business, so a
           // query joining users to businesses drops users whose business is filtered out. That is exactly
           // the intended isolation (you can't see another tenant's business through its users), so we
           // acknowledge the warning rather than weaken the filter.
           .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));

    if (builder.Environment.IsDevelopment())
    {
        options.EnableDetailedErrors()
               .EnableSensitiveDataLogging();
    }
});

// ── Identity: user accounts, password hashing, lockout ──────────────────────
// AddIdentityCore (not AddIdentity) registers the user/password machinery WITHOUT cookie
// authentication: our admin app authenticates with JWT bearer tokens (Chunk 2.3).
builder.Services.AddIdentityCore<AppUser>(options =>
    {
        // Password policy follows current NIST guidance (SP 800-63B): LENGTH beats complexity rules.
        // "Tr0ub4dor&3"-style rules make passwords harder to remember, not harder to crack.
        options.Password.RequiredLength = 10;
        options.Password.RequiredUniqueChars = 4;      // rejects "aaaaaaaaaa"
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;

        // Brute-force protection: 5 wrong passwords → account locked for 15 minutes.
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Lockout.AllowedForNewUsers = true;

        // The email is the login name, so it must be unique (checked case-insensitively
        // via the NormalizedEmail column).
        options.User.RequireUniqueEmail = true;
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<AppDbContext>()  // store users in AppDbContext → PostgreSQL
    .AddSignInManager();                       // password checks WITH lockout counting (used by login)

// ── Authentication (JWT bearer) + Authorization ─────────────────────────────
builder.Services.AddOptions<JwtSettings>()
    .Bind(builder.Configuration.GetSection(JwtSettings.SectionName))
    .ValidateDataAnnotations()
    .Validate(JwtSettings.HasStrongKey, "Jwt:SigningKey must be Base64 for at least 32 random bytes (256 bits).")
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);   // injectable clock → tests can control "now"
builder.Services.AddSingleton<ITokenService, JwtTokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IBusinessService, BusinessService>();
builder.Services.AddScoped<IAssistantService, AssistantService>();
builder.Services.AddScoped<IAssistantChatService, AssistantChatService>();
builder.Services.AddScoped<IDocumentService, DocumentService>();
builder.Services.AddScoped<IKnowledgeSearchService, KnowledgeSearchService>();
builder.Services.AddScoped<IConversationStore, ConversationStore>();
builder.Services.AddScoped<IConversationService, ConversationService>();
builder.Services.AddScoped<ProductTools>();
builder.Services.AddScoped<OrderTools>();
builder.Services.AddScoped<TicketTools>();
builder.Services.AddScoped<RefundTools>();
builder.Services.AddScoped<WebSearchTools>();   // Phase 13
builder.Services.AddScoped<RefundApprovalFlow>();   // 10.3: human-in-the-loop refunds
builder.Services.AddScoped<AnalyticsService>();   // Phase 11: dashboard figures
builder.Services.AddScoped<ToolInvoker>();
builder.Services.AddScoped<SupportAgentFactory>();
builder.Services.AddScoped<IAssistantToolbox, AssistantToolbox>();

// Retrieval (7.1): top-k + minimum score from "Ai:Retrieval"; scoped like the vector store it uses.
builder.Services.AddOptions<RetrievalSettings>()
    .Bind(builder.Configuration.GetSection(RetrievalSettings.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddScoped<IKnowledgeRetriever, KnowledgeRetriever>();

// Uploaded files: local folder from configuration (Storage:RootPath), validated at startup.
builder.Services.AddOptions<StorageSettings>()
    .Bind(builder.Configuration.GetSection(StorageSettings.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<IFileStorage, LocalFileStorage>();

// Text extractors: one per document kind, stateless → singletons. The resolver picks by DocumentKind.
builder.Services.AddSingleton<ITextExtractor, TxtExtractor>();
builder.Services.AddSingleton<ITextExtractor, PdfExtractor>();
builder.Services.AddSingleton<ITextExtractor, DocxExtractor>();
builder.Services.AddSingleton<TextExtractorResolver>();

// Chunking (6.1): size/overlap from "Ai:Chunking"; the chunker is pure and stateless → singleton.
builder.Services.AddOptions<ChunkingSettings>()
    .Bind(builder.Configuration.GetSection(ChunkingSettings.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton(sp => new TextChunker(sp.GetRequiredService<IOptions<ChunkingSettings>>().Value));

// ── Background jobs (Hangfire, stored in PostgreSQL) ────────────────────────
// Jobs are rows in PostgreSQL (schema "hangfire", created by Hangfire itself on startup), so queued work
// survives restarts and needs no extra infrastructure such as Redis or RabbitMQ.
builder.Services.AddHangfire(config => config
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(
        storage => storage.UseNpgsqlConnection(connectionString),
        new PostgreSqlStorageOptions
        {
            SchemaName = "hangfire",
            PrepareSchemaIfNecessary = true,
            // How often idle workers check for new jobs. The default (15 s) would make a fresh upload sit in
            // "Uploaded" noticeably long; 2 s is responsive and still cheap.
            QueuePollInterval = TimeSpan.FromSeconds(2),
        }));

// The server that actually RUNS jobs, inside this API process. Two workers: extraction (and later embedding)
// is CPU-heavy, and this 4-core laptop also runs the AI model; more workers would just compete for cores.
builder.Services.AddHangfireServer(options => options.WorkerCount = 2);
builder.Services.AddScoped<DocumentProcessingJob>();
builder.Services.AddSingleton<IDocumentProcessingScheduler, HangfireDocumentProcessingScheduler>();
builder.Services.AddSingleton<IRefundResumeScheduler, HangfireRefundResumeScheduler>();

// AUTHENTICATION = "who are you?" The JwtBearer handler reads "Authorization: Bearer <token>",
// checks the signature, issuer, audience and expiry, and turns the claims into HttpContext.User.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtSettings>>((bearer, jwt) =>
    {
        // Keep JWT claim names as-is ("sub", "business_id"). By default .NET renames "sub" to a long
        // XML-era URI (http://schemas.xmlsoap.org/.../nameidentifier), which confuses everyone.
        bearer.MapInboundClaims = false;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Value.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Value.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(jwt.Value.SigningKeyBytes),
            // Only accept the algorithm we sign with. Blocks "algorithm confusion" attacks
            // (e.g. a forged token claiming "alg":"none").
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),   // default is 5 minutes: too generous
            NameClaimType = JwtRegisteredClaimNames.Email,
        };
    });

// AUTHORIZATION = "are you allowed?" FallbackPolicy applies to every endpoint WITHOUT its own
// [Authorize]/[AllowAnonymous]: SECURE BY DEFAULT. A new controller is protected even if we forget
// the attribute; public endpoints must opt out explicitly with [AllowAnonymous]/.AllowAnonymous().
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

// ── Rate limiting ───────────────────────────────────────────────────────────
// Lockout protects ONE account; this limits how fast ONE client (IP) can hit the auth endpoints at all,
// e.g. trying one common password against thousands of emails ("credential stuffing").
var authRequestsPerMinute = builder.Configuration.GetValue("RateLimiting:AuthRequestsPerMinute", 10);
// The public chat is anonymous and every message costs seconds of CPU (embedding + generation): per-IP limit too.
var publicChatRequestsPerMinute = builder.Configuration.GetValue("RateLimiting:PublicChatRequestsPerMinute", 10);
// 12.2: a ceiling for EVERY request (per user when signed in, else per IP), far above what a person clicking around needs,
// so one runaway script can't hog the server; and a tighter one for the playground, where each message runs the model.
var requestsPerMinute = builder.Configuration.GetValue("RateLimiting:RequestsPerMinute", 300);
var playgroundRequestsPerMinute = builder.Configuration.GetValue("RateLimiting:PlaygroundRequestsPerMinute", 20);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;  // default would be 503
    // The global limiter runs IN ADDITION to an endpoint's own policy; a request must pass both.
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: RateLimitPartitions.UserOrIp(context),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = requestsPerMinute,
                Window = TimeSpan.FromMinutes(1),
            }));
    options.AddPolicy(PlaygroundController.RateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: RateLimitPartitions.UserOrIp(context),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = playgroundRequestsPerMinute,
                Window = TimeSpan.FromMinutes(1),
            }));
    options.AddPolicy(AuthController.RateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: RateLimitPartitions.Ip(context),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authRequestsPerMinute,
                Window = TimeSpan.FromMinutes(1),
            }));
    options.AddPolicy(PublicChatController.RateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: RateLimitPartitions.Ip(context),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = publicChatRequestsPerMinute,
                Window = TimeSpan.FromMinutes(1),
            }));
});

// 12.2: the largest request body Kestrel accepts by default is ~28.6 MB. JSON requests here are a few KB (a playground chat
// with 20 messages of 2,000 characters is under 200 KB), so 1 MB is plenty; the document upload endpoint raises its own
// limit with [RequestSizeLimit]. Smaller bodies = less memory a single request can make the server buffer.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 1024 * 1024);

builder.Services.AddOptions<QdrantSettings>()
    .Bind(builder.Configuration.GetSection(QdrantSettings.SectionName))
    .ValidateDataAnnotations()   // enforces the [Required]/[Range] attributes on QdrantSettings
    .ValidateOnStart();

// Named HttpClient for Qdrant's REST API, configured once from QdrantSettings.
builder.Services.AddHttpClient(QdrantHealthCheck.HttpClientName, (services, client) =>
{
    var settings = services.GetRequiredService<IOptions<QdrantSettings>>().Value;
    client.BaseAddress = settings.HttpUri;
    client.Timeout = TimeSpan.FromSeconds(3);
    if (!string.IsNullOrEmpty(settings.ApiKey))
        client.DefaultRequestHeaders.Add("api-key", settings.ApiKey);
});

// Vector store (6.3): the gRPC client is thread-safe and holds a connection channel → singleton, as is the
// collection initializer (it remembers that the collection is ready). The store itself is SCOPED because it acts
// for one tenant (ITenantContext).
builder.Services.AddSingleton(services =>
{
    var settings = services.GetRequiredService<IOptions<QdrantSettings>>().Value;
    return new QdrantClient(settings.Host, settings.GrpcPort, https: false, apiKey: settings.ApiKey,
        loggerFactory: services.GetRequiredService<ILoggerFactory>());
});
builder.Services.AddSingleton<QdrantCollectionInitializer>();
builder.Services.AddScoped<IVectorStore, QdrantVectorStore>();

// Health checks report whether the app AND its dependencies are usable.
// Tag "ready" = a dependency the app needs to do real work. Ollama joins in Phase 4,
// so one URL tells us whether the whole AI stack is up.
builder.Services.AddHealthChecks()
    .Add(new HealthCheckRegistration(
        name: "postgres",
        factory: _ => new PostgresHealthCheck(connectionString),
        failureStatus: HealthStatus.Unhealthy,
        tags: ["ready"],
        // The very first connection after startup is slower (.NET JIT + Npgsql warm-up);
        // on this 4-core laptop it was measured at ~3 s, so 5 s avoids false "Unhealthy" results.
        timeout: TimeSpan.FromSeconds(5)))
    .AddCheck<QdrantHealthCheck>("qdrant", tags: ["ready"])
    // Degraded, not Unhealthy: without AI the rest of the app still works. Short timeout: it's a quick list call.
    .AddCheck<OllamaHealthCheck>("ollama", failureStatus: HealthStatus.Degraded, tags: ["ready"],
        timeout: TimeSpan.FromSeconds(3))
    // Phase 13: like Ollama, a missing search engine degrades the app instead of taking it down.
    .AddCheck<SearxngHealthCheck>("searxng", failureStatus: HealthStatus.Degraded, tags: ["ready"],
        timeout: TimeSpan.FromSeconds(3));

// ── AI (Microsoft.Extensions.AI IChatClient backed by Ollama) ───────────────
builder.Services.AddAiServices(builder.Configuration);
builder.Services.AddWebSearch(builder.Configuration);   // Phase 13: live web search through a local SearXNG

var app = builder.Build();

// ── Middleware pipeline: ORDER MATTERS ──────────────────────────────────────
// 1. Request logging OUTERMOST, so it records the FINAL status code and total duration.
//    (If it sat inside the exception handler, a crashed request would be logged as 200,
//    because the handler only sets 500 after the inner middleware has finished.)
app.UseHttpLogging();
// 1b. Security headers on every response, including error responses written further in (12.2, SecurityHeadersMiddleware).
app.UseMiddleware<SecurityHeadersMiddleware>();
// 2. Exception handler next, so it wraps (and can catch errors from) everything after it.
app.UseExceptionHandler();
// 3. Turns empty error responses (e.g. 404 for an unknown URL, 405) into ProblemDetails JSON too.
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    // Exposes the OpenAPI JSON document...
    app.MapOpenApi().AllowAnonymous();
    // ...and Scalar renders it as an interactive API explorer at /scalar.
    // Development-only: we don't want to publish our API surface in production.
    app.MapScalarApiReference().AllowAnonymous();

    // Hangfire dashboard at /hangfire: queued/processing/failed jobs, with exception details and retry buttons.
    // A browser can't send our JWT to it, so it's opted out of the fallback policy; Hangfire's own default filter
    // then allows LOCAL requests only (localhost). Development only, like Scalar.
    app.MapHangfireDashboard("/hangfire").AllowAnonymous();
}

// HSTS: "only ever use HTTPS for this site" (browsers remember it). Not in Development: it would stick to localhost.
if (!app.Environment.IsDevelopment())
    app.UseHsts();
app.UseHttpsRedirection();

// 4. CORS before auth: browser "preflight" OPTIONS requests carry no credentials and
//    must be answered before authentication/authorization would reject them.
app.UseCors(FrontendCorsPolicy);

// 5. Authentication BEFORE authorization: first establish WHO the caller is (from the JWT),
//    then decide whether they may proceed. Swapped, every request would look anonymous.
app.UseAuthentication();
app.UseAuthorization();

// 6. Rate limiting after routing/auth, so endpoint-specific policies ([EnableRateLimiting]) apply.
app.UseRateLimiter();

app.MapControllers();

// Health endpoints stay public (monitoring tools don't log in); readiness hides error details outside Development.
// LIVENESS: "is the process alive?" Runs no dependency checks (Predicate => false).
// A container orchestrator would restart the app only if THIS fails.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();

// READINESS: "can the app do real work?" Checks PostgreSQL + Qdrant; JSON per dependency.
// HTTP 200 when all are healthy, 503 if any is unhealthy.
app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = HealthResponseWriter.WriteJson,
}).AllowAnonymous();

await app.RunAsync();
