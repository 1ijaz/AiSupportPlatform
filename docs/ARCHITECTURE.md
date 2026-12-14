# Architecture

## 1. Big Picture

```
 ┌──────────────────────┐         ┌─────────────────────────────────────────────┐
 │ React (Vite, TS)     │  HTTPS  │ ASP.NET Core Web API (single process)       │
 │                      │ ──────► │                                             │
 │ • Admin app (JWT)    │  JSON / │  Controllers ─► Services ─► EF Core ─────────┼──► PostgreSQL
 │ • Customer chat page │  SSE    │                    │                        │    (users, businesses,
 │   (public, by key)   │ ◄────── │                    ├─► AI layer (M.E.AI) ───┼──► Ollama  (chat + embeddings)
 └──────────────────────┘ stream  │                    ├─► Vector store ────────┼──► Qdrant  (document vectors)
                                  │                    └─► Hangfire jobs ───────┼──► (doc processing, PG storage)
                                  └─────────────────────────────────────────────┘
```

One backend, one frontend, three local dependencies. No microservices, no Redis/Kafka.

## 2. Backend Structure

A **single Web API project** organised by feature, plus a test project. This is deliberately simple:
clean-architecture layering (Domain/Application/Infrastructure projects) adds ceremony that obscures
the AI concepts we're here to learn. Folders give us the same separation without four projects.

```
backend/
├── AiSupport.slnx
├── src/AiSupport.Api/
│   ├── Program.cs                 # DI registration, middleware pipeline
│   ├── Common/                    # ✅ Errors/, Configuration/ (Cors, Qdrant, Jwt), Health/, Auth/ (claim names), Tenancy/ (TenantContext + RunAs for jobs), OpenApi/, Storage/ (IFileStorage, LocalFileStorage), Security/ (headers middleware, rate-limit partitions)
│   ├── Data/                      # ✅ AppDbContext, ✅ Configurations/ (IEntityTypeConfiguration), ✅ Migrations/
│   ├── Domain/                    # entities with invariants: ✅ Business, AppUser, Assistant; Document, Conversation, ...
│   ├── Features/
│   │   ├── Diagnostics/           # system info (✅ 1.1); not "System", which would shadow .NET's System namespace
│   │   ├── Auth/                  # ✅ register/login/me, JWT issuing (AuthService, JwtTokenService)
│   │   ├── Businesses/            # ✅ GET/PUT /api/business (own business)
│   │   ├── Assistants/            # ✅ CRUD /api/assistants
│   │   ├── KnowledgeBase/         # ✅ upload + validation, Extraction/ (TXT/PDF/DOCX), Chunking/, Processing/ (Hangfire ingestion job), Search/ (semantic search)
│   │   ├── Chat/                  # ✅ playground (JSON + SSE), AssistantChatService (RAG), ChatStreaming (shared SSE)
│   │   ├── PublicChat/            # ✅ anonymous customer chat by public key (active only, rate-limited, customer-safe events)
│   │   ├── Conversations/
│   │   ├── Tools/                 # AI function-calling tools (Phase 9)
│   │   ├── Agents/                # ✅ Agent Framework: SupportAgentFactory (ChatClientAgent per request), ConversationMemory
│   │   ├── Refunds/               # ✅ human in the loop: RefundApprovalFlow (pause), RefundsController (approve/reject), RefundResumeJob
│   │   └── Analytics/             # ✅ AnalyticsService + GET /api/analytics/overview (dashboard figures, SQL aggregates)
│   └── AI/                        # ✅ AI plumbing, provider-agnostic: settings, error-translating IChatClient middleware, Ollama health check
│       ├── AiServiceRegistration.cs   # ✅ the ONLY place that creates the Ollama client
│       ├── Embeddings/            # ✅ ITextEmbedder (task prefixes, batching, size check), VectorMath (cosine similarity)
│       ├── Retrieval/             # ✅ IKnowledgeRetriever: question → top-k chunks above MinScore (Ai:Retrieval), shared by search and chat
│       ├── VectorStore/           # ✅ IVectorStore + QdrantVectorStore (tenant from ITenantContext), QdrantCollectionInitializer
│       └── Prompts/               # ✅ SystemPromptBuilder (identity, delimited business rules, numbered <sources> (untrusted), platform rules)
└── tests/
    ├── AiSupport.UnitTests/       # ✅ xUnit v3: entities, services with fakes (no Docker/DB)
    └── AiSupport.IntegrationTests/ # ✅ xUnit v3: WebApplicationFactory + Testcontainers postgres:18
```

