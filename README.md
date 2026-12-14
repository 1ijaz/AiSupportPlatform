# AI Customer Support Platform (Learning Project)

A lightweight, multi-tenant platform where businesses create AI customer-support assistants,
upload their own knowledge base (PDF/TXT/DOCX), and let customers chat with an assistant that
answers **from that business's documents** (RAG), running fully locally with no paid APIs.

> **Purpose:** learning AI engineering through a real ASP.NET Core + React implementation.
> Built in small, approved chunks: all 13 phases of [docs/PROJECT-ROADMAP.md](docs/PROJECT-ROADMAP.md) are complete.

## What it does

- **Businesses** register, create assistants (name, welcome message, instructions) and test them in a playground.
- **Knowledge base:** upload TXT/PDF/DOCX; a background job extracts, chunks and embeds the text into Qdrant.
- **Customer chat** on a public link: answers grounded in the business's documents (RAG) with numbered citations,
  streamed token by token; "I don't have that information" when the documents don't say.
- **Tools:** the assistant looks up products and orders (order number + email), creates support tickets and requests
  refunds, which wait for a person's approval before the paused agent resumes (Microsoft Agent Framework).
- **Live web search (Phase 13):** an assistant can be allowed to search chosen websites (e.g. samsung.com, dell.com)
  through a self-hosted SearXNG, read the pages safely and answer with current prices/specs and links.
- **Conversations, tickets and approvals** pages for the team, and a **dashboard** with the period's activity.
- **Multi-tenant and secured:** every business sees only its own data (enforced in the database layer and tested
  route by route); see [docs/SECURITY.md](docs/SECURITY.md).
- **Fully local:** Ollama runs the models on the CPU; no paid APIs.

## Technology Stack

| Layer | Technology |
|---|---|
| Frontend | React 19 + TypeScript 7 (Vite 8), React Router 8 |
| Backend | ASP.NET Core Web API (.NET 10) |
| AI model runtime | Ollama (local, CPU) |
| AI abstraction | Microsoft.Extensions.AI (`IChatClient`, `IEmbeddingGenerator`) via OllamaSharp |
| AI agents | Microsoft Agent Framework 1.28 (`ChatClientAgent`, Phase 10) |
| Main database | PostgreSQL 18 (native Windows install) + EF Core |
| Vector database | Qdrant (Docker container) |
| Web search (Phase 13) | SearXNG metasearch (Docker container), AngleSharp for reading pages |
| Auth | ASP.NET Core Identity + JWT |
| Background jobs | Hangfire (PostgreSQL storage) |

## Repository Layout

```
AiSupportPlatform/
├── backend/
│   ├── src/AiSupport.Api/     # ASP.NET Core Web API
│   └── tests/                 # AiSupport.UnitTests + AiSupport.IntegrationTests (xUnit v3)
├── frontend/                  # React + Vite app
├── infra/postgres/            # one-time database setup script
├── scripts/dev.ps1            # one-command dev startup (checks everything, starts API + frontend)
├── samples/                   # sample knowledge base (a fictional shoe shop) + evaluation questions
├── tools/                     # RAG evaluation, model benchmark, sample-document generator
├── docker-compose.yml         # Qdrant only
└── docs/                      # Roadmap, architecture, security, learning notes, handoff
```

## Prerequisites

| Tool | Status on dev machine |
|---|---|
| .NET SDK 10 | ✅ 10.0.401 (9.0.305 also present) |
| Node.js / npm | ✅ v24.13.1 / 11.10.0 |
| dotnet-ef | ✅ 10.0.9 (global tool) |
| PostgreSQL | ✅ 18 running as a Windows service (`psql` not on PATH) |
| Docker Desktop | ✅ 27.5.1 + Compose v2 (needed for Qdrant and SearXNG) |
| Ollama | ✅ 0.40.19, installed to `D:\Ollama\app`, models in `D:\Ollama\models` (CPU inference) |

## Quick start

> **New here?** [docs/RUNNING.md](docs/RUNNING.md) is the step-by-step guide: prerequisites, one-time setup, starting
> the app, a guided tour of every feature, tests and troubleshooting.

After the one-time setup below, one command checks PostgreSQL, Docker/Qdrant, Ollama (and its two models) and the
user-secrets, starts Qdrant and Ollama if they're down, then opens the API and the frontend in their own windows:

