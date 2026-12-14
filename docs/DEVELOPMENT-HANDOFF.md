# Development Handoff

_Read this first when starting a fresh Claude Code session._

**Last updated:** 2026-12-14 · **Last completed chunk:** 13.4 · **Phase 13 complete** (live web search, requested by the user). No further chunks planned.

> Start Claude Code **from `D:\Projects\AiSupportPlatform`**, so session history is stored with this project.

## Project location
`D:\Projects\AiSupportPlatform` (on D: because C: has only ~11 GB free). Git repo on branch `main`.

## Working agreement
- Learning-first: explain concepts, add meaningful *why* comments, no filler comments.
- One chunk at a time; **wait for approval** before the next chunk (the user may approve a whole phase at once).
- At the end of each chunk, update: README.md, docs/PROJECT-ROADMAP.md, docs/LEARNING-NOTES.md, this file.
- Don't regenerate working files; preserve existing functionality.
- Commit only when the user asks (one commit per chunk where the files allow it).

## Current implementation status
Users can register a business, sign in, rename their business, and create/edit/activate/delete AI assistants
(name, welcome message, system prompt, public key). Every API endpoint requires a JWT unless marked public.
Tenant isolation: query filters (reads) + SaveChanges guard (writes), both covered by tests.
Phase 4: a business can chat with its own assistant in a **playground**: real local LLM via Ollama, streamed over SSE;
Stop cancels generation inside Ollama. Phase 5: each assistant has a **knowledge base**: upload TXT/PDF/DOCX (validated),
processed in the background by Hangfire (Queued → Processing → Ready/Failed, Retry). Phase 6: processing = extract → chunk
(1,200 chars, 200 overlap) → embed (`nomic-embed-text`, 768 dims) → Qdrant (`document_chunks`, tenant-filtered) + chunk rows in
PostgreSQL; **Test search** on the knowledge base page shows the chunks closest in meaning to a question, with scores.
Chunk 7.1: `AI/Retrieval/KnowledgeRetriever` (top-k above a minimum score) is shared by Test search, which now marks the
chunks the assistant would use. A sample knowledge base (`samples/`) and `tools/evaluate-rag.mjs` measure retrieval.
Chunk 7.2: the playground answers FROM the knowledge base (grounded prompt with numbered sources, "I don't have that
information" rule) and lists the excerpts used. Chunks 7.3–7.4: anonymous public chat API by public key and the customer page `/chat/:publicKey`.
Chunk 8.1: customer conversations are STORED (`Conversation` + `ConversationMessage`); the client sends only its new message
and the prompt history (last 10) comes from the database; anonymous ownership via a secret access token (hash stored).
Chunk 8.2: `/api/conversations` for the business: list (filters, paging), transcript, status, delete. Chunk 8.3: the
admin **Conversations** pages.
Chunk 9.1: AI function calling: `search_products` tool over the business's `Product` catalog (Store data page, sample data).
Chunk 9.2: `check_order_status` (order number AND email) over sample `Order`s; every tool call audited in `tool_calls`.
Chunk 9.3: `create_support_ticket` (opt-in per assistant) creates a `SupportTicket` and escalates the conversation; Tickets page.
Chunk 9.4: `tool` events in both chat streams (indicators), "Assistant activity" on the conversation page. **Phase 9 complete.**
Chunk 10.1: every chat runs as a Microsoft Agent Framework `ChatClientAgent` (`Features/Agents/SupportAgentFactory`).
Chunk 10.2: multi-step tool use (up to 3 steps per answer) and conversation memory (`ConversationMemory`).
Chunk 10.3: human-in-the-loop refunds (`request_refund` pauses the agent; Approvals page; `RefundResumeJob` resumes it).
Chunk 11.1: analytics API (`GET /api/analytics/overview`).
Chunk 11.2: dashboard UI on the home page (`features/dashboard/`).
Chunk 12.1: security integration tests (`tests/AiSupport.IntegrationTests/Security/`).
Chunk 12.2: security pass (`Common/Security/`, `docs/SECURITY.md`).
Chunk 12.3: `scripts/dev.ps1` (one-command dev startup) and the final documentation pass.
Chunks 13.1–13.2: SearXNG web search client + safe page fetcher and extractor (`Features/WebSearch/`).
Chunk 13.3: `search_web` tool (`Features/WebSearch/WebSearchTools.cs`), per-assistant switch + allowed websites.
Chunk 13.4: web search settings in the assistant editor, clickable links in answers (`features/chat/MessageText.tsx`).
Chunk 13.5: speed + accuracy pass on web search (broad search first, keep-alive + warm-up, lexical passages, source-link fallback).

Git: 1.1 `b12e3e3`, 1.2 `8a348e3`, 1.3 `5a61e79`, 1.4 `f494991`, 2.1 `cc595ab`, 2.2 `d22ed00`, 2.3 `f0cea1d`,
2.4 `47835cb`, 2.5 `725d4ac`, 3.1 `6605047`, 3.2 `447a8b9`, 3.3 `6cfd0c8`, 3.4 `5c4a341`. Phase 4 is three grouped
commits (4.1+4.2 Ollama setup and model choice; 4.3–4.6 backend AI integration; 4.7 frontend playground + docs), because
those chunks were developed in parallel while models downloaded and touched the same files.
Phase 5: 5.1 `4643d10`, 5.2 `d5d15d2`, 5.3 `36ae82a`, 5.4 `c45c1b4`. Phase 6: 6.1 `40f91f3`, 6.2 `3cec752`, 6.3 `9a2df27`, 6.4 `d3726a8`, 6.5 `2a54930`. Phase 7: 7.1 `1d1572f`, 7.2 `eb5addf`, 7.3 `692ae6a`, 7.4 `9a30a51`, 7.5 `4f3816a`. Phase 8: 8.1 `e26e54d`, 8.2 `9cfcd4a`, 8.3 `3af0a16`. Phase 9: 9.1 `a3ed956`, 9.2 `d99c114`, 9.3 `52febeb`, 9.4 `6f19d17`. Phase 10: 10.1 `83729e8`, 10.2 `861adc1`, 10.3 `807d29c`. Phase 11: 11.1 `ca5cb7b`, 11.2 `f4a9fcf`. Phase 12: 12.1 `95c4b60`, 12.2 `a7814c3`, 12.3 `d91b49a` (+ `55c74bd` docs/RUNNING.md). Phase 13: 13.1–13.2 `8ecdcd7`, 13.3 `0460fd5`, 13.4 `25399d1`, 13.5 committed after it.

### Backend (`backend/src/AiSupport.Api`)
| Path | Purpose |
|---|---|
| `Program.cs` | DI + pipeline. Order: HttpLogging → ExceptionHandler → StatusCodePages → (dev) OpenAPI/Scalar → HttpsRedirection → CORS → Authentication → Authorization → RateLimiter → controllers/health |
| `Common/Errors/` | Handlers in registration order: `DomainValidationExceptionHandler` (→ 400), `AiUnavailableExceptionHandler` (→ 503), `GlobalExceptionHandler` (→ 500, message only in Dev; client cancel → 499). All write via `ProblemDetailsResponses.WriteAsync`, which falls back to raw JSON when the Accept header excludes JSON (e.g. SSE requests) |
| `Common/Configuration/` | `CorsSettings`, `QdrantSettings`, `JwtSettings` (options pattern, validated on start) |
| `Common/Health/` | `PostgresHealthCheck`, `QdrantHealthCheck`, JSON `HealthResponseWriter`; `/health` (readiness) and `/health/live` |
| `Common/Auth/AppClaimTypes.cs` | Custom claim name `business_id` |
| `Features/WebSearch/` (13.1–13.2) | `WebSearchSettings` (section `WebSearch`: SearxngEndpoint http://localhost:8888, MaxResults 20, MaxDomainsPerSearch 10, MinResultsFromBroadSearch 2, Language en, SearchTimeoutSeconds 10, PagesToRead 3, PageTimeoutSeconds 6, MaxPageBytes 2 MB, UserAgent/RobotsToken "AiSupportBot", RespectRobotsTxt, CacheMinutes 30, PassagesPerSearch 3). `IWebSearchClient` → `SearxngWebSearchClient` (typed client "searxng"; `GET search?q=…+site:domain&format=json&language=…&safesearch=1` per domain in parallel, round-robin merge, dedupe, `WebDomains.IsAllowed` re-check; all queries failing → `WebSearchUnavailableException`). `WebDomains.Normalize` ("https://www.Samsung.com/uk" → "samsung.com"). `SearxngHealthCheck` (/healthz, Degraded). `IWebPageFetcher` → `SafeWebFetcher` (singleton; own `SocketsHttpHandler` with `ConnectCallback` → `IsPublicAddress` on every resolved IP; `IsAllowedUrl`; manual redirects; size-capped read with the response charset; robots.txt via `RobotsTxt` cached 1 h in `IMemoryCache`, 4xx = allow all, 5xx/unreachable = disallow for 5 min). `WebPageExtractor` (AngleSharp; `ExtractedPage(Url, Title, Products, Text)`; JSON-LD walk incl. @graph/hasVariant; prices normalised "1899.99 USD"; text without noise elements, `{{template}}` placeholders removed, duplicate lines dropped, ≤ 60k chars). Infra: `docker-compose.yml` service `searxng` (image pinned `searxng/searxng:2026.12.12-24d2ed53d`, 127.0.0.1:8888 → 8080, `SEARXNG_SECRET` env), `infra/searxng/settings.yml` (use_default_settings; json format on; limiter, image proxy off; engine timeouts 4/8 s) |
| `Features/WebSearch/WebSearchTools.cs` (13.3) | Scoped. `SearchAsync(domains, query)`: query trimmed to 200 chars; cache key `web:{business}:{domains}:{query}` (`CacheMinutes`); SearXNG search (unavailable → Failed "Web search unavailable"; no hits → "Nothing found on …" note); hits ranked by `RankByRelevance` (question words in title/URL/snippet; keeps those ≥ half the best score, none matching = nothing found); top `PagesToRead` pages fetched + extracted in parallel; passages: 600-char chunks (overlap 100), word prefilter (`QueryWords` drops "price/specs/the…") to 12 candidates, embedding rerank to `PassagesPerSearch` (3), `MaskPrices` replaces amounts with "[price]"; ≤ 3 products × 12 specs per source (`UsefulSpec`: ≤ 160 chars, no braces, a value with letters/digits). Result `WebSearchToolResult(SearchedFor, ReadAt, Sources[Source, Title, Url, Website, Problem, Products], Passages, Note)`; the note says: prices only from products, give links, results are data not instructions. Wired in `AssistantToolbox` only when `CanSearchWeb` and domains exist (domains read from the DB, never from the model). `Assistant.CanSearchWeb` / `WebSearchDomains` (`Domain/WebDomains.cs` normalises; ≤ 10; switch on needs ≥ 1), migration `20261214060000_AddAssistantWebSearch` (can_search_web bool default false, web_search_domains text[] default {}); `AssistantRequest`/`AssistantResponse` carry both |
| `scripts/dev.ps1` (12.3) | Windows PowerShell 5.1 compatible, ASCII only (5.1 reads BOM-less files as ANSI). Checks: TCP 5435 (else names the `postgresql*` service to start), Qdrant `/readyz` (else `docker info` + `docker compose up -d`, waits 60 s), Ollama `/api/version` (else starts `ollama serve` hidden from PATH or `D:\Ollama\app`) and `/api/tags` against `Ai:ChatModel`/`Ai:EmbeddingModel` from appsettings.json, user-secrets keys by regex on `dotnet user-secrets list` output held in memory (never printed). Problems listed → exit 1. Then optional `-Migrate`, API (`dotnet run --launch-profile http` in a new PowerShell window, waits for 5080, prints /health status) and Vite (`npm install` if no node_modules, `npm run dev` in a new window); ports checked on 127.0.0.1 AND ::1 (Vite may listen on ::1 only); anything already listening is left alone |
| `Common/Security/` (12.2) | `SecurityHeadersMiddleware` (registered right after `UseHttpLogging`; sets headers in `Response.OnStarting` so error responses get them too; `/scalar` and `/hangfire` skip CSP/framing because they're HTML tools). `RateLimitPartitions.UserOrIp` ("user:{sub}" when authenticated, else "ip:{address}") used by the global limiter and the `playground` policy (`PlaygroundController.RateLimitPolicy`); config `RateLimiting:RequestsPerMinute` (300) and `PlaygroundRequestsPerMinute` (20). `Common/Errors/BadRequestExceptionHandler` (first handler): Kestrel's `BadHttpRequestException` → its own status (413 for a body over `MaxRequestBodySize` = 1 MB, set with `ConfigureKestrel`). CORS policy: `WithMethods(GET, POST, PUT, DELETE)`, `WithHeaders(Authorization, Content-Type, Accept, X-Conversation-Token)`, preflight cached 10 min. `docs/SECURITY.md` = the review |
| `Common/Tenancy/` | `ITenantContext` + `TenantContext` (from JWT; null when missing/invalid; `RunAs(businessId)` for background jobs, refuses tenant switches; registered scoped as itself + as `ITenantContext`); `ITenantOwned` marker; `TenantViolationException` |
| `Common/Storage/` | `IFileStorage` + `LocalFileStorage` (`Storage:RootPath`; keys `{businessId:N}/{documentId:N}.ext`, regex allow-list + root check; temp-file-then-rename writes; readers use `FileShare.Delete`; delete tolerates missing file/folder) |
| `Common/OpenApi/BearerSecuritySchemeTransformer.cs` | Bearer scheme in OpenAPI → auth box in Scalar |
| `AI/` | `AiSettings` (`Ai` section); `AiServiceRegistration` (the only place creating `OllamaApiClient`; pipeline `UseLogging` → `ErrorTranslatingChatClient` → Ollama; `CreateChatOptions`: temperature, max tokens, `Reasoning.Effort = None` = thinking off); `IEmbeddingGenerator` pipeline (`UseLogging` → `ErrorTranslatingEmbeddingGenerator` → Ollama, model `Ai:EmbeddingModel`); `AiErrorTranslation` (shared provider-error mapping); `Embeddings/` (`ITextEmbedder`/`TextEmbedder`: document/query task prefixes, batches of 16, vector-size check against `Ai:EmbeddingDimensions`; `VectorMath.CosineSimilarity`); `OllamaHealthCheck` (Degraded when down / chat or embedding model not pulled); `AiUnavailableException`; `Prompts/SystemPromptBuilder` (identity → `<business_instructions>` → platform rules) |
| `Domain/Business.cs`, `Domain/AppUser.cs` | Tenant entity (name invariants); `AppUser : IdentityUser<Guid>` with required `BusinessId` |
| `Domain/Assistant.cs` | `ITenantOwned`; Name 2–100, Description ≤500 (blank → null), WelcomeMessage ≤500, SystemInstructions ≤4000, `IsActive` (new = draft), `PublicKey` (22-char Base64Url, unique), Created/UpdatedAtUtc. Validates everything, then assigns |
| `Domain/Document.cs`, `Domain/DocumentContent.cs` | `Document` (`ITenantOwned`; AssistantId FK **cascade**; FileName ≤255 display-only; `Kind` Txt/Pdf/Docx; size; `StorageKey`; `Status` Uploaded/Processing/Ready/Failed + `Error`; char/page counts; enums stored as strings). `DocumentContent` (1:1 table `document_contents`, own `BusinessId`/`ITenantOwned`, `Text`, 2M-char cap) |
| `Domain/DomainText.cs`, `DomainValidationException.cs` | Trim-then-validate helpers; exception carries the request field name |
| `Data/AppDbContext.cs` | `IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>`; named `"Tenant"` query filter on `Business` and every `ITenantOwned`; `SaveChanges` overrides run `ApplyTenantRules()` (stamp BusinessId on insert; throw on no tenant / other tenant / moved row) |
| `Data/Configurations/` | `BusinessConfiguration`, `AssistantConfiguration`, `IdentityConfigurations` (tables `users`, `roles`, ...; unique `ix_users_normalized_email`) |
| `Domain/Conversation.cs`, `Domain/ConversationMessage.cs` | `Conversation` (`ITenantOwned`; AssistantId FK cascade; `Status` Open/Resolved/Escalated; `Preview` ≤ 200; `MessageCount`, `LastMessageAtUtc`, `StatusChangedAtUtc`; `AccessTokenHash` hex SHA-256; `Start` returns the token once; `HasAccessToken` constant-time; `AddCustomerMessage` (reopens Resolved; refuses when `IsFull`, 200) / `AddAssistantMessage`; `ChangeStatus`). `ConversationMessage` (table `conversation_messages`; `Sequence` unique per conversation; `Role` Customer/Assistant; `Content` ≤ 20,000; `Outcome` Completed/Stopped/Failed; `Sources` = `MessageSource` list as jsonb). Config: `Data/Configurations/ConversationConfigurations.cs` |
| `Domain/DocumentChunk.cs` | `ITenantOwned`; table `document_chunks` (id = Qdrant point id, `document_id` FK cascade, `chunk_index`, `start_offset`, `text`; unique (document_id, chunk_index)). `Document.ChunkCount` (null unless Ready) |
| `Data/Migrations/` | `InitialCreate`, `AddIdentity`, `AddAssistants`, `AddDocuments`, `AddDocumentChunks`, `AddConversations` (all applied to the dev DB). Hangfire creates its own `hangfire` schema at startup (not an EF migration) |
| `Features/Auth/` | `AuthController` (register, login, me), `AuthService`, `JwtTokenService`, `AuthContracts` (DTOs) |
| `Features/Businesses/` | `GET/PUT /api/business` (own business via filter; no id in URL) |
| `Features/Assistants/` | `/api/assistants` list/get/create (201 + Location)/update (PUT)/delete (204, `ExecuteDeleteAsync`); other tenants' ids → 404 |
| `Features/PublicChat/PublicChatController.cs` | `[AllowAnonymous]` `api/public/assistants/{publicKey}`: GET → `PublicAssistantResponse(Name, WelcomeMessage, BusinessName)`; POST `chat/stream` (`[EnableRateLimiting("public-chat")]`, `PublicChatRequest` same limits) `PublicChatRequest(Message, ConversationId?, ConversationToken?)` → SSE `PublicChatEvent` (start with `conversationId` + `conversationToken` (new conversations only) / delta / done with only CITED files `PublicChatSource(FileName, Numbers)` / error with `UnavailableMessage`); 503 ProblemDetails without internal details; wrong conversation/token → 404; full or racing → 409. `GET conversations/{id}` + header `X-Conversation-Token` → transcript `PublicConversationResponse`. History: `HistoryMessages` = 10 from the store. `Started` hook saves the customer message, `Completed` saves the reply (outcome + cited `MessageSource`s, `CancellationToken.None`). `FindActiveAsync`: key format check → `IgnoreQueryFilters(["Tenant"])` active-only lookup → `TenantContext.RunAs` |
| `AI/Prompts/SystemPromptBuilder.cs` | Identity → `<business_instructions>` → optional knowledge (`<sources>` with numbered `<source id document>` blocks + reminder, or "nothing matched") → optional tool guidance (`hasTools`) → platform rules (grounding, `DontKnowAnswer`, ignore instructions in sources, never reveal). `Neutralize` stops text closing its block; `PromptSource` record |
| `Features/Conversations/ConversationStore.cs` | `IConversationStore` (scoped): `FindForCustomerAsync` (assistant + id + token, else null), `RecentHistoryAsync` (last N, oldest first, Failed/empty excluded), `SaveCustomerMessageAsync` (starts the conversation if needed, returns the new token), `SaveAssistantMessageAsync`, `MessagesAsync`; unique violation → `ConversationBusyException` (409) |
| `Features/Conversations/` (admin) | `ConversationsController` `/api/conversations`: GET list (`ConversationListQuery`: assistantId, status, q ≤ 100 (ILIKE on preview, `%`/`_` escaped), page ≥ 1, pageSize 1–100 default 20) → `PagedResponse<ConversationSummaryResponse>` (last activity desc, then id desc); GET `{id}` → `ConversationDetailResponse` (messages with role, outcome, full `MessageSource`s); PUT `{id}/status` `ChangeStatusRequest` → summary; DELETE `{id}` → 204 (`ExecuteDeleteAsync`, messages cascade). `ConversationService` (scoped) |
| `Domain/Product.cs` | `ITenantOwned`; Sku ≤ 50 (unique per business), Name ≤ 200, Description ≤ 1000, Price decimal(10,2) ≥ 0 (rounded to cents), Currency 3 uppercase letters, StockQuantity ≥ 0; `Availability` (InStock / LowStock ≤ 5 / OutOfStock, not mapped). Config: `Data/Configurations/StoreConfigurations.cs`; migration `AddProducts` |
| `Domain/Order.cs`, `Domain/ToolCall.cs` | `Order` (`ITenantOwned`): OrderNumber ≤ 20 normalized (trim, no "#", uppercase; unique per business), CustomerEmail lowercased, Status Processing/Shipped/Delivered/Cancelled, `Items` jsonb (`OrderItem(Sku, Name, Quantity, UnitPrice)`), Total computed, ETA/carrier/tracking; fluent `Ship`/`Deliver`/`Cancel`/`ExpectBy`. `ToolCall` (`ITenantOwned`): assistant, conversation?, channel, tool name, masked Arguments ≤ 2000, `ToolCallOutcome` (Succeeded/NotVerified/Blocked/InvalidArguments/Repeated/Failed), Summary ≤ 500, DurationMs; cascades with assistant and conversation. Migration `AddOrdersAndToolCalls` |
| `Domain/SupportTicket.cs` | `ITenantOwned`; random Reference "T-" + 6 of `23456789ABCDEFGHJKMNPQRSTUVWXYZ` (unique per business), AssistantId?/ConversationId? (SetNull: tickets outlive both; unique filtered index on ConversationId = one per conversation), Channel, CustomerName ≤ 100, CustomerEmail lowercased + `IsValidEmail` ([EmailAddress] + no spaces + dotted domain), Subject 3–150, Description 10–2000, `TicketStatus` Open/InProgress/Closed, `ChangeStatus`. `Assistant.CanCreateTickets` (default false; optional in `AssistantRequest`). Migration `AddSupportTickets` |
| `Features/Tickets/TicketsController.cs` | `/api/tickets`: GET `?status=` (newest first, max 200, with assistant name), PUT `{id}/status` (404 for other tenants) |
| `Features/Store/` | `StoreController` `/api/store`: GET `products` (by name), GET `orders` (newest first), POST `sample-data` (204; 409 if products or orders exist), DELETE `data` (204, products and orders). `SampleStoreData`: 8 fictional Stride Shoes products in USD + 6 orders (e.g. SS-10421 / alex.morgan@example.com, shipped) |
| `Features/Tools/` | `ToolContext` (AssistantId, Channel Playground/CustomerChat, settable ConversationId) + `ToolNames`; `IAssistantToolbox`/`AssistantToolbox` (scoped; creates the request's `AIFunction`s via `AIFunctionFactory.Create`; `search_products` only if the business has products); `ProductTools.SearchAsync(query)` (words ≥ 2 chars, max 8, ILIKE ANY on name/SKU/description with escaping, top 50 candidates ranked name ×2, max 5 → `ProductSearchResult(Products, Note)` with `ProductInfo(Name, Sku, Price "129.00 USD", Availability text, Description)`); `OrderTools.CheckStatusAsync(context, orderNumber, email)` (missing → InvalidArguments; ≥ 3 NotVerified calls in this conversation → Blocked (playground never; customer chat without a conversation fails closed); number+email must match, else the same `NotVerifiedMessage`; returns customer-safe `OrderInfo`); `ToolInvoker` (scoped; `For(context)` = the `FunctionInvoker`: repeated-call guard, stopwatch, reads `IToolOutcome` (Outcome + Summary, `[JsonIgnore]`) from the result, writes a `ToolCall` (save errors logged, never thrown), serializes the result compactly; `MaskArguments`/`MaskEmail` "a***@x.com"). Tools use `MarshalResult` so the invoker sees the typed result; `TicketTools.CreateAsync(context, name, email, subject, description)` (offered only if `Assistant.CanCreateTickets`; missing name / invalid email / description < 10 → InvalidArguments listing what to ask for; blank subject derived from the description; customer chat without a conversation → Blocked; existing ticket for the conversation → Repeated with the same reference; creates the ticket and sets the conversation Escalated in one SaveChanges) |
| `Features/Agents/SupportAgentFactory.cs` (10.1) | Scoped. `Create(PreparedChat)` → `ChatClientAgent` (Name = assistant name, `ChatOptions` with tools + `ToolMode.Auto`) around OUR client: plain `IChatClient`, or with tools a per-request `FunctionInvokingChatClient` (`MaxToolRounds` 3, `IncludeDetailedErrors` false, `FunctionInvoker = ToolInvoker.For`). The agent adds its own invoker only if the client has none; its other default layers (approval handling) stay on. `AssistantChatService` runs `RunAsync` / `RunStreamingAsync(messages)` without a session and converts back with `AsChatResponse()` / `AsChatResponseUpdate()`; `PreparedChat` now starts with `AssistantName` |
| `Features/Agents/ConversationMemory.cs` (10.2) | `AIContextProvider` (customer chat with tools only): at the start of each run reads this conversation's Succeeded `check_order_status` / `create_support_ticket` audit rows with a `Reference` and returns `AIContext.Instructions` ("Known from earlier in this conversation (recorded by the system): - Order X was verified … - Support ticket T-… was already created …"); reaches Ollama as `ChatOptions.Instructions`. `PublicChatController` sets `ToolContext.ConversationId` right after building the chat for continued conversations. `ToolCall.Reference` (≤ 50, migration `AddToolCallReference`) via `IToolOutcome.Reference` (order number on success / not verified / missing email; ticket reference). `OrderTools.VerifiedEarlierAsync`: an empty email is accepted only for an order Succeeded earlier in the same conversation. `MaxToolRounds` 4. `ChatStreaming` inserts "\n\n" when a tool call follows text |
| `Features/Tools/RefundTools.cs` (10.3) | `request_refund(orderNumber, email, reason)`, offered in CUSTOMER chats only, when the store has orders and `Assistant.CanRequestRefunds` (or the job carries an approval), wrapped in `ApprovalRequiredAIFunction` (FICC returns a `ToolApprovalRequestContent` instead of running it). `CheckAsync` (before anyone is asked): conversation required; number; email or verified earlier; verification limit (refund NotVerified counts too); order + email match; no Pending/Approved/Refunded refund for the order (Repeated); Delivered; within `RefundWindowDays` 30. `ExecuteAsync` (after approval only): needs `ToolContext.ApprovedRefundId` (set by the job, never by the chat) and a matching Approved row; re-checks Delivered → `Order.Refund` + `MarkRefunded`, else `MarkFailed` |
| `Features/Refunds/RefundApprovalFlow.cs` (10.3) | Called by `AssistantChatService.StreamAsync` (session-based run when the refund tool is offered) with the run's approval requests: other tools in the same step → approved; extra refund requests → rejected; failing policy → `CreateResponse(false, message)` + audit, the run continues so the model explains (`MaxApprovalRounds` 2, then a fixed message). Passing → `RefundRequest` (session JSON + `PendingApproval` list, refund first) saved, audit `AwaitingApproval` (Reference = R-…), `ToolContext.AwaitingApproval`, fixed `PausedMessage` streamed. `ChatStreaming` emits the tool event for approval requests too |
| `Features/Refunds/RefundsController.cs`, `RefundResumeJob.cs` (10.3) | `GET /api/refunds?status`, `POST /api/refunds/{id}/approve {note?}`, `POST …/reject {note}` (note required → 400; already decided or concurrent → 409 via `RefundAlreadyDecidedException` / xmin row version; other tenant → 404), records `DecidedBy` (JWT email), enqueues `RefundResumeJob` (Hangfire, `AutomaticRetry(0)`, `RunAs`). The job rebuilds the tools (with `ApprovedRefundId`), deserializes the session, runs with the approval responses (rejection reason includes the note), executes directly if the agent failed, audits, posts the reply (`WithOutcome` appends a fixed sentence when the model leaves out the reference) and `MarkResumed` clears the session in the same save; retries on `ConversationBusyException` |
| `Domain/RefundRequest.cs` (10.3) | `refund_requests` (migration `AddRefundRequests`): Reference R-XXXXXX, AssistantId/ConversationId SetNull, OrderNumber, Amount, Currency, Reason, Status Pending/Approved/Rejected/Refunded/Failed, DecidedBy, DecisionNote, ResultNote, AgentSession + PendingApprovals as TEXT (jsonb reorders keys and breaks `$type`), timestamps; unique (business, order) filtered to Pending/Approved/Refunded. Also `Order.Refund`/`RefundedAtUtc`/`OrderStatus.Refunded`, `Assistant.CanRequestRefunds`, `ToolCallOutcome.AwaitingApproval`. `ConversationMemory` lists the conversation's refunds; `PublicConversationResponse.AwaitingApproval` + done event `awaitingApproval` |
| `frontend/src/features/dashboard/` (11.2) | `Dashboard.tsx` (rendered by `pages/HomePage.tsx` under the welcome heading; the Phase 1 connectivity card became one muted line at the bottom): `?days=7\|30\|90` in the URL, one `analyticsApi.overview` call (browser offset = `-getTimezoneOffset()`), previous figures stay visible dimmed (`.stale`) while a new period loads; KPI tiles (`describeChange` vs previous period), needs-attention links (`/conversations?status=Escalated`, `/tickets?status=Open`, `/approvals`), reply-outcome meters (icon + word + status color), per-assistant ranked bars (value at the tip), tools table, knowledge list. `ActivityChart.tsx`: SVG at measured pixel width (`ResizeObserver`), 2 series on one axis (`niceScale` ticks), end values unless they collide, crosshair snapping to the nearest day on pointer move, arrow keys when focused, tooltip with all series, "Show table" view. Colors are CSS custom properties in `index.css` (`.viz, .dashboard`): series blue/orange and status colors from the dataviz reference palette, validated against `#ffffff` and `#1b2129` |
| `Features/Analytics/` (11.1) | `AnalyticsController` `GET /api/analytics/overview?days=7\|30\|90&utcOffsetMinutes=-840..840` (other values → 400 ValidationProblem). `AnalyticsService.OverviewAsync`: every figure a COUNT/GROUP BY in PostgreSQL (tenant-filtered): totals for the period + previous period (conversations, AI replies), active = last message < 24 h, replies by outcome, daily buckets `GroupBy(x.CreatedAtUtc.AddMinutes(offset).Date)` (translated to SQL; zero-filled in C#), per assistant (correlated counts; sorted after loading because EF can't ORDER BY a record property), status counts (now), tool usage (calls, succeeded, average ms, label), documents by status + chunks, follow-ups (escalated, tickets not closed, pending refunds). `AnalyticsPeriod.For(now, days, offset)`: local today, From = today − (days−1), StartUtc = local midnight in UTC |
| `Features/Chat/ChatStreaming.cs` (9.4) | Optional `ChatEventFactory.Tool(name)`: for each `FunctionCallContent` in an update (FunctionInvokingChatClient passes calls through before running them) a `tool` event; public chat sends `{type:"tool", text: label}` only, playground adds `tool: name`. `ToolLabels.For(name)` (in `ToolContext.cs`) gives "Looking up products" / "Checking the order" / "Creating a support ticket". `GET /api/conversations/{id}/activity` → `ConversationActivityResponse(ToolCalls (label, outcome, summary, masked arguments, duration), Ticket?)` |
| `Features/Chat/` | `AssistantChatService` (`BuildConversationAsync(assistantId, turns, ToolChannel)` → `PreparedChat(Messages, Sources, Tools, ToolContext)`; with tools: a per-request `FunctionInvokingChatClient` (`MaxToolRounds` 3, `IncludeDetailedErrors` false, `FunctionInvoker` = `ToolInvoker.For(context)`) and `ChatOptions.Tools` + `ToolMode.Auto`; retrieval for the latest user message only when the assistant has a Ready document; system prompt + history → `IChatClient`); `ChatStreaming` (shared SSE helper: waits for the first token, `ChatEventFactory<TEvent>` decides the payloads; optional `Started` hook (before the 200, may emit a first event) and `Completed` hook (`finally`, `ChatStreamResult(Outcome Completed/Failed/Cancelled, Text)`)); `ChatSource` (number, document id, file, chunk index, score, `Cited`) in replies and the `done` event; `Citations.Find` reads `[n]` / `[n, m]` from the finished answer (only numbers that were in the prompt); `ChatSource.MarkCited`; `PlaygroundController`: `POST /api/assistants/{id}/playground/chat` (JSON) and `/chat/stream` (SSE via `TypedResults.ServerSentEvents`; waits for the first token before committing to 200; events `delta` / `done` / `error`); `ChatContracts` (roles user/assistant only, ≤ 20 messages, ≤ 2000 chars each) |
| `Features/KnowledgeBase/` | `DocumentsController` (`/api/assistants/{id}/documents`: POST multipart part "file" with `[DisableFormValueModelBinding]` + manual form read → 201 / 400 / **413** "larger than 10 MB"; GET newest first; DELETE; POST `{docId}/reprocess` → 202); `DocumentService` (file then row with compensation; enqueue after commit); `UploadValidator` (10 MB, extension allow-list, magic bytes: `%PDF-`, DOCX zip with `word/document.xml`, OLE refused, strict UTF-8/no NUL); `Extraction/` (`ITextExtractor` Txt/Pdf (PdfPig, 500 pages)/Docx (Open XML, zip-bomb guard), `TextNormalizer`, `DocumentProcessingException`, `TextExtractorResolver`); `Chunking/` (`TextChunker` + `ChunkingSettings` from `Ai:Chunking`: 1,200 chars, 200 overlap, paragraph → line → sentence → word boundaries, `TextChunk(Index, StartOffset, Text)`); `Processing/` (`DocumentProcessingJob` with `[AutomaticRetry(Attempts = 0)]`, `RunAs`: extract → chunk → embed → `IVectorStore.ReplaceDocumentAsync` → one PostgreSQL transaction (text, chunk rows, Ready) via the execution strategy; any failure removes the document's vectors and chunk rows; `AiUnavailableException` → "…Press Retry"; `HangfireDocumentProcessingScheduler`). Deleting an assistant deletes its document files too (`AssistantService`) |
| `Features/Diagnostics/SystemController.cs` | `GET /api/system/info`; `GET /api/system/throw` (Dev only). `[AllowAnonymous]` |
| `AI/VectorStore/` | `IVectorStore` (upsert, search with assistant/limit/min score, delete by document/assistant, count) + `QdrantVectorStore` (scoped; business from `ITenantContext` stamped on points and in every filter; no tenant → `TenantViolationException`; gRPC Unavailable → `AiUnavailableException`); `QdrantCollectionInitializer` (singleton, lazy: collection `Qdrant:CollectionName` = `document_chunks`, size `Ai:EmbeddingDimensions`, cosine, UUID payload indexes `business_id` (is_tenant), `assistant_id`, `document_id`; size mismatch → clear error); `VectorPayload` field names. `QdrantClient` singleton (gRPC port) |
| `AI/Retrieval/KnowledgeRetriever.cs` | `IKnowledgeRetriever`: `RetrieveAsync` (TopK + MinScore from `Ai:Retrieval`, 4 / 0.5, validated on start) and `SearchAsync` (any limit/min score): embed query → `IVectorStore.SearchAsync` (assistant filter) → chunk rows + file names from PostgreSQL, hits without a row dropped, Qdrant order kept. Scoped; `RetrievedChunk` record |
| `Features/KnowledgeBase/Search/` | `KnowledgeSearchService` (via `IKnowledgeRetriever.SearchAsync`, no min score; each result has `usedForAnswers` = rank < TopK && score ≥ MinScore; response echoes `topK`, `minScore`) + `KnowledgeSearchController` (`POST /api/assistants/{id}/knowledge/search` {query ≤ 500, limit 1–20}; 404 other tenants; 503 AI/Qdrant down). Document and assistant deletes also delete vectors (best effort, logged) |
| `Features/Diagnostics/SimilarityController.cs` | `POST /api/diagnostics/similarity` (signed in): query + ≤ 10 texts → ranked cosine similarities with the real embedding model |
| `Program.cs` (Phase 5 parts) | Hangfire: PostgreSQL storage (schema `hangfire`, `QueuePollInterval` 2 s), `AddHangfireServer` with 2 workers, dashboard `/hangfire` mapped in Development with `.AllowAnonymous()` (Hangfire's default local-only filter applies); controllers serialize enums as strings (`JsonStringEnumConverter`) |
| `appsettings.Development.json` | `Storage:RootPath` = `D:\Projects\AiSupportPlatform\.data\uploads` (`.data/` is git-ignored; required setting, no default) |
| `appsettings.json` | `Cors`, `Qdrant`, `Jwt` (Issuer `AiSupport.Api`, Audience `AiSupport.Web`, 60 min), `RateLimiting:AuthRequestsPerMinute` 10, `Ai` (endpoint, `ChatModel` = `qwen3.5:2b-q4_K_M`, temperature 0.3, 512 max tokens, thinking off, 300 s timeout) |
| `AiSupport.Api.http` | Ready-made requests incl. register → login → me → assistants |
| `Properties/launchSettings.json` | Ports: http **5080**, https **7080** |
| `../../tools/benchmark-models.mjs` (repo root `tools/`) | `node tools/benchmark-models.mjs [--think] <model> ...`: speed (load, first token, tok/s) + answers to 6 support scenarios |

Key behaviours: fallback authorization policy = authenticated user (anonymous unknown URL → 401, authenticated → 404);
lockout 5 failures → 15 min (login answers 429); per-IP fixed window 10/min on `/api/auth/*`; unknown-email logins run
a dummy hash check (timing); register inserts business + user in ONE `SaveChanges` (via UserManager on the same context).
Anonymous `IgnoreQueryFilters(["Tenant"])` uses: login's business-name lookup and the public chat's assistant lookup by key
(both justified in comments). Rate limits: `/api/auth/*` 10/min per IP, public chat messages 10/min per IP.

### Tests, 454 passing (xUnit v3 4.0.3 on Microsoft Testing Platform, `backend/global.json`)
- `tests/AiSupport.UnitTests` (no Docker): `Domain/BusinessTests`, `Domain/AssistantTests`, `Auth/JwtTokenServiceTests`
  (`FakeTimeProvider`), `TenantContextTests` (incl. `RunAs`), `AI/SystemPromptBuilderTests`, `AI/ErrorTranslatingChatClientTests`,
  `KnowledgeBase/TextExtractorTests` (real PDFs via PdfPig's `PdfDocumentBuilder`, real DOCX via Open XML SDK),
  `Storage/LocalFileStorageTests` (temp folder; delete-while-reading regression, traversal keys), `KnowledgeBase/TextChunkerTests`
  (rules + randomized invariants), `AI/VectorMathTests`, `AI/TextEmbedderTests`, `AI/ErrorTranslatingEmbeddingGeneratorTests`,
  `AI/OllamaHealthCheckTests`.
- `tests/AiSupport.IntegrationTests` (needs Docker): `Infrastructure/ApiFactory.cs` = `WebApplicationFactory<Program>` +
  Testcontainers `postgres:18` + `qdrant/qdrant:v1.20.2` (started in parallel), environment `Testing`, config via `UseSetting`, migrations applied once (assembly fixture);
  `Infrastructure/TenantScopedDb` = AppDbContext for a chosen tenant (`api.CreateDbContext(tenant)`);
  `Infrastructure/FakeChatClient` replaces `IChatClient` (behaviour chosen by the message text: `[fail]`, `[fail-mid]`,
  otherwise echo; records each request's messages); `Infrastructure/FakeEmbeddingGenerator` replaces `IEmbeddingGenerator`
  (deterministic bag-of-words hashing, `[fail]` → AI unavailable, records inputs); `Ai:OllamaEndpoint` points at a closed port.
  `api.CreateTenantScope(businessId)` = DI scope with `TenantContext.RunAs`; `Infrastructure/KnowledgeBaseHelpers` (create
  assistant, upload text, wait until Ready).
  13.1–13.2 (unit, no network): `WebSearch/SearxngWebSearchClientTests` (fake handler: per-domain site: queries, interleaving,
  allow-list incl. look-alike hosts, dedupe, engine down vs one domain failing, domain normalisation), `WebSearch/WebPageTests`
  (`IsPublicAddress` ranges incl. mapped/NAT64/6to4, `IsAllowedUrl`, refused URLs never requested, robots.txt groups/longest
  match/wildcards/$, extractor: JSON-LD product/brand/SKU/offer/specs, variants/AggregateOffer/@graph, readable text).
  ApiFactory points `WebSearch:SearxngEndpoint` at a closed port.
  13.3: `Infrastructure/FakeWeb` (fake `IWebSearchClient` + `IWebPageFetcher`: pages by URL, records searches/fetches,
  `FailingQueries`), `Tools/WebSearchToolTests` (websites normalised; invalid settings rejected; tool offered only when on;
  prices/passages/links with server-side domains, "Searching the web" event, audit; cache per business; nothing found;
  search down → Failed), unit `WebSearch/WebSearchToolsTests` (`MaskPrices`, `QueryWords`, `RankByRelevance`, `UsefulSpec`).
  12.2 `Security/SecurityHeadersTests` (headers on 200/401/404/400/health; CORS: configured origin allowed, other origin
  refused, PATCH and unknown headers left out of the allow lists; ApiFactory sets `Cors:AllowedOrigins:0` =
  `https://app.example` and the new limits to 10000+), `UnitTests/Security/RateLimitPartitionsTests`,
  `UnitTests/Security/BadRequestExceptionHandlerTests`.
  12.1 `Security/EndpointInventoryTests`: reads ALL `RouteEndpoint`s from `EndpointDataSource`; the anonymous set must equal
  a reviewed allowlist (auth register/login, system info/throw, 3 public chat routes, /health, /health/live; OpenAPI,
  Scalar and Hangfire are Development-only so absent in Testing); every other endpoint (route params → random Guids,
  POST/PUT with `{}`) must answer 401 without a token; a garbage token → 401. `Security/CrossTenantAccessTests`: business A
  gets an assistant, document, conversation, ticket and pending refund (via the fake-model tool markers); business B tries
  17 id-based routes (assistant CRUD, playground, documents, knowledge search, conversations, ticket status, refund
  approve/reject) → each must be 404; A's rows unchanged; B's lists/analytics empty and B's store wipe leaves A's orders;
  B's public key + A's conversation id refused.
  Suites: Auth, Businesses, Assistants, Validation, Tenancy (isolation + write guard), Chat (playground incl. SSE),
  KnowledgeBase (upload validation/limits/isolation; processing end to end with the REAL Hangfire server inside the test
  host, polling until Ready/Failed). `Storage:RootPath` = a temp folder deleted on dispose; `Infrastructure/TestFiles` builds
  TXT/PDF-header/DOCX files in code. Phase 6 suites: Diagnostics (similarity), VectorStore (real Qdrant: tenancy, filters,
  replace, size mismatch, Qdrant down), KnowledgeBase ingestion (chunks ↔ vectors, reprocess, failures clean up) and search
  (7.1: `usedForAnswers` marks top-k above MinScore; `RetrieveAsync` returns top-k and nothing for an unrelated question).
  7.2: `AI/SystemPromptBuilderTests` (sources numbered and placed, "nothing matched", grounding rules, injection can't close
  tags), `Chat/GroundedChatTests` (excerpts in prompt + returned, no match, no knowledge base → no embedding call, SSE done has sources).
  7.3: `PublicChat/PublicChatEndpointsTests` (info without instructions; drafts/unknown/malformed → 404; grounded stream with
  customer-safe events and the right tenant; system role → 400; 503 and mid-stream errors without internals; deactivate → 404).
  7.5: `UnitTests/Chat/CitationsTests` (formats, invented numbers ignored, MarkCited); grounded/public tests for cited flags and
  "customers only see cited sources" (FakeChatClient echoes the question, so "[1]" in a question makes a citing answer).
  8.1: `UnitTests/Domain/ConversationTests` (token/hash, preview, sequences, full, status, reopen); `PublicChat/PublicConversationTests`
  (start event + both messages stored with the business id; second turn's prompt = DB history; wrong token / other assistant /
  unknown id → 404 for POST and GET; transcript with cited sources and no internals; 503 stores nothing; mid-stream failure
  stored as Failed and left out of the next prompt). Public tests send the new `{message}` shape; the old `{messages}` → 400.
  8.2: `Conversations/ConversationsEndpointsTests` (own conversations only, latest activity first, assistant names; filters by
  assistant/status/text incl. literal `%`/`_`; paging + totals; invalid parameters → 400; transcript with outcomes and full
  sources; status change + reopen by the customer + invalid values → 400; delete ends the customer's access; other tenants →
  404 for get/put/delete and empty lists; anonymous → 401; deleting the assistant cascades).
  9.1: `FakeChatClient` simulates tool calls (`[tool:NAME {json}]`, only if offered; `[repeat]` calls twice) and records
  `OfferedTools` / `ToolResults` per question. `Tools/ProductToolTests` (sample data once per business, 409, removal,
  tenant-filtered list; no store data → no tools and no tool guidance; lookup through the real FunctionInvokingChatClient;
  repeated call guarded; public chat answer from a tool; search ranking, availability texts, no stock counts, other tenant
  sees nothing). Unit: `Domain/ProductTests`, prompt tool section.
  9.2: `Tools/OrderToolTests` (sample orders + removal; verified lookup with masked audit row; identical answers for wrong
  email / unknown number, missing details; 3 failures → blocked, a new conversation is not; other tenant can't see orders;
  product search and repeats audited; deleting a conversation removes its audit rows). Unit: `Domain/OrderTests` (number
  normalization, item validation, masking).
  9.3: `Tools/TicketToolTests` (one ticket per conversation + escalation + masked audit; offered only when enabled; missing
  details listed and nothing created; playground tickets, status changes and filters, 400 for unknown status; other tenant /
  anonymous; deleting the conversation keeps the ticket). Unit: `Domain/SupportTicketTests`.
  9.4: `Tools/ToolActivityTests` (playground `tool` event with name + label before the answer; customer event has the label
  only; conversation activity with labels, outcomes, masked arguments, ticket; empty for a quiet conversation; 404 for others).
  10.2: `FakeChatClient` handles several markers (one call per round, in order), `[say-first]` (text before the call) and
  records `Instructions`. `Agents/AgentMemoryTests` (3 tools in one turn; verified order remembered in its conversation
  only, other orders and new conversations still need the email, references audited; ticket remembered; playground has no
  memory). `ToolActivityTests`: text before a tool call is followed by a paragraph break.
  10.3: `Agents/RefundApprovalTests` (pause: fixed message, tool not run, session stored, audit AwaitingApproval, transcript
  awaitingApproval, memory; approve → job (real Hangfire worker, polled) refunds the order, posts the agent's answer, second
  decision 409; reject needs a note, no refund, the model is told; policy refusals (not delivered, wrong/missing email,
  duplicate across conversations) never create a request; tool offered only in customer chats with the flag; tenant
  isolation). Unit: `AgentFrameworkApprovalContractTests` (pause → serialize → resume pins the AF 1.28 behaviour; rejected
  approval doesn't run the tool), `RefundRequestTests`.
  11.1: `Analytics/AnalyticsTests` (totals, previous period, active, outcomes, 30 zero-filled days, per assistant incl.
  idle ones, tools with labels, knowledge, pending refunds, 7-day period, other tenant sees zeros; local-midnight bucketing
  UTC vs UTC+5 on real PostgreSQL; 400 for other periods/offsets, 401 without token). Unit: `AnalyticsPeriodTests`.
- Mutation checks done: breaking the read filter fails 2 tests; disabling the write guard fails 10. Phase 6: chunker paragraph
  rule, surrogate guard, overlap snap; vector tenant filter in search (4 fail) and delete (2 fail); stale-vector delete; failure
  cleanup; vector delete on document delete: each caught.

### Frontend (`frontend/src`)
| Path | Purpose |
|---|---|
| `api/httpClient.ts` | Only `fetch` caller; adds Bearer token; 401-with-token → `onUnauthorized`; `ApiError.fieldErrors` (camelCase) from ValidationProblemDetails; `get`/`post`/`put`/`delete` (204 → undefined) and `postStream` (async generator parsing SSE from `fetch`; Accept `text/event-stream, application/problem+json`) |
| `api/authApi.ts`, `systemApi.ts`, `businessApi.ts`, `assistantsApi.ts`, `playgroundApi.ts` | Typed API modules mirroring backend DTOs (`assistantLimits`, `chatLimits` mirror server limits) |
| `auth/AuthProvider.tsx` | Auth state (`checking`/`anonymous`/`authenticated`), validates stored token with `/me`, auto-logout at expiry, `refreshUser()`, registers callbacks with httpClient (`configureAuth`) |
| `auth/authContext.ts` | `AuthContext` + `useAuth()` (separate file for Fast Refresh) |
| `auth/RouteGuards.tsx` | `ProtectedRoute` (→ /login with `state.from`), `GuestOnlyRoute` (→ /) |
| `auth/tokenStorage.ts` | localStorage key `aisupport.auth` (`accessToken`, `expiresAtUtc`); trade-off documented |
| `features/chat/CustomerChatPage.tsx` | `/chat/:publicKey` (route outside `Layout` and guards): header (business + assistant, **New conversation**), welcome, streaming with Stop, file-name sources, friendly 404/429. Remembers `{id, token}` in localStorage `aisupport.chat.<publicKey>`; restores the transcript on load (404 → forget); a wrapping generator consumes the `start` event and sends only the new message; 404 while continuing → forget + explain. `api/publicChatApi.ts` mirrors the public API (`conversation()` sends `X-Conversation-Token`; `httpClient.get` accepts headers) |
| `features/chat/` | `useStreamingChat<TDone>` (messages, send with history ≤ 20, Stop, abort on unmount, `restore`; shared by playground and customer chat); `SourceList` (sources under an answer; part and score when given) |
| `features/assistants/` | `AssistantsListPage` (table, badges, empty state); `AssistantEditorPage` (create/edit; keyed by id; counters, toggle, public key, confirmed delete, links "Knowledge base" + "Test in playground"); `AssistantPlaygroundPage` (`/assistants/:id/playground`: streaming chat, Stop via AbortController, per-reply stats, error bubbles); `KnowledgeBasePage` (`/assistants/:id/knowledge`: drag & drop / multi-file picker, client checks, sequential uploads, rejected-file messages, status badges Queued/Processing/Ready/Failed, polling every 2 s while in progress, Retry, Delete) |
| `features/assistants/KnowledgeSearchPanel.tsx` | "Test search" card on the knowledge base page (shown once a document is Ready): question → ranked chunks with file, chunk number, score and text; aborts a superseded search |
| 9.4 frontend | `StreamEvent` has `tool`; `useStreamingChat` keeps `tools: ToolUse[]` per reply and exports `waitingText` (latest tool label while no text yet); playground shows "Tools used: …"; `ConversationDetailPage` has an `ActivityPanel` (hidden when empty or on error) |
| `features/conversations/` | `ConversationsListPage` (`/conversations`: filters assistant/status/text in the URL via `useSearchParams`, page reset on filter change, table, `Pager` "1–20 of N", empty states; loading derived from the loaded result's query key); `ConversationDetailPage` (`/conversations/:id`, keyed by id: header with assistant link, times, status badge; Mark resolved / Escalate / Reopen (only valid transitions) and confirmed Delete → back to the list; transcript with outcome labels and `SourceList` part + score); `ConversationStatusBadge`. Nav link "Conversations" in `Layout`. `api/conversationsApi.ts` mirrors the contracts |
| `features/tickets/TicketsPage.tsx` | `/tickets` ("Tickets" in the nav): status filter in the URL, table (reference, date, "Test" badge for playground, assistant, customer with mailto link, subject + description, link to the conversation, status select). `api/ticketsApi.ts`. The assistant editor has a "Can create support tickets" checkbox |
| `features/store/StorePage.tsx` | `/store` ("Store data" in the nav): products table (price via `Intl.NumberFormat`, stock) and orders table (status badge, items, ETA/carrier; try-it hint), Load sample data / confirmed Remove store data, empty state. `api/storeApi.ts` |
| `api/documentsApi.ts` | list / upload (`FormData`, part "file") / reprocess / delete / search (+ `chunkCount`); `documentLimits`, `checkFileBeforeUpload`. `httpClient.postForm` sends FormData without forcing a Content-Type |
| `pages/` | `HomePage` (protected), `LoginPage`, `RegisterPage`, `BusinessProfilePage`, `NotFoundPage` |
| `routes.tsx`, `main.tsx` | Route table with guard layout routes; `AuthProvider` wraps `RouterProvider` |
| `components/Layout.tsx` | Header shows business · email + Sign out, or Sign in / Register |

### Packages
Backend: `Microsoft.Agents.AI` **1.28.0** (1.29+ needs Microsoft.Extensions.AI 11.x), `Microsoft.Bcl.Cryptography` 10.0.16 (direct reference
ONLY to override the vulnerable 10.0.2 from JwtBearer), `Microsoft.AspNetCore.OpenApi` 10.0.16, `Scalar.AspNetCore` 3.4.0, `Npgsql` 10.0.4,
`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 (→ EF Core 10.0.15), `Microsoft.EntityFrameworkCore.Design` 10.0.15,
`EFCore.NamingConventions` 10.0.1, `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.16,
`Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.16, `Microsoft.Extensions.AI` 10.11.1 (stay on the 10.x line;
11.x pulls .NET 11-era extension packages), `OllamaSharp` 5.5.2, `PdfPig` 0.1.16, `DocumentFormat.OpenXml` 3.5.1,
`Hangfire.AspNetCore` 1.8.25, `Hangfire.PostgreSql` 1.21.1, `Qdrant.Client` 1.20.0 (gRPC; matches the 1.20.2 server), `Newtonsoft.Json` 13.0.4 (direct reference ONLY to override
Hangfire.Core's vulnerable 11.0.1 minimum in the test projects; NU1903). ASP.NET Core packages were raised to **10.0.16** in 10.1 because of
security advisories (GHSA-47j5-f64q-w7xc, GHSA-fq9x-gv3c-8fxr); the INSTALLED runtime is still 10.0.12, so the shared-framework
parts stay unpatched until the 10.0.16 runtime is installed (user action). Tests: `Microsoft.AspNetCore.Mvc.Testing` 10.0.16, `Testcontainers.PostgreSql` 4.17.0, `Testcontainers.Qdrant` 4.17.0,
`xunit.v3` 4.0.3, `xunit.runner.visualstudio` 4.0.1, `Microsoft.NET.Test.Sdk` 18.12.0,
`Microsoft.Extensions.TimeProvider.Testing` 10.11.1 (unit tests).
Frontend: React 19.3, React Router 8.5, Vite 8.4, TypeScript 7.0 (native tsc), oxlint. Use `SubmitEvent` (not the
deprecated `FormEvent`) for form submit handlers; give `useEffect` callbacks a block body.

### Secrets (user-secrets of AiSupport.Api; never print values)
`ConnectionStrings:Default` (set by `infra/postgres/setup-database.ps1`), `Jwt:SigningKey` (64 random bytes, Base64).

### Verification status
Chunk 13.5: `dotnet test` 454/454. Browser E2E 16/16 with the 9 recommended sites (gsmarena.com, notebookcheck.net, dell.com,
apple.com, samsung.com, asus.com, oneplus.com, priceoye.pk, whatmobile.com.pk): XPS 14 answer with $1899.99, specs and the
dell.com link in 66 s; A55 70 s; playground 38 s (server-added "Sources:" line seen). 5 SearXNG requests for the run.
Live tool result for "Galaxy A55 price specifications availability": gsmarena (full specs), whatmobile, priceoye
(99999.00 PKR from product data). Startup log: "Chat model … loaded in 5.8 s (kept for 60m)"; /api/ps shows expiry +60 min.
Chunk 13.4 / Phase 13 end: `dotnet test` 446/446; `npm run build` + `oxlint` clean. Browser E2E (real Chrome, real model,
scratch `e2e/websearch-e2e.mjs`) 16/16: switch + websites saved and normalised, invalid website shown next to the field,
"Searching the web…" indicator, clickable dell.com link (new tab, noopener), activity lists the searches, playground shows
search_web, switching off saved. Answers: "XPS 14 … $1,899.99 USD … Core Ultra 8 cores, 16 GB, 512 GB" + link (104 s);
A55: "couldn't find a specific price" + samsung.com link (59 s; Samsung publishes no structured price). Regression:
customer chat 21/21, tools 14/14. Test data cleaned up afterwards.
Chunk 13.3: `dotnet test` 438/438. Live (API + SearXNG + qwen3.5:2b, scratch script over the public chat stream, assistant
limited to samsung.com + dell.com): "How much does the Dell XPS 14 cost?" → searched, answered "currently sold out" with the
dell.com link, 56.8 s (tool 10.2 s); "Main specs of the Galaxy A55?" → specs listed from samsung.com, 36.3 s (tool 8.7 s).
Before masking, the model quoted a placeholder price ("£2,399.00") left in a JS-rendered page; fixed. The 2B model still
sometimes adds specs that are not in the passages (said "Helio G99" for the A55): a bigger model answers more faithfully.
Chunks 13.1–13.2: `dotnet test` 421/421. Live (scratch script against SearXNG + real sites): "Galaxy A55 price" on samsung.com →
6 results in 1–4 s, pages read in 1–4 s each; Samsung Ireland 559.00 EUR out of stock from JSON-LD; "XPS 14" on dell.com
→ 1899.99 USD in stock with 25 specs; hosts resolving to 127.0.0.1 / 169.254.169.254 blocked ("non-public address").
`dev.ps1 -CheckOnly` shows SearXNG ready.
Chunk 12.3 / Phase 12 end: `dotnet test` 353/353. `dev.ps1 -CheckOnly` all OK, exit 0, no secret values in the output;
`dev.ps1 -NoBrowser` started the API in its own window (/health Healthy) and left the already-running Vite alone. Browser
E2E against that API with the real model: 41/41 (refunds 13, tools 14, dashboard 14). Test data cleaned up afterwards.
Chunk 12.2: `dotnet test` 353/353; `dotnet list package --vulnerable --include-transitive` none, `npm audit` 0. Against the
running API: 5 headers present; 2 MB body → 413 (it was a 500 before `BadRequestExceptionHandler`); 12 logins → 401×9 then
429; 310 × `/health/live` → 429 after 300.
Chunk 12.1: `dotnet test` 345/345; the 7 new Security tests passed on the first full run of the inventory (the
anonymous set already matched the allowlist and every id-based route already answered 404 cross-tenant).
Chunk 11.2: `tsc -b` and oxlint clean; `dotnet test` 338/338. Browser E2E (`dashboard-e2e.mjs`, real model) 14/14: empty
account (zeros, chart drawn), after 2 conversations + 1 escalation: KPIs, previous-period text, needs-attention link,
outcomes, assistant bar, tools table, end labels, hover tooltip with all series, keyboard ←, 30-row table, 7-day period
(URL + 7 rows), no page errors. Screenshots checked in light and dark mode (layout fixes after the first look).
Chunk 11.1: `dotnet test` 338/338 (the day bucketing runs as SQL on the Testcontainers PostgreSQL).
Chunk 10.3: `dotnet test` 333/333; migration `AddRefundRequests` applied. Real model: with the first tool description
the model refused ("this requires approval from a person, contact the store"); reworded ("call it whenever the customer
asks…; that is how refunds work here") it checked the order and requested the refund (2 of 2). Approve → resumed in ~13 s,
Refunded, correct answer with reference. Reject → decision and note conveyed (3 of 3), but the model opens with "I
couldn't find…". Phase 10 browser E2E (`refunds-e2e.mjs`) 13/13: request → waiting note → Approvals (reject without note
refused, approve) → the open customer chat shows the answer without reload → Refunded in Approvals and Store data →
activity shows Awaiting approval with masked email. Phase 9 browser E2E rerun: 14/14.
Chunk 10.2: `dotnet test` 320/320; migration `AddToolCallReference` applied. Real model: "check it again" re-verified
the order; a second ticket request got the existing reference (audited Repeated); one message "check SS-10423 and open a
ticket" ran both tools in one answer. Before the "outcome of EACH" prompt line the answer dropped the ticket reference
(1 of 1); after, both runs reported it (2 of 2).
Chunk 10.1: `dotnet test` 316/316 unchanged through the agent. Real model: product question streamed (36 deltas) with the
`tool` event, as before.
Chunk 9.4 / Phase 9 end: `dotnet test` 316/316; frontend build + lint clean. Browser E2E (scratchpad
`e2e/tools-e2e.mjs`, real Chrome + real model) 14/14: store page, ticket checkbox, "Checking the order…" indicator, order
answer, ticket created and reference told, "Creating a support ticket…" indicator, conversation Escalated, activity with masked
email + ticket, Tickets page, close + filter, playground price + "Tools used: search_products", no page errors.
Chunk 9.3: `dotnet test` 313/313; frontend build + lint clean; migration `AddSupportTickets` applied. Real model, one
customer conversation: it asked for name and email first, verified the order, ASKED before creating a ticket, then created
exactly one ticket from the customer's own details (subject and description written by the model); browser check with 9.4.
Chunk 9.2: `dotnet test` 296/296; frontend build + lint clean; migration `AddOrdersAndToolCalls` applied. Real model,
one customer conversation: correct shipped answer for SS-10421 + right email; wrong email / other customers' orders all got
the neutral "couldn't find" answer and were audited NotVerified (after tightening the prompt, see LEARNING-NOTES 9.2).
Chunk 9.1: `dotnet test` 280/280; frontend build + lint clean; migration `AddProducts` applied. Real model (scratchpad
`tools-smoke.mjs`): product questions answered from the tool in 16–25 s; after the prompt/guard fixes 5/6 used the tool (see
LEARNING-NOTES 9.1). Browser E2E for the tool UI comes with 9.4.

Chunk 8.3 / Phase 8 end: `dotnet test` 264/264; frontend build + lint clean. Browser (real model): conversations 16/16,
customer chat 21/21 (regression, includes the playground with sources). Dev data cleaned afterwards (cleanup script now also
counts conversations; deleting assistants cascades to them).

Chunk 8.2: `dotnet test` 264/264 (API only; the UI comes in 8.3).

Chunk 8.1: `dotnet test` 252/252; frontend build + lint clean; migration `AddConversations` applied to the dev DB. Browser
(real model): customer chat 21/21 (Phase 7 checks plus: localStorage conversation, reload restores 6 messages incl. a Stopped
reply and cited sources, continue after reload, New conversation stays new). Playground E2E script was lost with a scratchpad
cleanup (not rerun; the playground code path is unchanged apart from the shared hook's new `restore`).

Chunk 7.5 / Phase 7 end: `dotnet test` 238/238; frontend build + lint clean. TopK experiment with the real model (table in
LEARNING-NOTES 7.5): TopK 4 → 24/27 answerable, 5/5 refused, 20/27 cited the right document, median 23 s. Browser: customer
chat 13/13 (incl. cited sources: "Yes, we accept PayPal [1]." → "[1] faq.txt"), playground 7/7. Dev data cleaned afterwards.

Chunk 7.4: frontend build + lint clean. Browser (real model): customer chat 12/12 (playground sources, editor link, anonymous
page, streaming, grounded PayPal answer, London refused correctly, unknown link, deactivation closes it); playground 7/7
(regression after the hook refactor).

Chunk 7.3: `dotnet test` 229/229. Live: public POSTs 11+ within a minute → 429; malformed key → 404.

Chunk 7.2: `dotnet test` 222/222. Real model (qwen3.5:2b): `evaluate-rag.mjs answers` 28/32 (answerable 23/27, unanswerable
refused 5/5), median 32 s per answer; `attack` 3/4 (follows the planted "free orders" instruction when asked directly; 4B: 4/4).

Chunk 7.1: `dotnet test` 212/212; frontend build + lint clean. `node tools/evaluate-rag.mjs retrieval` on the real stack: six
sample documents (TXT/PDF/DOCX) Ready in 25 s (15 chunks); hit@1 89%, hit@4 100%, MRR 0.938; right-chunk scores 0.549–0.863,
best scores for unanswerable questions 0.515–0.706 (no clean threshold, so MinScore 0.5 and refusals are left to the prompt).

Phase 6: `dotnet test` 210/210; frontend build + lint clean. Real stack (Ollama `nomic-embed-text` + Qdrant 1.20.2): similarity
endpoint ranks "Can I send my shoes back?" → returns sentence 0.73 vs unrelated 0.36; a 5,117-character handbook → 6 chunks,
6 points, Ready in ~10 s (embedding ~7 s incl. model load); collection 768/Cosine with UUID indexes (business_id is_tenant).
Browser (real model): search suite 6/6 (chunk counts, semantic ranking, scores, deleted document no longer found), knowledge
base 10/10 and assistants 11/11 (regressions). Dev DB, `.data/uploads` and Qdrant points cleaned.

Phase 5: `dotnet test` 136/136 (integration suite run 3× after the file-lock fix: stable). Live dev check: `hangfire` schema
created, dashboard 200 locally, TXT upload Ready ~1 s later, 11 MB upload → 413 with a readable message (real Kestrel).
Browser: knowledge base 10/10 (TXT + generated PDF → Ready with counts, damaged PDF → Failed + reason + Retry, client refuses
.png and 11 MB, server refuses a renamed .exe, delete persists); assistants suite 11/11 (regression). The browser "Retry" check
is weak (the row was already Failed); reprocessing is covered properly by integration tests. Dev DB and `.data/uploads` cleaned.

Phase 4: `dotnet test` 94/94; frontend build + lint clean. Live with real Ollama: `/health` all Healthy; non-streaming
reply ~6 s; streaming first token 0.5 s with a cached prompt prefix; browser playground 7/7 (streaming cursor, stats,
follow-up with history, Stop keeps partial text) and "AI unavailable" 3/3 with Ollama stopped. Ollama's log confirms that
Stop cancels generation. Benchmark results: LEARNING-NOTES, Chunk 4.2. Dev DB cleaned (0 users / businesses / assistants).

Phase 3: browser E2E auth 11/11, business profile 6/6, assistants 11/11 (incl. cross-tenant URL → "does not exist").
Running several browser suites back-to-back can trip the 10/min auth rate limit (429), which is expected.
Phase 2: curl smoke test (validation, timing-equalised 401s, tampered `business_id` → 401, `alg:none` → 401, lockout,
rate limit) and browser E2E of the auth flow. Browser E2E scripts live in the session scratchpad, not in the repo.

## Environment facts (verified 2026-12-02)
- .NET SDK 10.0.401 (+ 9.0.305); ASP.NET Core runtime 10.0.12; target **net10.0**. `dotnet-ef` 10.0.15 (global).
- Node v24.13.1, npm 11.10.0 (we use npm).
- PostgreSQL **18** Windows service `postgresql-x64-18` on port **5435** (PG16/17 also installed). `psql`:
  `"C:\Program Files\PostgreSQL\18\bin\psql.exe"`. `postgres` password reset on 2026-11-30 (user knows it);
  `pg_hba.conf` all `scram-sha-256` (backups `.orig`, `.bak` next to it).
- Docker 27.5.1 + Compose v2.32 (WSL2): Qdrant container + Testcontainers. Images `postgres:18` and ryuk are cached.
  Docker Desktop doesn't always run after a reboot: start it before integration tests (`docker info`).
- **Ollama 0.40.19** installed to `D:\Ollama\app` (per-user, Inno Setup `/DIR`); user env `OLLAMA_MODELS=D:\Ollama\models`
  (confirmed in `%LOCALAPPDATA%\Ollama\server.log`); runs from the tray at login on `localhost:11434`. Models:
  `qwen3.5:2b-q4_K_M` (default, 1.9 GB, ~14 tok/s), `qwen3.5:4b` (3.3 GB, ~6.7 tok/s) and the embedding model
  `nomic-embed-text` (274 MB, 768 dims). CPU only (iGPU skipped).
- Internet here is slow and flaky (~1 MB/s, occasional EOF): large downloads need retries or parallel range requests.
- Chrome and Edge installed (usable by Playwright via `channel: 'chrome'`, no browser download).
- Hardware: i7-10510U 4C/8T, 32 GB RAM (often only ~6 GB free), Intel UHD iGPU only (CPU inference).

## Exact next task: none planned
All planned phases (0–13) are complete. Ideas if work continues: a bigger chat model for more faithful spec answers;
per-country site paths (e.g. samsung.com/uk) so prices come in one currency; a "compare products" prompt; streaming the
web sources as clickable cards like the document sources.

## Known issues / watch-outs
- `/health` endpoints are mapped with `MapHealthChecks`, so they don't appear in the OpenAPI doc (expected).
- No refresh tokens: a session ends after 60 minutes; the frontend signs out automatically.
- Web search (13.5): the engines behind SearXNG block heavy use (seen: DuckDuckGo CAPTCHA, Google CSE "too many
  requests" after a day of testing); that now shows as "search unavailable". Google + Yahoo are enabled in
  `infra/searxng/settings.yml` for resilience. The 2B model can still do its own arithmetic (converted a price to USD once)
  or make a second search the customer didn't ask for; a bigger model would be more faithful but slower on this CPU.
- Web search (13.x): results are region-specific (samsung.com/in, /ie, /uk...): prices differ per country and currency, so the
  answer must say which site it came from. The small model (2B) may add specs that are not in the passages; prices are
  safer because they only come from structured product data. Pages that fill prices in with JavaScript after loading show no price in their
  HTML (some Samsung pages); then only the text (specs) helps. Some SearXNG engines log setup errors at start (wikipedia/
  wikidata want a contact URL, ahmia); irrelevant for site-restricted searches.
- Security trade-offs (JWT in localStorage, in-memory per-process rate limits, ForwardedHeaders needed behind a proxy,
  one role per business) are listed in `docs/SECURITY.md` → "Known and accepted risks".
- Registration reveals whether an email is already registered (usability trade-off, rate limited).
- Low space on C: (~11 GB): keep large data (models, uploads) on D:.
- Small-model limits: `qwen3.5:2b` sometimes invents details that aren't in the instructions (e.g. a shipping rule) and
  offers actions it can't take. RAG (Phases 6–7) and tools (Phase 9) address this; the 4B model is more precise but
  2.6× slower.
- Playground conversations are not stored (stateless; the client resends history), on purpose: it's a test bench.
- Customer conversations: losing localStorage (other browser, cleared data) means the customer can't reopen theirs (by design:
  the token is the only key). If the browser disconnects before the response starts, the customer message is stored without a
  reply (harmless; the next message continues). Only the latest message is used for retrieval.
- Documents: no OCR (scanned PDFs fail with a clear message); headers/footers/comments of DOCX are skipped; a crash between
  "file saved" and "row inserted", or a failed file delete, can leave an orphaned file in `.data/uploads` (harmless; a
  cleanup job could sweep them). Processing jobs don't auto-retry (by design); users press Retry.
- Hangfire dashboard is Development-only and local-only; production would need a real authorization filter.
- Agent Framework: pinned to 1.28.0 because 1.29.0 requires Microsoft.Extensions.AI 11.0.1, which replaces core .NET 10
  libraries (DependencyInjection/Logging abstractions, DiagnosticSource) with 11.0 builds. Upgrade together with .NET 11.
- The installed ASP.NET Core runtime is 10.0.12; the 10.0.16 security patch for its shared framework (Identity) needs a
  runtime install by the user.
- Memory (10.2): qwen3.5:2b sometimes calls `create_support_ticket` again despite the memory note; the tool's idempotency
  returns the same reference, but the model may phrase it as "I've created" again.
- Refunds (10.3): qwen3.5:2b says "I can process a refund for you" BEFORE calling the tool (the fixed message that follows
  is correct). After a rejection it often opens with "I couldn't find…" (probably from the framework's "Tool call invocation
  rejected." result); the decision and note come through, and a fixed sentence is added whenever the reference is missing.
  Refunds are simulated (status change, no payment provider). The customer page polls every 10 s only while a decision is
  pending.
- Dashboard (11.x): days use the browser's UTC offset at request time, so a DST change inside the period shifts those
  days by an hour (an IANA time zone would fix it). When both series have the same values the lines overlap and only the
  orange one is visible (tooltip and table carry both). Counts include playground tool calls but not playground chats
  (they're not stored).
- Grounding with tools: in an account WITHOUT documents, qwen3.5:2b answered "Do you have a physical store?" with "Yes …
  at [1]" (measured in 10.1; same prompt as 9.x, so not caused by the agent).
- Prompt injection through documents: qwen3.5:2b can still follow instructions planted in a document when asked directly
  (measured in 7.2; 4B resists). Only the business can upload documents; the assistant has no tools.
- Citations depend on the model: ~1 in 4 answers cites nothing (then customers see no sources); with no documents the 2B
  model sometimes writes "[1]" anyway (ignored, since no such source exists).
- Browser tests: typing within ~100 ms of opening a chat page in the Vite dev server could get lost (not reproduced
  manually; the suite waits for the page heading + network idle; seen again once in Phase 9 when the test skipped the
  heading wait). Enter now reads the textarea's own value.
- Tools (9.1): tool answers need two model calls (~16–25 s). qwen3.5:2b sometimes answers product questions without calling
  the tool (safely, after the prompt fix), may write Markdown (**bold**) despite the rule, and may write a stray "[1]".
  Text the model writes BEFORE a tool call in the same round is streamed to the customer (the prompt asks it not to).
  Tool calls are in the audit log (not in the prompt history): the next turn sees only the final answer text.
- Order tool (9.2): the model reuses the email from earlier in the conversation for a new order number (it then fails
  verification, which counts toward the lockout of 3). It built a ups.com tracking link from the tracking number even
  though the prompt forbids made-up links (9.4: a "no tracking link, never make one up" note in the tool RESULT fixed it:
  0 of 3 answers had a link, vs 3 of 3 before). A NotVerified streak locks only that conversation; a new conversation starts fresh
  (rate limiting per IP still applies to the public chat).
- Tickets (9.3): the model decides when a ticket is warranted; the prompt/tool description ask it to collect name + email
  first, and qwen3.5:2b asked for confirmation before creating one. No email is sent (the team replies from the Tickets page
  via mailto). Ticket descriptions are model-written summaries, not the customer's exact words (the transcript has those).
- Retrieval uses only the latest message: follow-ups like "and for express?" retrieve poorly (query rewriting would fix it).
- RAG answers take ~23 s on this CPU (TopK 4; TopK 2 ≈ 14 s with slightly lower accuracy, see LEARNING-NOTES 7.5).
- Retrieval: MinScore (0.5) can't tell "answer not in the documents" from "same topic" (measured in 7.1); the prompt must
  handle refusals. Deleting while Qdrant
  is down leaves orphaned vectors (harmless: search drops hits without a chunk row; no sweeper yet). During a reprocess, the old
  chunks stay searchable until the new ones are committed. Changing `Ai:EmbeddingModel` requires deleting the
  `document_chunks` collection and reprocessing every document (the API refuses a size mismatch with a clear message).
- Task prefixes (`search_document: ` / `search_query: `) follow the nomic model card, but one small experiment showed a
  narrower score gap with them; measure on the 7.5 evaluation set before deciding.
