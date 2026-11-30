using AiSupport.Api.Common.Configuration;
using AiSupport.Api.Common.Errors;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.Extensions.Options;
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
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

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
            .AllowAnyHeader()
            .AllowAnyMethod()));

builder.Services.AddControllers();

// Generates an OpenAPI (Swagger) JSON description of every endpoint at /openapi/v1.json.
// This is built into .NET 9+, so the Swashbuckle package is no longer needed.
builder.Services.AddOpenApi();

// Health checks report whether the app AND its dependencies are usable.
// Right now it only proves "the process is up". In later chunks we'll register
// checks for PostgreSQL, Qdrant and Ollama, so one URL tells us if the AI
// stack is ready. That's very handy when a local model isn't running.
builder.Services.AddHealthChecks();

var app = builder.Build();

// ── Middleware pipeline: ORDER MATTERS ──────────────────────────────────────
// 1. Request logging OUTERMOST, so it records the FINAL status code and total duration.
//    (If it sat inside the exception handler, a crashed request would be logged as 200,
//    because the handler only sets 500 after the inner middleware has finished.)
app.UseHttpLogging();
// 2. Exception handler next, so it wraps (and can catch errors from) everything after it.
app.UseExceptionHandler();
// 3. Turns empty error responses (e.g. 404 for an unknown URL, 405) into ProblemDetails JSON too.
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    // Exposes the OpenAPI JSON document...
    app.MapOpenApi();
    // ...and Scalar renders it as an interactive API explorer at /scalar.
    // Development-only: we don't want to publish our API surface in production.
    app.MapScalarApiReference();
}

app.UseHttpsRedirection();

// 4. CORS before auth: browser "preflight" OPTIONS requests carry no credentials and
//    must be answered before authentication/authorization would reject them.
app.UseCors(FrontendCorsPolicy);

app.UseAuthorization();

app.MapControllers();

// Plain-text "Healthy" / "Unhealthy" response; HTTP 200 when healthy, 503 otherwise.
app.MapHealthChecks("/health");

await app.RunAsync();
