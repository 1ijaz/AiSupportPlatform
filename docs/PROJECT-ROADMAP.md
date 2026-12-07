# Project Roadmap

**Current status:** Phase 7 complete (7.1–7.5): retrieval, grounded answers with citations, public chat API and customer chat page, measured with a sample evaluation set. Awaiting approval to start **Phase 8**.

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
- ⬜ 8.1 `Conversation` + `Message` entities; persist chats; include recent history in prompt. *Concept: LLMs are stateless*
- ⬜ 8.2 Conversation list/detail APIs; status (Open / Resolved / Escalated)
- ⬜ 8.3 Admin conversations UI

## Phase 9: AI Function Calling
- ⬜ 9.1 Concept + first read-only tool (product info) with `AIFunction` + `FunctionInvokingChatClient`; tenant-scoped
- ⬜ 9.2 Sample `Order` data + "check order status" tool with customer verification
- ⬜ 9.3 `SupportTicket` entity + "create support ticket" tool (write action, validated)
- ⬜ 9.4 Tool-call audit log + UI indicator when a tool was used

## Phase 10: AI Agents (Microsoft Agent Framework)
- ⬜ 10.1 Concepts (agent vs chatbot); add Agent Framework; wrap `IChatClient` in a `ChatClientAgent`
- ⬜ 10.2 Agent with tools + multi-step execution; agent threads/memory
- ⬜ 10.3 Human-in-the-loop approval for a sensitive action (e.g. refund request) with admin approval UI

## Phase 11: Dashboard & Analytics
- ⬜ 11.1 Analytics API (conversations, active, AI messages, documents, trends)
- ⬜ 11.2 Dashboard UI with simple charts

## Phase 12: Testing, Security & Documentation
- ⬜ 12.1 Integration tests (`WebApplicationFactory`), focused on tenant isolation & auth
- ⬜ 12.2 Security pass: prompt injection, upload hardening, authz review, rate limits, CORS
- ⬜ 12.3 Final documentation & one-command dev startup script

---

## Completed Chunks Log

| Chunk | Date | Notes |
|---|---|---|
| 0.1 | 2026-11-30 | Environment analysed; architecture & roadmap created |
| 1.1 | 2026-11-30 | Git repo, `AiSupport.slnx`, `AiSupport.Api` (net10.0), `/health`, `/api/system/info`, OpenAPI + Scalar 3.4.0 |
| 1.2 | 2026-11-30 | Vite 8 + React 19 + TS 7 app; React Router 8; `httpClient` API layer; dev proxy; Home page calls `/api/system/info` |
| 1.3 | 2026-11-30 | `GlobalExceptionHandler` + ProblemDetails (incl. 404s); options pattern (`CorsSettings`, validated on start); config-driven CORS; HTTP request logging; user-secrets initialised |
