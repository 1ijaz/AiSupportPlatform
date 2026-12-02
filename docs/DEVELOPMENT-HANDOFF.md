# Development Handoff

_Read this first when starting a fresh Claude Code session._

**Last updated:** 2026-12-02 · **Last completed chunk:** 4.7 (Phase 4 done) · **Next chunk:** 5.1 (awaiting approval)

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
Stop cancels generation inside Ollama. No documents/RAG yet; conversations are not stored yet.

Git: 1.1 `b12e3e3`, 1.2 `8a348e3`, 1.3 `5a61e79`, 1.4 `f494991`, 2.1 `cc595ab`, 2.2 `d22ed00`, 2.3 `f0cea1d`,
2.4 `47835cb`, 2.5 `725d4ac`, 3.1 `6605047`, 3.2 `447a8b9`, 3.3 `6cfd0c8`, 3.4 `5c4a341`. Phase 4 is three grouped
commits (4.1+4.2 Ollama setup and model choice; 4.3–4.6 backend AI integration; 4.7 frontend playground + docs), because
those chunks were developed in parallel while models downloaded and touched the same files.

### Backend (`backend/src/AiSupport.Api`)
| Path | Purpose |
|---|---|
| `Program.cs` | DI + pipeline. Order: HttpLogging → ExceptionHandler → StatusCodePages → (dev) OpenAPI/Scalar → HttpsRedirection → CORS → Authentication → Authorization → RateLimiter → controllers/health |
| `Common/Errors/` | Handlers in registration order: `DomainValidationExceptionHandler` (→ 400), `AiUnavailableExceptionHandler` (→ 503), `GlobalExceptionHandler` (→ 500, message only in Dev; client cancel → 499). All write via `ProblemDetailsResponses.WriteAsync`, which falls back to raw JSON when the Accept header excludes JSON (e.g. SSE requests) |
| `Common/Configuration/` | `CorsSettings`, `QdrantSettings`, `JwtSettings` (options pattern, validated on start) |
| `Common/Health/` | `PostgresHealthCheck`, `QdrantHealthCheck`, JSON `HealthResponseWriter`; `/health` (readiness) and `/health/live` |
| `Common/Auth/AppClaimTypes.cs` | Custom claim name `business_id` |
| `Common/Tenancy/` | `ITenantContext` + `HttpTenantContext` (from JWT; null when missing/invalid); `ITenantOwned` marker; `TenantViolationException` |
| `Common/OpenApi/BearerSecuritySchemeTransformer.cs` | Bearer scheme in OpenAPI → auth box in Scalar |
| `AI/` | `AiSettings` (`Ai` section); `AiServiceRegistration` (the only place creating `OllamaApiClient`; pipeline `UseLogging` → `ErrorTranslatingChatClient` → Ollama; `CreateChatOptions`: temperature, max tokens, `Reasoning.Effort = None` = thinking off); `OllamaHealthCheck` (Degraded when down / model not pulled); `AiUnavailableException`; `Prompts/SystemPromptBuilder` (identity → `<business_instructions>` → platform rules) |
| `Domain/Business.cs`, `Domain/AppUser.cs` | Tenant entity (name invariants); `AppUser : IdentityUser<Guid>` with required `BusinessId` |
| `Domain/Assistant.cs` | `ITenantOwned`; Name 2–100, Description ≤500 (blank → null), WelcomeMessage ≤500, SystemInstructions ≤4000, `IsActive` (new = draft), `PublicKey` (22-char Base64Url, unique), Created/UpdatedAtUtc. Validates everything, then assigns |
| `Domain/DomainText.cs`, `DomainValidationException.cs` | Trim-then-validate helpers; exception carries the request field name |
| `Data/AppDbContext.cs` | `IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>`; named `"Tenant"` query filter on `Business` and every `ITenantOwned`; `SaveChanges` overrides run `ApplyTenantRules()` (stamp BusinessId on insert; throw on no tenant / other tenant / moved row) |
| `Data/Configurations/` | `BusinessConfiguration`, `AssistantConfiguration`, `IdentityConfigurations` (tables `users`, `roles`, ...; unique `ix_users_normalized_email`) |
| `Data/Migrations/` | `InitialCreate`, `AddIdentity`, `AddAssistants` (all applied to the dev DB) |
| `Features/Auth/` | `AuthController` (register, login, me), `AuthService`, `JwtTokenService`, `AuthContracts` (DTOs) |
| `Features/Businesses/` | `GET/PUT /api/business` (own business via filter; no id in URL) |
| `Features/Assistants/` | `/api/assistants` list/get/create (201 + Location)/update (PUT)/delete (204, `ExecuteDeleteAsync`); other tenants' ids → 404 |
| `Features/Chat/` | `AssistantChatService` (system prompt + history → `IChatClient`); `PlaygroundController`: `POST /api/assistants/{id}/playground/chat` (JSON) and `/chat/stream` (SSE via `TypedResults.ServerSentEvents`; waits for the first token before committing to 200; events `delta` / `done` / `error`); `ChatContracts` (roles user/assistant only, ≤ 20 messages, ≤ 2000 chars each) |
| `Features/Diagnostics/SystemController.cs` | `GET /api/system/info`; `GET /api/system/throw` (Dev only). `[AllowAnonymous]` |
| `appsettings.json` | `Cors`, `Qdrant`, `Jwt` (Issuer `AiSupport.Api`, Audience `AiSupport.Web`, 60 min), `RateLimiting:AuthRequestsPerMinute` 10, `Ai` (endpoint, `ChatModel` = `qwen3.5:2b-q4_K_M`, temperature 0.3, 512 max tokens, thinking off, 300 s timeout) |
| `AiSupport.Api.http` | Ready-made requests incl. register → login → me → assistants |
| `Properties/launchSettings.json` | Ports: http **5080**, https **7080** |
| `../../tools/benchmark-models.mjs` (repo root `tools/`) | `node tools/benchmark-models.mjs [--think] <model> ...`: speed (load, first token, tok/s) + answers to 6 support scenarios |

