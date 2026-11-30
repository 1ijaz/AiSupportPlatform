# Development Handoff

_Read this first when starting a fresh Claude Code session._

**Last updated:** 2026-11-30 · **Last completed chunk:** 2.1 · **Next chunk:** 2.2 (awaiting approval)

> Start Claude Code **from `D:\Projects\AiSupportPlatform`**, so session history is stored with this project.

## Project location
`D:\Projects\AiSupportPlatform` (on D: because C: has only ~10 GB free). Git repo initialised on branch `main`.

## Working agreement
- Learning-first: explain concepts, add meaningful *why* comments, no filler comments.
- One chunk at a time; **wait for approval** before the next chunk.
- At the end of each chunk, update: README.md, docs/PROJECT-ROADMAP.md, docs/LEARNING-NOTES.md, this file.
- Don't regenerate working files; preserve existing functionality.
- Commit only when the user asks.

## Current implementation status
Backend and React frontend run and talk to each other. PostgreSQL (`aisupport` DB) and Qdrant are reachable and
reported by `/health`. EF Core is set up with one entity (`Business`) and migration `InitialCreate` applied.
No auth or AI yet.
Git: 1.1 `b12e3e3`, 1.2 `8a348e3`, 1.3 `5a61e79`, 1.4 `f494991`; Chunk 2.1 uncommitted until the user approves a commit.

| Path | Purpose |
|---|---|
| `backend/AiSupport.slnx` | Solution (.NET 10 slnx format) |
| `backend/src/AiSupport.Api/Program.cs` | DI + pipeline. Order: HttpLogging → ExceptionHandler → StatusCodePages → (dev) OpenAPI/Scalar → HttpsRedirection → CORS → Authorization → controllers/health |
| `backend/src/AiSupport.Api/Common/Errors/GlobalExceptionHandler.cs` | Unhandled exceptions → ProblemDetails 500 (message only in Dev); client cancel → 499 |
| `backend/src/AiSupport.Api/Common/Configuration/CorsSettings.cs` | Options-pattern example; origins validated on start; CORS policy "Frontend" built from it |
| `backend/src/AiSupport.Api/appsettings*.json` | Log levels; `Cors:AllowedOrigins` (Dev: `http://localhost:5173`); `Qdrant` host/ports |
| `backend/src/AiSupport.Api/Common/Configuration/QdrantSettings.cs` | Qdrant host, REST 6333, gRPC 6334, optional ApiKey (validated on start) |
| `backend/src/AiSupport.Api/Common/Health/*` | `PostgresHealthCheck` (SELECT 1, 5 s timeout), `QdrantHealthCheck` (GET /readyz via named HttpClient), `HealthResponseWriter` (JSON) |
| `infra/postgres/create-database.sql`, `setup-database.ps1` | Role `aisupport_app` + DB `aisupport`; random password → user-secrets `ConnectionStrings:Default` |
| `docker-compose.yml` | Qdrant `v1.20.2` only, named volume `qdrant_data` |
| `backend/src/AiSupport.Api/Domain/Business.cs` | Tenant entity: Guid v7 `Id`, `Name` (≤200), `CreatedAtUtc` (DateTimeOffset); private setters |
| `backend/src/AiSupport.Api/Data/AppDbContext.cs` | `DbSet<Business>`; `ApplyConfigurationsFromAssembly` |
| `backend/src/AiSupport.Api/Data/Configurations/` | Fluent mappings (`BusinessConfiguration`) |
| `backend/src/AiSupport.Api/Data/Migrations/` | `InitialCreate` → table `businesses` (snake_case) |
| `backend/src/AiSupport.Api/Features/Diagnostics/SystemController.cs` | `GET /api/system/info`; `GET /api/system/throw` (Dev-only test of error handling) |
| `backend/src/AiSupport.Api/AiSupport.Api.http` | Ready-made HTTP requests |
| `backend/src/AiSupport.Api/Properties/launchSettings.json` | Ports: http **5080**, https **7080** |
| `.gitignore` (dotnet template, includes node_modules), `.editorconfig` | Repo hygiene |
| `frontend/vite.config.ts` | Dev server 5173; proxies `/api`, `/health` → 5080 |
| `frontend/src/api/httpClient.ts` | Only place calling `fetch`; `ApiError`, ProblemDetails parsing, 502 → "backend not running" |
| `frontend/src/api/systemApi.ts` | Typed API module pattern (mirror backend DTOs) |
| `frontend/src/routes.tsx`, `main.tsx` | `createBrowserRouter` route table; `RouterProvider` from `react-router/dom` |
| `frontend/src/components/Layout.tsx`, `StatusMessage.tsx` | App shell; shared Spinner / ErrorMessage |
| `frontend/src/pages/HomePage.tsx` | Calls `/api/system/info`; loading/error/success union + AbortController pattern |
| `docs/*` | Architecture, roadmap, learning notes, this handoff |

