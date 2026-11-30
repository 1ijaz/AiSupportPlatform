# Development Handoff

_Read this first when starting a fresh Claude Code session._

**Last updated:** 2026-11-30 · **Last completed chunk:** 1.2 · **Next chunk:** 1.3 (awaiting approval)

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
Git: Chunk 1.1 committed (`b12e3e3`); Chunk 1.2 changes are uncommitted until the user approves a commit.

| Path | Purpose |
|---|---|
| `backend/AiSupport.slnx` | Solution (.NET 10 slnx format) |
| `backend/src/AiSupport.Api/Program.cs` | DI registration + middleware pipeline; OpenAPI, Scalar, health checks |
| `backend/src/AiSupport.Api/Features/Diagnostics/SystemController.cs` | `GET /api/system/info`; reference pattern for feature controllers + DTO records |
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

## Environment facts (verified 2026-11-30)
- .NET SDK 10.0.401 (+ 9.0.305); target **net10.0**. `dotnet-ef` 10.0.9 installed globally.
- Node v24.13.1, npm 11.10.0 (we use npm).
- PostgreSQL **18** running as Windows service `postgresql-x64-18`. `psql` is not on PATH: use `"C:\Program Files\PostgreSQL\18\bin\psql.exe"`.
- Docker 27.5.1 + Compose v2.32 (WSL2). Used for Qdrant only.
- Ollama: **not installed**.
- Hardware: i7-10510U 4C/8T, 32 GB RAM, Intel UHD iGPU only (CPU inference).

## Exact next task: Chunk 1.3 (configuration & cross-cutting concerns)
1. Global exception handling: `IExceptionHandler` + `AddProblemDetails()` so every error is ProblemDetails JSON
   (frontend `httpClient` already parses `title`/`detail`).
2. Configuration: strongly-typed options pattern (`IOptions<T>`) with a sample section; appsettings layering
   (appsettings.json → appsettings.Development.json → user-secrets → env vars); init `dotnet user-secrets`.
3. Logging: tune log levels in appsettings; request logging (`UseHttpLogging` or minimal custom), no secrets logged.
4. CORS policy for the frontend origin (configured, not hardcoded) for non-proxy scenarios.
5. Verify: throw a test exception → ProblemDetails; build; frontend still works. Update docs.

## Known issues / watch-outs
- `/health` is mapped with `MapHealthChecks`, so it doesn't appear in the OpenAPI doc (expected).
- Low space on C:. Set `OLLAMA_MODELS` env var to a D: folder **before** pulling models (Chunk 4.1).
- Verify current stable versions of OllamaSharp, Microsoft.Extensions.AI, Qdrant.Client, Hangfire.PostgreSql,
  and Microsoft Agent Framework when each is introduced.
