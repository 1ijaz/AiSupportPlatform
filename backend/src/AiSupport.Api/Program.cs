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

if (app.Environment.IsDevelopment())
{
    // Exposes the OpenAPI JSON document...
    app.MapOpenApi();
    // ...and Scalar renders it as an interactive API explorer at /scalar.
    // Development-only: we don't want to publish our API surface in production.
    app.MapScalarApiReference();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

// Plain-text "Healthy" / "Unhealthy" response; HTTP 200 when healthy, 503 otherwise.
app.MapHealthChecks("/health");

app.Run();
