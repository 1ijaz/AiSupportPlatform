# Project Roadmap

**Current status:** Phases 0–13 complete (2026-12-14). Phase 13 added live web search (SearXNG) on top of the original 12 phases.

Legend: ✅ done · 🔄 in progress · ⬜ pending

Each chunk is sized to be implemented, explained, and tested in one session, and needs approval before the next one starts.

---

## Phase 0: Analysis, Architecture & Roadmap
- ✅ 0.1 Inspect environment, propose architecture, create roadmap & docs

## Phase 1: Solution Setup & Project Structure
- ✅ 1.1 `git init`, `.gitignore`, `.editorconfig`; .NET 10 solution + Web API project; `/health` endpoint; OpenAPI + Scalar UI
- ✅ 1.2 React + TS app with Vite; React Router; API client layer; Vite dev proxy; page that calls `/health`
- ✅ 1.3 Configuration & cross-cutting: appsettings layering, user-secrets, global exception handler (ProblemDetails), structured logging, CORS
- ✅ 1.4 Local infrastructure: create app DB/user in native PostgreSQL; `docker-compose.yml` with Qdrant (Docker named volume); `/health` checks both

## Phase 2: Database Design & Authentication
- ✅ 2.1 EF Core + Npgsql; `AppDbContext`; `Business` entity; first migration (learn migrations)
- ✅ 2.2 ASP.NET Core Identity with `AppUser` (linked to `BusinessId`); Identity migration
- ✅ 2.3 Register (creates user + business) and Login endpoints; JWT issuing & validation
- ✅ 2.4 Multi-tenancy: `ITenantContext` from JWT claims; EF global query filters; isolation test
- ✅ 2.5 Frontend auth: login/register pages, `AuthContext`, token handling, protected routes

## Phase 3: Business & Assistant Management
- ✅ 3.1 Business profile API (get/update) + profile page
- ✅ 3.2 `Assistant` entity (name, description, welcome message, system instructions, active, public key) + CRUD API
- ✅ 3.3 Assistant management UI: list, create/edit form, activate/deactivate
- ✅ 3.4 Input validation + first xUnit unit tests for services

## Phase 4: Ollama Integration & First AI Chat
- ✅ 4.1 Install Ollama; set `OLLAMA_MODELS` to D:; CLI smoke test. *Concepts: LLM, tokens, context window, inference*
- ✅ 4.2 Pull & benchmark 2 small chat models on this CPU; choose default. *Concepts: parameters, quantization, temperature*
- ✅ 4.3 Add Microsoft.Extensions.AI + OllamaSharp; register `IChatClient` from config. *Concept: provider abstraction*
- ✅ 4.4 `AssistantChatService`: builds system + user messages from assistant config. *Concept: message roles, system prompts*
- ✅ 4.5 Non-streaming chat API for the admin "test my assistant" playground
- ✅ 4.6 Streaming via Server-Sent Events. *Concept: token streaming*
- ✅ 4.7 React playground chat UI consuming the stream; "AI unavailable" error handling; end-to-end test

## Phase 5: Document Upload & Text Extraction
- ✅ 5.1 `Document` entity + local file storage + upload API with validation (type, size, magic bytes)
- ✅ 5.2 Text extractors: TXT, PDF (PdfPig), DOCX (OpenXml) behind `ITextExtractor`
- ✅ 5.3 Hangfire with PostgreSQL storage + dashboard; background processing job; document status lifecycle
- ✅ 5.4 Knowledge base UI: upload, list with status, delete

## Phase 6: Embeddings & Qdrant
- ✅ 6.1 Text chunking (size + overlap) with unit tests. *Concept: why chunk*
- ✅ 6.2 Pull embedding model; `IEmbeddingGenerator`; cosine-similarity demo endpoint. *Concepts: embeddings, vector similarity*
- ✅ 6.3 Qdrant client wrapper; collection + `business_id` payload index. *Concepts: vector DB, ANN search, payload filters*
- ✅ 6.4 Full ingestion job: extract → chunk → embed → upsert; chunk metadata in PostgreSQL
- ✅ 6.5 Delete & reprocess documents (remove vectors by filter); semantic search debug endpoint + UI

## Phase 7: RAG-Powered Customer Support Chatbot
- ✅ 7.1 Retrieval service: embed question → filtered top-k search → score threshold (+ sample knowledge base and `tools/evaluate-rag.mjs`)
- ✅ 7.2 Grounded prompt construction; "I don't have that information" behaviour. *Concepts: grounding, hallucination, prompt injection*
- ✅ 7.3 Public customer chat endpoint (by assistant public key), anonymous, rate-limited, streaming
- ✅ 7.4 Customer-facing chat page (standalone route, welcome message)
- ✅ 7.5 Source citations + small RAG evaluation set; tune chunk size / top-k / threshold

