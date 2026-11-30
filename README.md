# AI Customer Support Platform (Learning Project)

A lightweight, multi-tenant platform where businesses create AI customer-support assistants,
upload their own knowledge base (PDF/TXT/DOCX), and let customers chat with an assistant that
answers **from that business's documents** (RAG), running fully locally with no paid APIs.

> **Purpose:** learning AI engineering through a real ASP.NET Core + React implementation.
> Development happens in small, approved chunks. See [docs/PROJECT-ROADMAP.md](docs/PROJECT-ROADMAP.md).

## Technology Stack

| Layer | Technology |
|---|---|
| Frontend | React + TypeScript (Vite), React Router |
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

### Backend API

```powershell
cd D:\Projects\AiSupportPlatform\backend
dotnet build
dotnet run --project src/AiSupport.Api --launch-profile http
```

| URL | What it is |
|---|---|
| http://localhost:5080/health | Health check (`Healthy`) |
| http://localhost:5080/api/system/info | Sample JSON endpoint |
| http://localhost:5080/scalar | Interactive API explorer (Development only) |
| http://localhost:5080/openapi/v1.json | OpenAPI document |

HTTPS profile: `--launch-profile https` → https://localhost:7080.
You can also send requests from `backend/src/AiSupport.Api/AiSupport.Api.http` in VS / VS Code (REST Client).

_Frontend, database and AI setup instructions will be added as their chunks are completed._