Key behaviours: fallback authorization policy = authenticated user (anonymous unknown URL → 401, authenticated → 404);
lockout 5 failures → 15 min (login answers 429); per-IP fixed window 10/min on `/api/auth/*`; unknown-email logins run
a dummy hash check (timing); register inserts business + user in ONE `SaveChanges` (via UserManager on the same context).
Login's business-name lookup is the only `IgnoreQueryFilters(["Tenant"])` (anonymous request, justified in a comment).

### Tests, 94 passing (xUnit v3 4.0.3 on Microsoft Testing Platform, `backend/global.json`)
- `tests/AiSupport.UnitTests` (no Docker): `Domain/BusinessTests`, `Domain/AssistantTests`, `Auth/JwtTokenServiceTests`
  (`FakeTimeProvider`), `HttpTenantContextTests`, `AI/SystemPromptBuilderTests`, `AI/ErrorTranslatingChatClientTests`.
- `tests/AiSupport.IntegrationTests` (needs Docker): `Infrastructure/ApiFactory.cs` = `WebApplicationFactory<Program>` +
  Testcontainers `postgres:18`, environment `Testing`, config via `UseSetting`, migrations applied once (assembly fixture);
  `Infrastructure/TenantScopedDb` = AppDbContext for a chosen tenant (`api.CreateDbContext(tenant)`);
  `Infrastructure/FakeChatClient` replaces `IChatClient` (behaviour chosen by the message text: `[fail]`, `[fail-mid]`,
  otherwise echo; records each request's messages), and `Ai:OllamaEndpoint` points at a closed port.
  Suites: Auth, Businesses, Assistants, Validation, Tenancy (isolation + write guard), Chat (playground incl. SSE).
- Mutation checks done: breaking the read filter fails 2 tests; disabling the write guard fails 10.

### Frontend (`frontend/src`)
| Path | Purpose |
|---|---|
| `api/httpClient.ts` | Only `fetch` caller; adds Bearer token; 401-with-token → `onUnauthorized`; `ApiError.fieldErrors` (camelCase) from ValidationProblemDetails; `get`/`post`/`put`/`delete` (204 → undefined) and `postStream` (async generator parsing SSE from `fetch`; Accept `text/event-stream, application/problem+json`) |
| `api/authApi.ts`, `systemApi.ts`, `businessApi.ts`, `assistantsApi.ts`, `playgroundApi.ts` | Typed API modules mirroring backend DTOs (`assistantLimits`, `chatLimits` mirror server limits) |
| `auth/AuthProvider.tsx` | Auth state (`checking`/`anonymous`/`authenticated`), validates stored token with `/me`, auto-logout at expiry, `refreshUser()`, registers callbacks with httpClient (`configureAuth`) |
| `auth/authContext.ts` | `AuthContext` + `useAuth()` (separate file for Fast Refresh) |
| `auth/RouteGuards.tsx` | `ProtectedRoute` (→ /login with `state.from`), `GuestOnlyRoute` (→ /) |
| `auth/tokenStorage.ts` | localStorage key `aisupport.auth` (`accessToken`, `expiresAtUtc`); trade-off documented |
| `features/assistants/` | `AssistantsListPage` (table, badges, empty state); `AssistantEditorPage` (create/edit; keyed by id; counters, toggle, public key, confirmed delete, "Test in playground"); `AssistantPlaygroundPage` (`/assistants/:id/playground`: streaming chat, Stop via AbortController, per-reply stats, error bubbles) |
| `pages/` | `HomePage` (protected), `LoginPage`, `RegisterPage`, `BusinessProfilePage`, `NotFoundPage` |
| `routes.tsx`, `main.tsx` | Route table with guard layout routes; `AuthProvider` wraps `RouterProvider` |
| `components/Layout.tsx` | Header shows business · email + Sign out, or Sign in / Register |

### Packages
Backend: `Microsoft.AspNetCore.OpenApi` 10.0.12, `Scalar.AspNetCore` 3.4.0, `Npgsql` 10.0.4,
`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 (→ EF Core 10.0.15), `Microsoft.EntityFrameworkCore.Design` 10.0.15,
`EFCore.NamingConventions` 10.0.1, `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.12,
`Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.12, `Microsoft.Extensions.AI` 10.11.1 (stay on the 10.x line;
11.x pulls .NET 11-era extension packages), `OllamaSharp` 5.5.2. ASP.NET Core packages are pinned to **10.0.12** to match
the installed runtime. Tests: `Microsoft.AspNetCore.Mvc.Testing` 10.0.12, `Testcontainers.PostgreSql` 4.17.0,
`xunit.v3` 4.0.3, `xunit.runner.visualstudio` 4.0.1, `Microsoft.NET.Test.Sdk` 18.12.0,
`Microsoft.Extensions.TimeProvider.Testing` 10.11.1 (unit tests).
Frontend: React 19.3, React Router 8.5, Vite 8.4, TypeScript 7.0 (native tsc), oxlint. Use `SubmitEvent` (not the
deprecated `FormEvent`) for form submit handlers; give `useEffect` callbacks a block body.

### Secrets (user-secrets of AiSupport.Api; never print values)
`ConnectionStrings:Default` (set by `infra/postgres/setup-database.ps1`), `Jwt:SigningKey` (64 random bytes, Base64).

### Verification status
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
  `qwen3.5:2b-q4_K_M` (default, 1.9 GB, ~14 tok/s) and `qwen3.5:4b` (3.3 GB, ~6.7 tok/s). CPU only (iGPU skipped).
- Internet here is slow and flaky (~1 MB/s, occasional EOF): large downloads need retries or parallel range requests.
- Chrome and Edge installed (usable by Playwright via `channel: 'chrome'`, no browser download).
- Hardware: i7-10510U 4C/8T, 32 GB RAM (often only ~6 GB free), Intel UHD iGPU only (CPU inference).

## Exact next task: Chunk 5.1 (Document entity + upload API)
1. `Domain/Document` (`ITenantOwned`): AssistantId (FK; decide cascade vs restrict and explain), original file name,
   content type, size, stored file name (generated), status (Uploaded / Processing / Ready / Failed), error, timestamps.
2. Local file storage behind `IFileStorage` (folder on D: from configuration, outside the web root, generated names,
   per-business sub-folders); never trust the client's file name.
3. `POST /api/assistants/{id}/documents` (multipart): validate extension + content type + **magic bytes** (PDF `%PDF`,
   DOCX = ZIP `PK`), size limit (e.g. 10 MB via `[RequestSizeLimit]` + form limits); list + delete endpoints.
4. Migration; integration tests (upload/list/delete, wrong type, too big, spoofed extension, other tenant → 404).
5. Explain: why files aren't stored in the database, upload security, multipart/form-data. Update docs.

## Known issues / watch-outs
- `/health` endpoints are mapped with `MapHealthChecks`, so they don't appear in the OpenAPI doc (expected).
- No refresh tokens: a session ends after 60 minutes; the frontend signs out automatically.
- Registration reveals whether an email is already registered (usability trade-off, rate limited).
- Low space on C: (~11 GB): keep large data (models, uploads) on D:.
- Small-model limits: `qwen3.5:2b` sometimes invents details that aren't in the instructions (e.g. a shipping rule) and
  offers actions it can't take. RAG (Phases 6–7) and tools (Phase 9) address this; the 4B model is more precise but
  2.6× slower.
- Playground conversations are not stored (stateless; the client resends history). Persistence comes with Conversations.
- Verify current stable versions of Qdrant.Client, Hangfire.PostgreSql and Microsoft Agent Framework when each is introduced.