## Phase 8: Conversation Management
- ✅ 8.1 `Conversation` + `Message` entities; persist chats; include recent history in prompt. *Concept: LLMs are stateless*
- ✅ 8.2 Conversation list/detail APIs; status (Open / Resolved / Escalated)
- ✅ 8.3 Admin conversations UI

## Phase 9: AI Function Calling
- ✅ 9.1 Concept + first read-only tool (product info) with `AIFunction` + `FunctionInvokingChatClient`; tenant-scoped
- ✅ 9.2 Sample `Order` data + "check order status" tool with customer verification (+ the tool-call audit table, needed to limit failed verification attempts)
- ✅ 9.3 `SupportTicket` entity + "create support ticket" tool (write action, validated)
- ✅ 9.4 Tool-call audit view + UI indicator when a tool was used

## Phase 10: AI Agents (Microsoft Agent Framework)
- ✅ 10.1 Concepts (agent vs chatbot); add Agent Framework; wrap `IChatClient` in a `ChatClientAgent`
- ✅ 10.2 Agent with tools + multi-step execution; agent threads/memory
- ✅ 10.3 Human-in-the-loop approval for a sensitive action (e.g. refund request) with admin approval UI

## Phase 11: Dashboard & Analytics
- ✅ 11.1 Analytics API (conversations, active, AI messages, documents, trends)
- ✅ 11.2 Dashboard UI with simple charts

## Phase 12: Testing, Security & Documentation
- ✅ 12.1 Integration tests (`WebApplicationFactory`), focused on tenant isolation & auth
- ✅ 12.2 Security pass: prompt injection, upload hardening, authz review, rate limits, CORS
- ✅ 12.3 Final documentation & one-command dev startup script

## Phase 13: Live Web Search (RAG over the internet) ✅
Assistants that answer from live web pages (e.g. phone and laptop prices and specs from manufacturer and permitted retailer
sites), found through a self-hosted SearXNG and restricted to a per-assistant list of allowed domains.
- ✅ 13.1 SearXNG in Docker + backend search client (domain allow-list), settings, health check
- ✅ 13.2 Safe page fetcher (SSRF guard, robots.txt, limits) + extraction (schema.org product data, main text)
- ✅ 13.3 `search_web` tool: search → read top pages → RAG over passages → cited answer; per-assistant switch + allowed domains
- ✅ 13.5 Speed + accuracy pass (requested after trying it): broad search first, all allowed sites, keep-alive, lexical passages, source-link fallback
- ✅ 13.4 Frontend (switch, domains, web sources as links) + browser E2E with the real model

---

## Completed Chunks Log