Backend packages: `Microsoft.AspNetCore.OpenApi` 10.0.12, `Scalar.AspNetCore` 3.4.0, `Npgsql` 10.0.4,
`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 (→ EF Core 10.0.15), `Microsoft.EntityFrameworkCore.Design` 10.0.15,
`EFCore.NamingConventions` 10.0.1. Global tool `dotnet-ef` 10.0.15.
AddDbContext: `UseNpgsql` + `EnableRetryOnFailure(3)` + `UseSnakeCaseNamingConvention`; detailed errors and
sensitive data logging in Development only (it logs a warning about this at startup, which is expected).
Frontend: React 19.3, React Router 8.5, Vite 8.4, TypeScript 7.0 (native tsc), oxlint (no ESLint).

Verified: backend build 0 warnings; `/health`, `/api/system/info`, `/openapi/v1.json`, `/scalar` → 200.
Frontend `npm run build` and `npm run lint` clean; via proxy `/api/system/info` → 200; with API stopped → 502.
1.3 verified: `/api/system/throw` → 500 ProblemDetails (+traceId) and logged as 500; unknown URL → 404 ProblemDetails;
CORS preflight allowed for 5173, allowed for a user-secrets-added origin, refused for other origins;
invalid origin via env var → startup fails with `OptionsValidationException`.
User-secrets: `ConnectionStrings:Default` (set by the setup script). Never print its value.
1.4 verified: `/health` → 200 with postgres + qdrant Healthy; `/health/live` → 200; missing connection string → startup
fails with a message; wrong DB password → `/health` 503 (28P01).

## Environment facts (verified 2026-11-30)
- .NET SDK 10.0.401 (+ 9.0.305); target **net10.0**. `dotnet-ef` 10.0.15 installed globally (updated from 10.0.9 in 2.1).
- Node v24.13.1, npm 11.10.0 (we use npm).
- PostgreSQL **18** running as Windows service `postgresql-x64-18` on port **5435** (PG16/17 also installed).
  `psql` is not on PATH: use `"C:\Program Files\PostgreSQL\18\bin\psql.exe"`. `postgres` password was reset on
  2026-11-30 (user knows it); `pg_hba.conf` is all `scram-sha-256` (backups `.orig`, `.bak` next to it).
- Docker 27.5.1 + Compose v2.32 (WSL2). Used for Qdrant only.
- Ollama: **not installed**.
- Hardware: i7-10510U 4C/8T, 32 GB RAM, Intel UHD iGPU only (CPU inference).

2.1 verified: build 0 warnings; migration SQL reviewed; `database update` applied; `\d businesses` in psql as
`aisupport_app` shows uuid PK, varchar(200), timestamptz; `__EFMigrationsHistory` has `InitialCreate`;
revert (`database update 0`) and re-apply both work; API starts and `/health` → 200.

## Exact next task: Chunk 2.2 (ASP.NET Core Identity)
1. Add `Microsoft.AspNetCore.Identity.EntityFrameworkCore` (match EF Core 10.0.15).
2. `Domain/AppUser : IdentityUser<Guid>` with required `BusinessId` (FK → businesses, restrict delete) + navigation.
3. `AppDbContext : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>`; call `base.OnModelCreating` FIRST.
4. `AddIdentityCore<AppUser>()` + roles + `AddEntityFrameworkStores<AppDbContext>()`; password/lockout options; no cookies (JWT comes in 2.3).
5. Migration `AddIdentity`; review the SQL (snake_case Identity tables), apply, verify. Explain password hashing,
   security stamp, normalized email/username. Update docs.

## Known issues / watch-outs
- `/health` is mapped with `MapHealthChecks`, so it doesn't appear in the OpenAPI doc (expected).
- Low space on C:. Set `OLLAMA_MODELS` env var to a D: folder **before** pulling models (Chunk 4.1).
- Verify current stable versions of OllamaSharp, Microsoft.Extensions.AI, Qdrant.Client, Hangfire.PostgreSql,
  and Microsoft Agent Framework when each is introduced.
