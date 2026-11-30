# AI Customer Support Platform (Learning Project)

A lightweight, multi-tenant platform where businesses create AI customer-support assistants,
upload their own knowledge base (PDF/TXT/DOCX), and let customers chat with an assistant that
answers **from that business's documents** (RAG), running fully locally with no paid APIs.

> **Purpose:** learning AI engineering through a real ASP.NET Core + React implementation.
> Development happens in small, approved chunks. See [docs/PROJECT-ROADMAP.md](docs/PROJECT-ROADMAP.md).

## Technology Stack

| Layer | Technology |
|---|---|
| Frontend | React 19 + TypeScript 7 (Vite 8), React Router 8 |
| Backend | ASP.NET Core Web API (.NET 10) |
| AI model runtime | Ollama (local, CPU) |
| AI abstraction | Microsoft.Extensions.AI (`IChatClient`, `IEmbeddingGenerator`) via OllamaSharp |
| AI agents | Microsoft Agent Framework (Phase 10) |
| Main database | PostgreSQL 18 (native Windows install) + EF Core |
| Vector database | Qdrant (Docker container) |
| Auth | ASP.NET Core Identity + JWT |
| Background jobs | Hangfire (PostgreSQL storage) |

## Repository Layout (target)

```
AiSupportPlatform/
├── backend/          # ASP.NET Core solution (created in Phase 1)
├── frontend/         # React + Vite app (created in Phase 1)
├── docker-compose.yml# Qdrant only (Phase 1/6)
└── docs/             # Roadmap, architecture, learning notes, handoff
```

## Prerequisites

| Tool | Status on dev machine |
|---|---|
| .NET SDK 10 | ✅ 10.0.401 (9.0.305 also present) |
| Node.js / npm | ✅ v24.13.1 / 11.10.0 |
| dotnet-ef | ✅ 10.0.9 (global tool) |
| PostgreSQL | ✅ 18 running as a Windows service (`psql` not on PATH) |
| Docker Desktop | ✅ 27.5.1 + Compose v2 (needed for Qdrant) |
| Ollama | ❌ Not installed yet (Phase 4.1) |

## Installation & Running

### Local infrastructure (one-time setup)

1. **PostgreSQL 18** (native Windows service, port **5435**). Create the app database, its login role,
   and store the connection string in user-secrets. The script asks for your `postgres` admin password:
   ```powershell
   powershell -ExecutionPolicy Bypass -File infra\postgres\setup-database.ps1
   ```
   It's safe to re-run (it rotates the app password and updates the secret). The API refuses to start
   without `ConnectionStrings:Default`.
2. **Qdrant** (vector DB) via Docker Desktop:
   ```powershell
   docker compose up -d      # dashboard: http://localhost:6333/dashboard
   ```
3. **Database schema** (EF Core migrations; re-run after pulling new migrations):
   ```powershell
   cd backend\src\AiSupport.Api
   dotnet ef database update
   ```
   Add a migration after changing entities: `dotnet ef migrations add <Name> --output-dir Data/Migrations`.
   Preview its SQL: `dotnet ef migrations script`.

### Backend API

```powershell
cd D:\Projects\AiSupportPlatform\backend
dotnet build
dotnet run --project src/AiSupport.Api --launch-profile http
```

| URL | What it is |
|---|---|
| http://localhost:5080/health | Readiness: JSON status of PostgreSQL + Qdrant (200 / 503) |
| http://localhost:5080/health/live | Liveness: is the process up? (no dependency checks) |
| http://localhost:5080/api/system/info | Sample JSON endpoint |
| http://localhost:5080/scalar | Interactive API explorer (Development only) |
| http://localhost:5080/openapi/v1.json | OpenAPI document |

HTTPS profile: `--launch-profile https` → https://localhost:7080.

**Configuration:** settings load in this order (later wins): `appsettings.json` → `appsettings.Development.json`
→ user-secrets → environment variables (`Section__Key`, e.g. `Cors__AllowedOrigins__0`).
Secrets (DB password, JWT key) go in user-secrets locally, never in appsettings:

```powershell
cd backend/src/AiSupport.Api
dotnet user-secrets set "Some:Key" "value"
dotnet user-secrets list
```

**Errors** are always returned as ProblemDetails JSON (`title`, `detail`, `status`, `traceId`).
`GET /api/system/throw` (Development only) demonstrates this.
You can also send requests from `backend/src/AiSupport.Api/AiSupport.Api.http` in VS / VS Code (REST Client).

### Frontend (React + Vite)

First time only: `cd frontend` then `npm install`.

```powershell
cd D:\Projects\AiSupportPlatform\frontend
npm run dev      # http://localhost:5173 (start the backend first)
npm run build    # type-check + production build
npm run lint     # oxlint
```

In development, Vite proxies `/api/*` and `/health` to the backend at `http://localhost:5080`,
so the frontend uses relative URLs and needs no CORS setup.

_AI (Ollama) setup instructions will be added in Phase 4._