Each feature folder holds its controller, DTOs, and service (`IXxxService` + implementation).
Repositories are **not** wrapped around EF Core (DbContext already is a unit of work/repository).

## 3. Frontend Structure

(Repository root, for orientation: `backend/`, `frontend/`, `infra/postgres/` one-time DB setup, `scripts/dev.ps1`
one-command dev startup, `samples/` + `tools/` for RAG evaluation, `docker-compose.yml` for Qdrant, `docs/`.)

```
frontend/src/
├── api/          # ✅ httpClient.ts (the ONLY fetch caller) + one typed module per backend area (systemApi.ts, ...)
├── auth/         # ✅ AuthProvider, authContext (useAuth), RouteGuards (Protected/GuestOnly), tokenStorage
├── components/   # ✅ Layout, StatusMessage (Spinner, ErrorMessage)
├── features/     # ✅ assistants/ (list, editor, playground, knowledge base + test search); chat/ (customer chat page /chat/:publicKey, useStreamingChat, SourceList); conversations/ (list + detail); dashboard/ (home-page Dashboard, ActivityChart SVG, format helpers)
├── pages/        # ✅ HomePage (protected), LoginPage, RegisterPage, NotFoundPage
├── routes.tsx    # ✅ createBrowserRouter route table
└── main.tsx      # ✅ RouterProvider (from 'react-router/dom')
```

## 4. Key Design Decisions

| Decision | Choice | Why |
|---|---|---|
| AI provider coupling | Code depends only on `IChatClient` / `IEmbeddingGenerator<string, Embedding<float>>` | Swap Ollama → OpenAI/Azure by changing one registration |
| Ollama connector | **OllamaSharp** (implements M.E.AI interfaces) | `Microsoft.Extensions.AI.Ollama` preview package was deprecated in favour of OllamaSharp |
| Multi-tenancy | Shared database, `BusinessId` column on every tenant-owned table, EF Core **global query filters** fed from the JWT `business_id` claim | Simplest model that still enforces isolation automatically |
| Vector tenancy | One Qdrant collection; every point carries `business_id` (+ `assistant_id`, `document_id`) in its payload; **every search is filtered** by `business_id` (payload index) | Standard approach; avoids one collection per tenant |
| Customer access | Customers are anonymous; they reach an assistant via a public, unguessable `PublicKey`. Rate limited. | Customers shouldn't need accounts to get support |
| AI tools | Functions built per request (`IAssistantToolbox`, closures over scoped services) and run by a per-request `FunctionInvokingChatClient` (max 3 rounds, repeated-call guard); tenant/assistant/conversation fixed server-side in `ToolContext`, the model only supplies arguments | Live data and actions without trusting the model with authorization |
| Conversations | Stored server-side (`conversations`, `conversation_messages`; sources as jsonb). Anonymous ownership = random access token, only its SHA-256 hash stored. Prompt history = last 10 stored messages; the client sends only its new message | The business can review chats; clients can't forge history; reload/continue works |
| Streaming | Server-Sent Events from `IAsyncEnumerable` (`GetStreamingResponseAsync`); frontend reads `fetch` body stream | One-way server→client token stream; simpler than SignalR |
| Background work | Hangfire + `Hangfire.PostgreSql` | Doc processing (extract/chunk/embed) is slow on CPU; don't block the upload request. Reuses PostgreSQL, so no extra infra |
| Text extraction | PdfPig (PDF), DocumentFormat.OpenXml (DOCX), plain read (TXT) | Free, pure .NET |
| Qdrant client | `Qdrant.Client` 1.20 (gRPC) directly, behind our own `IVectorStore` | More transparent for learning than a higher-level abstraction |
| Vector tenancy enforcement | Scoped store reads the tenant from `ITenantContext`; stamps it on upserts, filters every search/count/delete; `business_id` UUID index with `is_tenant` | Same fail-closed guarantee as the EF query filters |
| PostgreSQL | Use the **existing native PG 18** service, not Docker | Already installed and running |
| Qdrant | Docker Compose, single pinned container (v1.20.2), data in a Docker **named volume** | Qdrant needs a POSIX file system; Windows bind mounts can corrupt it. Data is small and rebuildable from documents |
| DB login | Dedicated non-superuser role `aisupport_app` owning database `aisupport` | Least privilege: leaked app credentials expose one DB, not the server |
| DB naming & keys | snake_case tables/columns (`EFCore.NamingConventions`); Guid **v7** primary keys generated in the app; `DateTimeOffset` UTC → `timestamptz` | PostgreSQL convention (no quoting); time-ordered, unguessable IDs |
| Auth | Identity (`AddIdentityCore`) + HS256 JWT (60 min, no refresh tokens yet); fallback policy = authenticated; per-IP rate limit on `/api/auth/*`; lockout 5 → 15 min | Stateless API for a SPA; secure by default |
| Tenant filters | EF Core 10 **named** query filter `"Tenant"` on `Business` + every `ITenantOwned`; null tenant → no rows | Isolation can't be forgotten per query; bypass is explicit and greppable |
| SPA token storage | localStorage + expiry timer + central 401 → logout | Survives refresh; XSS trade-off documented (httpOnly cookie = production upgrade) |
| Tests | Real PostgreSQL via Testcontainers, not an in-memory provider | Filters, indexes and SQL behave as in production |
| Web search (Phase 13) | Self-hosted **SearXNG** metasearch (Docker, JSON API), one `site:` query per allowed domain; pages read by our own `SafeWebFetcher` + AngleSharp | Free, no API key, keeps the project local; the business decides which sites the assistant may use |
| Prices from the web | schema.org JSON-LD (`Product` → `offers.price`, `priceCurrency`, `availability`) first, page text second | Shops publish exact, machine-readable prices for search engines; the model doesn't have to dig numbers out of text |
| Health | `/health/live` (process only) vs `/health` (readiness: PostgreSQL + Qdrant, JSON per check) | Tells you *which* dependency is down; Ollama joins in Phase 4 |
| Secrets | `dotnet user-secrets` in dev, environment variables otherwise | Never commit secrets |

