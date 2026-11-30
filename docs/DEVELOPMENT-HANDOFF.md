# Development Handoff

_Read this first when starting a fresh Claude Code session._

**Last updated:** 2026-11-30 · **Last completed chunk:** 1.3 · **Next chunk:** 1.4 (awaiting approval)

## Project location
`D:\Projects\AiSupportPlatform` (on D: because C: has only ~10 GB free). Git repo initialised on branch `main`.

## Working agreement
- Learning-first: explain concepts, add meaningful *why* comments, no filler comments.
- One chunk at a time; **wait for approval** before the next chunk.
- At the end of each chunk, update: README.md, docs/PROJECT-ROADMAP.md, docs/LEARNING-NOTES.md, this file.
- Don't regenerate working files; preserve existing functionality.
- Commit only when the user asks.

## Current implementation status
Backend skeleton and React frontend run and talk to each other. No database, auth, or AI yet.
Git: 1.1 committed (`b12e3e3`), 1.2 committed (`8a348e3`); Chunk 1.3 uncommitted until the user approves a commit.

| Path | Purpose |
|---|---|
| `backend/AiSupport.slnx` | Solution (.NET 10 slnx format) |
| `backend/src/AiSupport.Api/Program.cs` | DI + pipeline. Order: HttpLogging → ExceptionHandler → StatusCodePages → (dev) OpenAPI/Scalar → HttpsRedirection → CORS → Authorization → controllers/health |
| `backend/src/AiSupport.Api/Common/Errors/GlobalExceptionHandler.cs` | Unhandled exceptions → ProblemDetails 500 (message only in Dev); client cancel → 499 |
| `backend/src/AiSupport.Api/Common/Configuration/CorsSettings.cs` | Options-pattern example; origins validated on start; CORS policy "Frontend" built from it |
| `backend/src/AiSupport.Api/appsettings*.json` | Log levels; `Cors:AllowedOrigins` (Dev: `http://localhost:5173`) |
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

Backend packages: `Microsoft.AspNetCore.OpenApi` 10.0.12, `Scalar.AspNetCore` 3.4.0.
Frontend: React 19.3, React Router 8.5, Vite 8.4, TypeScript 7.0 (native tsc), oxlint (no ESLint).

Verified: backend build 0 warnings; `/health`, `/api/system/info`, `/openapi/v1.json`, `/scalar` → 200.
Frontend `npm run build` and `npm run lint` clean; via proxy `/api/system/info` → 200; with API stopped → 502.
1.3 verified: `/api/system/throw` → 500 ProblemDetails (+traceId) and logged as 500; unknown URL → 404 ProblemDetails;
CORS preflight allowed for 5173, allowed for a user-secrets-added origin, refused for other origins;
invalid origin via env var → startup fails with `OptionsValidationException`.
User-secrets initialised (UserSecretsId in csproj); currently **no secrets stored**.

## Environment facts (verified 2026-11-30)
- .NET SDK 10.0.401 (+ 9.0.305); target **net10.0**. `dotnet-ef` 10.0.9 installed globally.
- Node v24.13.1, npm 11.10.0 (we use npm).
- PostgreSQL **18** running as Windows service `postgresql-x64-18`. `psql` is not on PATH: use `"C:\Program Files\PostgreSQL\18\bin\psql.exe"`.
- Docker 27.5.1 + Compose v2.32 (WSL2). Used for Qdrant only.
- Ollama: **not installed**.
- Hardware: i7-10510U 4C/8T, 32 GB RAM, Intel UHD iGPU only (CPU inference).

## Exact next task: Chunk 1.4 (local infrastructure)
1. PostgreSQL 18 (native service): create role `aisupport_app` + database `aisupport` via
   `"C:\Program Files\PostgreSQL\18\bin\psql.exe" -U postgres` (user enters the postgres password themselves).
2. Store the connection string in user-secrets (`ConnectionStrings:Default`), never in appsettings.
3. `docker-compose.yml` at repo root with **Qdrant only** (pin an image version), ports 6333 (REST/dashboard) and
   6334 (gRPC), data bind-mounted to `D:\Projects\AiSupportPlatform\.data\qdrant` (add `.data/` to .gitignore).
   Docker Desktop's `com.docker.service` was Stopped at Phase 0; start Docker Desktop first.
4. Verify: psql connects with the app role; Qdrant dashboard at http://localhost:6333/dashboard.
5. Optional: add health checks for PostgreSQL and Qdrant to `/health` (packages AspNetCore.HealthChecks.NpgSql / Qdrant, check versions).
   Explain: why two databases, what Qdrant is at a high level. Update docs.

## Known issues / watch-outs
- `/health` is mapped with `MapHealthChecks`, so it doesn't appear in the OpenAPI doc (expected).
- Low space on C:. Set `OLLAMA_MODELS` env var to a D: folder **before** pulling models (Chunk 4.1).
- Verify current stable versions of OllamaSharp, Microsoft.Extensions.AI, Qdrant.Client, Hangfire.PostgreSql,
  and Microsoft Agent Framework when each is introduced.
