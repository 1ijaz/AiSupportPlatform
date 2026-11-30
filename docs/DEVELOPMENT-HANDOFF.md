# Development Handoff

_Read this first when starting a fresh Claude Code session._

**Last updated:** 2026-11-30 · **Last completed chunk:** 1.1 · **Next chunk:** 1.2 (awaiting approval)

## Project location
`D:\Projects\AiSupportPlatform` (on D: because C: has only ~10 GB free). Git repo initialised on branch `main`.

## Working agreement
- Learning-first: explain concepts, add meaningful *why* comments, no filler comments.
- One chunk at a time; **wait for approval** before the next chunk.
- At the end of each chunk, update: README.md, docs/PROJECT-ROADMAP.md, docs/LEARNING-NOTES.md, this file.
- Don't regenerate working files; preserve existing functionality.
- Commit only when the user asks.

## Current implementation status
Backend skeleton runs. No frontend, database, auth, or AI yet.

| Path | Purpose |
|---|---|
| `backend/AiSupport.slnx` | Solution (.NET 10 slnx format) |
| `backend/src/AiSupport.Api/Program.cs` | DI registration + middleware pipeline; OpenAPI, Scalar, health checks |
| `backend/src/AiSupport.Api/Features/Diagnostics/SystemController.cs` | `GET /api/system/info`; reference pattern for feature controllers + DTO records |
| `backend/src/AiSupport.Api/AiSupport.Api.http` | Ready-made HTTP requests |
| `backend/src/AiSupport.Api/Properties/launchSettings.json` | Ports: http **5080**, https **7080** |
| `.gitignore` (dotnet template, includes node_modules), `.editorconfig` | Repo hygiene |
| `docs/*` | Architecture, roadmap, learning notes, this handoff |

Packages: `Microsoft.AspNetCore.OpenApi` 10.0.12, `Scalar.AspNetCore` 3.4.0.

Verified: build has 0 warnings; `/health` → 200 Healthy; `/api/system/info` → JSON; `/openapi/v1.json` and `/scalar` → 200.

## Environment facts (verified 2026-11-30)
- .NET SDK 10.0.401 (+ 9.0.305); target **net10.0**. `dotnet-ef` 10.0.9 installed globally.
- Node v24.13.1, npm 11.10.0 (we use npm).
- PostgreSQL **18** running as Windows service `postgresql-x64-18`. `psql` is not on PATH: use `"C:\Program Files\PostgreSQL\18\bin\psql.exe"`.
- Docker 27.5.1 + Compose v2.32 (WSL2). Used for Qdrant only.
- Ollama: **not installed**.
- Hardware: i7-10510U 4C/8T, 32 GB RAM, Intel UHD iGPU only (CPU inference).

## Exact next task: Chunk 1.2
1. Create `frontend/` with Vite React + TypeScript template (npm).
2. Add React Router; basic `Layout` + Home page; folder structure per docs/ARCHITECTURE.md §3.
3. Create `src/api/` client layer (typed fetch wrapper, error handling).
4. Configure Vite dev proxy `/api` and `/health` → `http://localhost:5080` (avoids CORS in dev).
5. Home page calls `/api/system/info` and shows the result with loading/error states.
6. Verify `npm run build` and lint pass; explain SPA ↔ API communication & the dev proxy. Update docs.

## Known issues / watch-outs
- `/health` is mapped with `MapHealthChecks`, so it doesn't appear in the OpenAPI doc (expected).
- Low space on C:. Set `OLLAMA_MODELS` env var to a D: folder **before** pulling models (Chunk 4.1).
- Verify current stable versions of OllamaSharp, Microsoft.Extensions.AI, Qdrant.Client, Hangfire.PostgreSql,
  and Microsoft Agent Framework when each is introduced.