## 5. Security Principles (applied from Phase 2 onward)

- Every admin endpoint requires JWT; tenant is taken from the **token**, never from request bodies. A fallback
  authorization policy makes "signed in" the default; anonymous endpoints opt out explicitly and are pinned by an
  automatic test (`Security/EndpointInventoryTests`), as is "another business gets 404 on every id"
  (`Security/CrossTenantAccessTests`).
- Vector search is always filtered by `business_id`, so the AI can never "see" another tenant's documents.
- AI tools (Phase 9) are typed C# methods with validated arguments. The AI *requests* an action; the backend decides whether to do it.
  Business/assistant/conversation come from the server (`ToolContext`), never from the model. Order lookups need the order
  number AND the email (one identical answer for any mismatch; 3 failures lock the conversation out). Every call is audited
  in `tool_calls` with emails masked. Write tools are opt-in per assistant (`CanCreateTickets`), validated by the entity,
  idempotent (one ticket per conversation, unique index) and audited like the rest. Customers see only a label while a
  tool runs ("Checking the order"), never tool names or arguments.
- System prompts / internal instructions are never returned to the public chat endpoint.
- Web search (13.3) is opt-in per assistant (`CanSearchWeb`) and limited to the websites the business lists; the tool reads
  that list from the database, the model only supplies the search words. Page text goes back to the model as data with a note
  saying so; prices come only from schema.org product data (amounts in free text are masked); every source carries its link.
  If a web answer has no link, the server appends "Source: …" (`ChatStreaming` + `WebSearchTools.MissingSourceLine`).
  The frontend turns http(s) links in ASSISTANT messages into new-tab links (`MessageText`, no HTML injection); links
  typed by customers stay plain text.
- Web pages (Phase 13) are fetched only over http/https on ports 80/443; the host's resolved addresses must ALL be
  public (checked in `SocketsHttpHandler.ConnectCallback`, so DNS rebinding and redirects can't reach localhost, private
  networks or cloud metadata); redirects re-checked; 8 s / 2 MB / HTML-only limits; robots.txt respected; page text is
  untrusted data, like documents.
- Browser hardening (12.2): security headers on every response (nosniff, DENY framing, `default-src 'none'` CSP,
  no-referrer, same-origin CORP), HSTS outside Development, CORS limited to configured origins and the methods/headers
  the frontend uses. Rate limits: auth and public chat per IP, playground per user, plus a global per-user/IP ceiling.
  Request bodies ≤ 1 MB (uploads have their own limit). Full review: `docs/SECURITY.md`.
- Uploads: size limits (413), extension allow-list + magic-byte checks (client Content-Type ignored), stored outside the web root under generated per-business names with a path-traversal guard; extraction limits (pages, characters, zip-bomb guard).
- Retrieved document text is treated as **untrusted data** in prompts (prompt-injection awareness).