```powershell
cd D:\Projects\AiSupportPlatform
powershell -ExecutionPolicy Bypass -File scripts\dev.ps1             # then open http://localhost:5173
powershell -ExecutionPolicy Bypass -File scripts\dev.ps1 -CheckOnly  # only check; start nothing
powershell -ExecutionPolicy Bypass -File scripts\dev.ps1 -Migrate    # apply new EF Core migrations first
```

`-NoFrontend` starts only the API, `-NoBrowser` skips opening the browser. Anything already running is left alone.
Stop the API or frontend by closing its window; `docker compose stop` stops Qdrant. Secret values are never printed.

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
   docker compose up -d      # Qdrant (dashboard: http://localhost:6333/dashboard) + SearXNG web search (http://localhost:8888)
   ```
3. **Database schema** (EF Core migrations; re-run after pulling new migrations):
   ```powershell
   cd backend\src\AiSupport.Api
   dotnet ef database update
   ```
   Add a migration after changing entities: `dotnet ef migrations add <Name> --output-dir Data/Migrations`.
   Preview its SQL: `dotnet ef migrations script`.
4. **JWT signing key** (random 64 bytes in user-secrets; the API refuses to start without one):
   ```powershell
   cd backend\src\AiSupport.Api
   $b = New-Object byte[] 64; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
   dotnet user-secrets set "Jwt:SigningKey" ([Convert]::ToBase64String($b))
   ```
   Changing the key signs everyone out (old tokens no longer verify).
5. **Ollama** (local AI runtime). C: is nearly full, so both the program and the models live on D:.
   **Set `OLLAMA_MODELS` before pulling any model**, otherwise models go to `C:\Users\<you>\.ollama`:
   ```powershell
   [Environment]::SetEnvironmentVariable('OLLAMA_MODELS', 'D:\Ollama\models', 'User')
   # Install (Inno Setup installer from github.com/ollama/ollama/releases) into D:
   .\OllamaSetup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR=D:\Ollama\app
   # Quit and restart "Ollama" from the tray if it was already running, so it sees OLLAMA_MODELS.
   ollama pull qwen3.5:2b-q4_K_M        # the default chat model (Ai:ChatModel in appsettings.json)
   ollama pull nomic-embed-text         # the embedding model, 274 MB (Ai:EmbeddingModel)
   ollama run qwen3.5:2b-q4_K_M "Say hello in one sentence."
   ```
   Check: http://localhost:11434/api/version answers, and `/health` shows `ollama: Healthy` (it names any model that
   still needs pulling).
   Ollama's log (`%LOCALAPPDATA%\Ollama\server.log`) prints the `OLLAMA_MODELS` path it uses.
   Compare models on this machine: `node tools/benchmark-models.mjs <model> <model>` (speed + answer quality).

### Sample knowledge base and RAG evaluation

`samples/knowledge-base/` holds the documents of a fictional shoe shop ("Stride Shoes") as TXT, PDF and DOCX, plus
`eval-questions.json` (27 answerable and 5 unanswerable customer questions). Upload them to an assistant to try the knowledge
base, or measure retrieval against the running app (API + Ollama + Qdrant):

```powershell
node tools/make-sample-docs.mjs            # regenerate the PDF/DOCX/TXT files from samples/knowledge-base/source
node tools/evaluate-rag.mjs retrieval      # signs up eval-<time>@example.com, uploads the samples, reports hit@k, MRR, scores
node tools/evaluate-rag.mjs answers        # real chat model: correct answers, refusals, citations, speed (~15 min)
node tools/evaluate-rag.mjs attack         # adds a document with hidden instructions (prompt injection) and checks behaviour
```
See `samples/README.md`.

### Backend API

```powershell
cd D:\Projects\AiSupportPlatform\backend
dotnet build
dotnet run --project src/AiSupport.Api --launch-profile http
```

| URL | What it is |
|---|---|
| http://localhost:5080/health | Readiness: JSON status of PostgreSQL, Qdrant, Ollama (200 Healthy/Degraded, 503 Unhealthy) |
| http://localhost:5080/health/live | Liveness: is the process up? (no dependency checks) |
| http://localhost:5080/api/system/info | Sample JSON endpoint |
| http://localhost:5080/scalar | Interactive API explorer (Development only) |
| http://localhost:5080/hangfire | Background jobs dashboard (Development only, local requests only) |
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

**Authentication:** every endpoint requires `Authorization: Bearer <token>` unless marked public
(health, system info, register, login). Get a token from `POST /api/auth/register` or `POST /api/auth/login`;
`GET /api/auth/me` returns the current user and business. In Scalar, paste the token into the Bearer auth box.
Auth endpoints are rate limited (10 requests/minute per IP); 5 wrong passwords lock an account for 15 minutes.

**Embeddings demo:** `POST /api/diagnostics/similarity` (signed in) with `{"query": "...", "texts": ["...", "..."]}`
returns each text's cosine similarity to the query, ranked, using the real embedding model. Good for building intuition:
"Can I send my shoes back?" scores ~0.73 against "Unworn shoes can be returned within 30 days" but ~0.36 against
"The capital of France is Paris".

**Errors** are always returned as ProblemDetails JSON (`title`, `detail`, `status`, `traceId`).
`GET /api/system/throw` (Development only) demonstrates this.
You can also send requests from `backend/src/AiSupport.Api/AiSupport.Api.http` in VS / VS Code (REST Client).

### Security

See [docs/SECURITY.md](docs/SECURITY.md): the threat model, every protection and the test that guards it (tenant
isolation, endpoint inventory, prompt injection, uploads, rate limits, CORS, security headers), known risks and a
deployment checklist.

### Backend tests

```powershell
cd D:\Projects\AiSupportPlatform\backend
dotnet test                                          # everything
dotnet test --project tests/AiSupport.UnitTests       # fast: no Docker, no database (about 5 s)
dotnet test --project tests/AiSupport.IntegrationTests
```

Integration tests need **Docker Desktop running**: they start a throwaway `postgres:18` container (Testcontainers),
so they never touch your dev database.

The `Security/` integration tests guard the two most important rules automatically: an **endpoint inventory** reads
every route from ASP.NET Core's routing and fails if an endpoint is anonymous without being on a reviewed allowlist (or
answers anything but 401 without a token), and a **cross-tenant test** has a second business try every id-based route
with the first business's ids (each must be a 404, with nothing changed).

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

Open http://localhost:5173: you're sent to **Sign in**; use **Register** to create a business account.
The token is kept in localStorage (see LEARNING-NOTES, Chunk 2.5, for the trade-off) and you're signed out
automatically when it expires or the API rejects it.

**Test an assistant with real AI:** Assistants → open one → **Test in playground**. Replies stream in token by token;
**Stop** cancels generation. Needs Ollama running with the configured model (`Ai:ChatModel`); otherwise the chat shows
"AI service unavailable" and `/health` reports `ollama: Degraded`. On this CPU expect a first reply after ~4–7 s (the first
request after a while also loads the model, ~45 s the very first time).

**Knowledge base:** Assistants → open one → **Knowledge base**. Upload `.txt`, `.pdf` or `.docx` files (≤ 10 MB each).
In the background (Hangfire, inside the API process) each document's text is extracted, split into chunks (~1,200 characters),
embedded with `nomic-embed-text` and stored in Qdrant (collection `document_chunks`, created automatically); the list shows
Queued → Processing → Ready (with character and chunk counts) / Failed (with the reason and a Retry button). A 5,000-character
document takes ~10 s on this CPU. Once a document is Ready, **Test search** finds the chunks closest in *meaning* to a question
(`POST /api/assistants/{id}/knowledge/search`), with similarity scores. Deleting a document or assistant also deletes its vectors. Uploaded files are stored under `Storage:RootPath`
(Development: `D:\Projects\AiSupportPlatform\.data\uploads`, git-ignored). Background jobs can be inspected at
http://localhost:5080/hangfire (Development, local requests only). Scanned PDFs (images only) aren't supported (no OCR).

**Customer chat:** an ACTIVE assistant's editor shows **Open customer chat**: the page `/chat/<publicKey>` that anyone can
use without signing in (rate limited to 10 messages a minute per IP). Answers come from the knowledge base and show the files
they cited. Conversations are **stored** on the server: the browser remembers its conversation (id + a secret token, in
localStorage), so reloading the page shows it again and continues it; **New conversation** starts afresh.
The business reads them under **Conversations** (filter by assistant, status or text; open one to see the transcript, how
each answer ended and the excerpts it used with scores; Mark resolved / Escalate / Reopen / Delete), backed by `/api/conversations` (list with `assistantId`, `status`, `q`, `page`, `pageSize` filters;
transcript; `PUT /api/conversations/{id}/status` Open / Resolved / Escalated; `DELETE`).

**Store data & tools (Phase 9):** **Store data** holds live data the assistant looks up with *tools* while it chats
(function calling): products with prices and availability, and orders. **Load sample data** adds a small catalog matching
the sample knowledge base plus six orders. Then ask the playground or the customer chat "How much are the Trail Runner 2
shoes?" or "Where is my order SS-10421? My email is alex.morgan@example.com". Customers see availability (in stock / low
stock / out of stock), never the exact stock count. An order is shown only when BOTH its number and email match (the same
answer otherwise, so nobody learns which was wrong); after 3 failed attempts a conversation is locked out of order lookups.
Every tool call is recorded in an audit table (`tool_calls`, emails masked).

**Tickets (Phase 9):** switch on **Can create support tickets** for an assistant and it can hand a problem to your team:
it collects the customer's name, email and problem, creates a ticket (reference like `T-7K3QX9`, one per conversation) and
marks the conversation **Escalated**. The **Tickets** page lists them (status filter, Open / In progress / Closed, link to
the conversation, reply by email). Tickets from the playground are marked "Test".
While a tool runs, the chat shows what's happening ("Checking the order…"); the playground lists the tools used, and each
conversation page shows the **Assistant activity**: every tool call (masked arguments, outcome, duration) and its ticket.

**Agent (Phase 10):** chats run as a Microsoft Agent Framework agent. It can take several steps in one answer (check an
order, then open a ticket) and remembers what the system verified earlier in the same conversation (a verified order can
be checked again without the email; an existing ticket isn't duplicated).

**Refund approvals (human in the loop, 10.3):** with "Can request refunds" on, the assistant can request a refund for a
delivered order. The agent then PAUSES: the request is checked against the rules (verified customer, delivered, within 30
days, one per order), saved with the agent's state, and shown on the **Approvals** page. When someone approves or rejects
it, a background job resumes the agent: it carries the decision out (the order becomes Refunded) and answers the customer
in their open chat, which updates by itself.

**Analytics (Phase 11):** `GET /api/analytics/overview?days=7|30|90&utcOffsetMinutes=…` returns the dashboard figures in
one request: conversations and AI replies (with the previous period for comparison), active conversations (last 24 h),
answer outcomes, a day-by-day trend in the caller's local days, activity per assistant, tool usage, knowledge-base state
and what needs a person (escalations, open tickets, pending refunds). All counted in SQL, per business.
The **dashboard** on the home page shows them: a period filter (last 7/30/90 days, in the URL), key-figure tiles with
the change against the previous period, a "needs attention" row linking to the work, a day-by-day activity chart
(hover or arrow keys for each day, or a table view), how replies ended, conversations per assistant, tool usage and the
knowledge base. Charts are hand-made SVG/CSS (no chart library), in light and dark mode.

## Documentation

| Document | What's in it |
|---|---|
| [docs/RUNNING.md](docs/RUNNING.md) | How to install, set up, start and try the application; troubleshooting |
| [docs/PROJECT-ROADMAP.md](docs/PROJECT-ROADMAP.md) | The 13 phases and every chunk, with the log of what each commit did |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | How the backend and frontend are organised, the data model, AI pipeline, design decisions |
| [docs/SECURITY.md](docs/SECURITY.md) | Threat model, protections and their tests, accepted risks, deployment checklist |
| [docs/LEARNING-NOTES.md](docs/LEARNING-NOTES.md) | What each chunk teaches (AI engineering, ASP.NET Core, React) and interview notes |
| [docs/DEVELOPMENT-HANDOFF.md](docs/DEVELOPMENT-HANDOFF.md) | Detailed state for whoever continues: files, tests, verification, known issues |
| [samples/README.md](samples/README.md) | The sample knowledge base and the RAG evaluation |