| Chunk | Date | Notes |
|---|---|---|
| 0.1 | 2026-11-30 | Environment analysed; architecture & roadmap created |
| 1.1 | 2026-11-30 | Git repo, `AiSupport.slnx`, `AiSupport.Api` (net10.0), `/health`, `/api/system/info`, OpenAPI + Scalar 3.4.0 |
| 1.2 | 2026-11-30 | Vite 8 + React 19 + TS 7 app; React Router 8; `httpClient` API layer; dev proxy; Home page calls `/api/system/info` |
| 1.3 | 2026-11-30 | `GlobalExceptionHandler` + ProblemDetails (incl. 404s); options pattern (`CorsSettings`, validated on start); config-driven CORS; HTTP request logging; user-secrets initialised |
| 1.4 | 2026-11-30 | Local PostgreSQL 18 (native) + Qdrant (Docker) with readiness health checks (`f494991`) |
| 2.1 | 2026-11-30 | EF Core + Npgsql, `AppDbContext`, `Business`, first migration (`cc595ab`) |
| 2.2 | 2026-12-01 | ASP.NET Core Identity, `AppUser` linked to `Business` (`d22ed00`) |
| 2.3 | 2026-12-01 | Register/login with JWT issuing and validation (`f0cea1d`) |
| 2.4 | 2026-12-01 | Multi-tenancy: tenant context, named query filters, isolation tests (`47835cb`) |
| 2.5 | 2026-12-01 | Frontend auth: login/register, `AuthProvider`, protected routes (`725d4ac`) |
| 3.1 | 2026-12-01 | Business profile API and page (`6605047`) |
| 3.2 | 2026-12-01 | `Assistant` entity, CRUD API, tenant write guard (`447a8b9`) |
| 3.3 | 2026-12-01 | Assistant management UI (`6cfd0c8`) |
| 3.4 | 2026-12-01 | Domain validation, friendly messages, unit test project (`5c4a341`) |
| 4.1–4.2 | 2026-12-02 | Ollama on D:, model benchmark tool, qwen3.5:2b chosen (`7bea4e7`) |
| 4.3–4.6 | 2026-12-02 | `IChatClient` integration, chat service, SSE playground API (`d45fc0a`) |
| 4.7 | 2026-12-02 | Streaming playground UI (`92980e7`) |
| 5.1 | 2026-12-03 | `Document` entity, local file storage, validated uploads (`4643d10`) |
| 5.2 | 2026-12-03 | Text extraction for TXT, PDF, DOCX (`d5d15d2`) |
| 5.3 | 2026-12-03 | Hangfire background processing, document status lifecycle (`36ae82a`) |
| 5.4 | 2026-12-03 | Knowledge base UI (`c45c1b4`) |
| 6.1 | 2026-12-03 | Text chunking with overlap and natural boundaries (`40f91f3`) |
| 6.2 | 2026-12-03 | Embeddings with `nomic-embed-text`, similarity demo (`3cec752`) |
| 6.3 | 2026-12-03 | Qdrant vector store with tenant-enforced filters (`9a2df27`) |
| 6.4 | 2026-12-03 | Ingestion pipeline: extract → chunk → embed → store (`d3726a8`) |
| 6.5 | 2026-12-03 | Vector cleanup on delete, semantic search API and UI (`2a54930`) |
| 7.1 | 2026-12-07 | Retrieval service, sample knowledge base, retrieval evaluation (`1d1572f`) |
| 7.2 | 2026-12-07 | Grounded answers, sources, injection testing (`eb5addf`) |
| 7.3 | 2026-12-07 | Anonymous public chat API by public key (`692ae6a`) |
| 7.4 | 2026-12-07 | Customer chat page `/chat/:publicKey` (`9a30a51`) |
| 7.5 | 2026-12-08 | Citations, TopK measured (kept 4) (`4f3816a`) |
| 8.1 | 2026-12-12 | Stored conversations; prompt history from the DB; access tokens; reload/continue (`e26e54d`) |
| 8.2 | 2026-12-12 | `/api/conversations`: filters, paging, transcript, status, delete (`9cfcd4a`) |
| 8.3 | 2026-12-12 | Admin Conversations UI: list with URL filters and pager, detail with outcomes, sources and status actions |
| 9.1 | 2026-12-13 | Tools per request (`IAssistantToolbox`, `FunctionInvokingChatClient`, max 3 rounds, repeated-call guard); `Product` + Store data page with sample data; `search_products` (`a3ed956`) |
| 9.2 | 2026-12-13 | `Order` sample data + Orders table; `check_order_status` (number AND email, identical mismatch answer, 3-failure lockout per conversation); `ToolCall` audit via `ToolInvoker` (masked arguments, outcome, duration) (`d99c114`) |
| 9.3 | 2026-12-13 | `SupportTicket` + `create_support_ticket` (opt-in per assistant, validated, one per conversation, escalates); `/api/tickets` + Tickets page (`52febeb`) |
| 9.4 | 2026-12-13 | `tool` SSE events (label; name in the playground) → indicators; conversation activity (audit + ticket); Phase 9 browser E2E 14/14 (`6f19d17`) |
| 10.1 | 2026-12-13 | Agent Framework 1.28.0 (last release on M.E.AI 10.x); `SupportAgentFactory` → `ChatClientAgent` around our function-invoking client; ASP.NET Core packages 10.0.16 + Bcl.Cryptography 10.0.16 (security advisories) (`83729e8`) |
| 10.2 | 2026-12-13 | Up to 3 tool steps per turn (`MaxToolRounds` 4); `ConversationMemory` (`AIContextProvider`) from the audit log; `ToolCall.Reference`; verified orders re-checkable without email; paragraph break before tool calls (`861adc1`) |
| 10.3 | 2026-12-13 | `request_refund` as `ApprovalRequiredAIFunction` (opt-in per assistant); policy pre-check; `RefundRequest` stores the paused `AgentSession`; Approvals page; Hangfire `RefundResumeJob` resumes the agent; customer chat polls for the decision; Phase 10 browser E2E 13/13 (`807d29c`) |
| 11.1 | 2026-12-13 | `GET /api/analytics/overview` (`AnalyticsService`): SQL aggregates per tenant; periods 7/30/90 local days via `utcOffsetMinutes`; previous-period comparison; zero-filled daily trend; per assistant, tools, knowledge, follow-ups (`ca5cb7b`) |
| 11.2 | 2026-12-13 | Dashboard on the home page: period filter in the URL, KPI tiles vs previous period, needs-attention links, SVG activity chart (crosshair tooltip, keyboard, table view), reply outcomes, per-assistant bars, tools, knowledge; palette validated for both modes; browser E2E 14/14 (`f4a9fcf`) |
| 12.1 | 2026-12-13 | Security integration tests: automatic endpoint inventory (anonymous allowlist; every other route 401 without a token, garbage token 401) and cross-tenant access (17 id-based routes → 404 for another business, nothing changed; lists/analytics empty; public key + foreign conversation refused) (`95c4b60`) |
| 12.2 | 2026-12-13 | Security pass: security headers middleware + HSTS, CORS narrowed to used methods/headers, global per-user/IP rate limit (300/min) + playground limit (20/min), 1 MB body limit with 413 (was 500), reviewed prompt injection/uploads/auth (sound); no vulnerable NuGet/npm packages; docs/SECURITY.md (`a7814c3`) |
| 12.3 | 2026-12-13 | `scripts/dev.ps1` one-command dev startup (checks PostgreSQL, Docker/Qdrant, Ollama + models, secrets without printing them; starts what's down; API + Vite in their own windows; `-CheckOnly`, `-Migrate`, `-NoFrontend`, `-NoBrowser`); final README (features, quick start, docs index) and docs; phase-end: 353 tests, browser E2E 41/41 (refunds 13, tools 14, dashboard 14). Project complete (`d91b49a`) |
| 13.1–13.2 | 2026-12-14 | SearXNG (pinned 2026.12.12, 127.0.0.1:8888, JSON on, limiter off) + `SearxngWebSearchClient` (one `site:` query per allowed domain, merged round-robin, re-checked against the allow-list) + health check (Degraded); `SafeWebFetcher` (http/https on 80/443 only, every resolved IP must be public, checked at connect time; manual redirects ≤ 3; 8 s, 2 MB, HTML only; robots.txt) + `WebPageExtractor` (AngleSharp; JSON-LD Product/ProductGroup/@graph/AggregateOffer → price, currency, availability, specs; main text without menus/scripts/hidden parts, tables as "a \| b"); live check: Dell XPS 14 1899.99 USD in stock with 25 specs, Samsung IE A55 559.00 EUR; `dev.ps1` checks SearXNG |
| 13.3 | 2026-12-14 | `Assistant.CanSearchWeb` + `WebSearchDomains` (text[], ≤ 10, normalised; migration `AddAssistantWebSearch`); `search_web` tool (`WebSearchTools`): domains from the server, SearXNG search → top 3 pages read in parallel → extract → 600-char chunks, keyword prefilter (12) + embedding rerank → 3 passages; prices only from structured product data (amounts in passage text masked as "[price]", because JS-rendered pages carry placeholder prices); sources with website + link; cached 30 min per business + domains + query; label "Searching the web"; audited ("2 of 2 page(s) read…", failures as Failed). Live: answers in ~35–60 s on CPU, tool ~9–10 s |
| 13.4 | 2026-12-14 | Assistant editor: "Can search the web" + "Websites it may search" (one per line, shown when on, server errors next to the field); `MessageText` makes http(s) links (bare or `[label](url)`) clickable in assistant messages (playground, customer chat, staff conversation view; customer-typed links stay plain), `**bold**` shown without markers, links open in a new tab with `noopener noreferrer nofollow`. Tool tuned from live results: search hits ranked by the question's words in title/URL/snippet (off-topic per-site hits dropped: Samsung monitors for a Dell question), specs longer than 160 chars / CSS / empty values left out. Browser E2E 16/16 with the real model ("XPS 14 … $1,899.99 … Core Ultra, 16 GB, 512 GB" + dell.com link; A55: no structured price → says so + samsung.com link); regression E2Es customer chat 21/21, tools 14/14; 446 tests |
| 13.5 | 2026-12-14 | Measured first (log timeline): model load ~40 s when cold, embedding rerank ~9 s, reading the tool result ~25 s. Changes: Ollama `keep_alive` 60 min per request (`Ai:KeepAliveMinutes`) + `OllamaWarmUp` loads the chat model at startup; passages ranked by words + spec facts instead of embeddings; slimmer result (no website/SKU, ≤ 10 specs ≤ 120 chars, no catalogue codes, ≤ 2 passages per page, "answer briefly", "never convert currencies"); pages cached 30 min per URL; page timeout 6 s. Accuracy: all allowed sites searched (was only the first 5 of 9); one ordinary search first, per-site `site:` queries only if it finds < 2 allowed results (one query per site had got DuckDuckGo/Google CSE to block the machine); SearXNG "engines refused" = unavailable, not "nothing found"; Google + Yahoo engines enabled; stricter "don't answer from memory" notes; the server appends "Source: …" when a web answer has no link. E2E 16/16 with 9 sites: 66 s / 70 s / 38 s (was 104 / 59 / 54 s), 5 search requests instead of ~27; 454 tests |
