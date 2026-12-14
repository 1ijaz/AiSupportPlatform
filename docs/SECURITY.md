# Security

This file records the security review from Chunk 12.2: what protects the platform, what the review changed, how each
protection is tested, and the risks that are known and accepted for a learning project. Read it before deploying the
app anywhere other than your own machine.

## Threat model in one paragraph

Many businesses (tenants) share one API and one database. Business staff sign in with email and password and manage
their assistants, documents, conversations, tickets and refunds. Customers are anonymous: they chat through a public
link, and the AI model reads text that customers and documents provide. The main risks are: one business seeing or
changing another's data; anonymous callers reaching admin endpoints; customers or document text steering the AI into
doing something it shouldn't (prompt injection); hostile uploads; abuse of expensive endpoints; and browser-based attacks
on the frontend.

## Protections

| Area | Protection | Where | Tested by |
|---|---|---|---|
| Authentication | JWT (HMAC-SHA256, 60 min, 30 s clock skew, key ≥ 32 bytes checked at startup). Passwords hashed with ASP.NET Core Identity's PBKDF2 hasher. Account locks for 15 min after repeated failed logins; the same "Invalid email or password" for unknown emails and wrong passwords, and the same time taken (a dummy hash is checked for unknown emails) | `Features/Auth/`, `Program.cs` | `Auth/AuthEndpointsTests`, `UnitTests/Auth/JwtTokenServiceTests` |
| Authorization default | Fallback policy = "signed in". Anonymous endpoints opt out explicitly and are pinned to a reviewed allowlist | `Program.cs`, `[AllowAnonymous]` | `Security/EndpointInventoryTests` (every other endpoint → 401) |
| Tenant isolation | Business id comes only from the token. EF Core global query filter on every `ITenantOwned` entity (no tenant → no rows); `SaveChanges` refuses writes for another tenant; Qdrant searches always filter by business; background jobs run as one tenant (`TenantContext.RunAs`) | `Data/AppDbContext.cs`, `Common/Tenancy/` | `Tenancy/*`, `Security/CrossTenantAccessTests` (17 id routes → 404, data unchanged), `VectorStore/*` |
| Public chat | Assistant reached by an unguessable public key; a conversation is reopened only with its access token (stored as a SHA-256 hash). Drafts and deactivated assistants → 404. The DTO never contains system instructions | `Features/PublicChat/` | `PublicChat/*`, `Security/CrossTenantAccessTests` |
| Prompt injection | Business instructions and document excerpts are wrapped in tags that text inside can't close (`Neutralize`); the rules say sources and tool results are data, not instructions; customer text stays in the user role. Tools get business, assistant and conversation from the server, never from the model; order lookups need number + email (3 misses lock out); write tools are opt-in per assistant; a refund is only ever *requested*: a person approves it | `AI/Prompts/SystemPromptBuilder.cs`, `Features/Tools/`, `Features/Refunds/` | `UnitTests/AI/SystemPromptBuilderTests`, `Tools/*`, `Agents/RefundApprovalTests` |
| Uploads | 10 MB limit (413), `.txt/.pdf/.docx` only, checked by magic bytes (client Content-Type ignored), display name stripped of paths and control characters, stored outside the web root under generated per-business keys with a path-traversal guard; extraction limits (pages, characters, zip-bomb guard) | `Features/KnowledgeBase/`, `Common/Storage/` | `KnowledgeBase/DocumentEndpointsTests`, `UnitTests/Storage/*`, `UnitTests/KnowledgeBase/TextExtractorTests` |
| Rate limits (12.2: global + playground) | Auth: 10/min per IP. Public chat: 10/min per IP. Playground: 20/min per user. Every request: 300/min per user (signed in) or per IP. Rejections → 429 | `Program.cs`, `Common/Security/RateLimitPartitions.cs` | `UnitTests/Security/RateLimitPartitionsTests`; 429s checked against the running app |
| Request size (12.2) | Kestrel's body limit lowered from ~28.6 MB to 1 MB; the upload endpoint sets its own 10 MB + 64 KB | `Program.cs` | `UnitTests/Security/BadRequestExceptionHandlerTests` (413, not 500); checked against the running app (Kestrel only; the test server doesn't enforce it) |
| Browser headers (12.2) | `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'`, `Referrer-Policy: no-referrer`, `Cross-Origin-Resource-Policy: same-origin` on every API response (errors included); HSTS outside Development | `Common/Security/SecurityHeadersMiddleware.cs` | `Security/SecurityHeadersTests` |
| CORS (12.2: tightened) | Only origins from `Cors:AllowedOrigins` (validated at startup; none in production by default); only GET/POST/PUT/DELETE and the headers the frontend sends; no credentials (the JWT is a header, not a cookie) | `Program.cs` | `Security/SecurityHeadersTests` |
| Web fetching (Phase 13) | SSRF guard: http/https on default ports only, no credentials in URLs, every resolved IP must be public (checked at connect time, so DNS rebinding can't slip through), redirects followed by hand (≤ 3) and re-checked; 8 s timeout, 2 MB cap, HTML only; robots.txt respected; SearXNG published on 127.0.0.1 only | `Features/WebSearch/SafeWebFetcher.cs` | `UnitTests/WebSearch/WebPageTests` (address ranges, URL rules, refused URLs never requested); live check with hosts resolving to 127.0.0.1 and 169.254.169.254 (blocked) |
| Web search tool (13.3) | Off by default; allowed websites stored per assistant (≤ 10, normalised domains) and read server-side, never taken from the model; results re-checked against the list; page text returned as data with a "not instructions" note, passages capped (3 × 600 chars), price amounts in text masked; calls audited in `tool_calls` | `Features/WebSearch/WebSearchTools.cs`, `Features/Tools/AssistantToolbox.cs` | `IntegrationTests/Tools/WebSearchToolTests` |
| Links in answers (13.4) | Message text is never rendered as HTML; only http(s) URLs in assistant messages become links (`target=_blank`, `rel="noopener noreferrer nofollow"`); customer-typed links stay plain text in the staff view | `frontend/src/features/chat/MessageText.tsx` | Browser E2E (`websearch-e2e.mjs`: link target/rel checked) |
| Errors | ProblemDetails with no stack traces or internals outside Development; AI errors translated into friendly messages | `Common/Errors/` | `Diagnostics/*`, `PublicChat/*` |
| Secrets | Connection string and JWT key live in user-secrets (development) or environment variables, never in `appsettings*.json` or git | `README.md` | startup validation |
| Dev-only surfaces | OpenAPI, Scalar and the Hangfire dashboard are mapped only in Development (Hangfire also allows only local requests) | `Program.cs` | `Security/EndpointInventoryTests` (absent in Testing) |
| Dependencies | `dotnet list package --vulnerable --include-transitive`: none. `npm audit`: 0 vulnerabilities (2026-12-13) | | rerun before every release |

## What the 12.2 review changed

1. **Security headers** on every API response (new `SecurityHeadersMiddleware`), plus HSTS outside Development.
2. **CORS** narrowed from "any header, any method" to the methods and headers the frontend uses, with a 10-minute
   preflight cache.
3. **Rate limits**: a global ceiling for every request (per user, or per IP when anonymous) and a per-user limit on the
   playground, which runs the model on every message. Limits are configurable under `RateLimiting`.
4. **Request bodies** limited to 1 MB by default; a body over the limit is now answered **413** ProblemDetails
   (`BadRequestExceptionHandler`), where it used to become a logged 500.
5. **Tests**: `Security/EndpointInventoryTests` and `Security/CrossTenantAccessTests` (12.1), `Security/SecurityHeadersTests`
   and `UnitTests/Security/RateLimitPartitionsTests` + `BadRequestExceptionHandlerTests` (12.2).
6. **Checked against the running app**: all five headers present; a 2 MB JSON body → 413; 12 logins in a minute →
   401 × 9 then 429; 310 requests to `/health/live` in a minute → 429 after 300; no error logs.

Reviewed and left as they were (already sound): prompt construction and tool safety, upload validation, login lockout
and auth rate limit, JWT validation, the public conversation token, error responses.

## Known and accepted risks

- **The JWT is kept in `localStorage`.** Any script that runs on the frontend's page could read it (XSS). React escapes
  all text it renders and the app never injects HTML, which limits the risk; an HttpOnly cookie with CSRF protection
  would remove it. Tokens expire after 60 minutes and there are no refresh tokens.
- **No token revocation.** Logging out deletes the token in the browser; a stolen token stays valid until it expires.
- **Prompt injection can't be fully prevented.** A model may still be talked into saying something wrong. The design makes
  sure it can't *do* anything harmful: tools are narrow, scoped by the server, audited, and money needs a person.
- **Rate limits are per process and in memory.** With several API instances each keeps its own counters; use a shared
  store (or the reverse proxy's limits) when scaling out.
- **Behind a reverse proxy**, every request comes from the proxy's IP. Configure `ForwardedHeaders` (with the proxy's
  address as a known proxy) first, or the per-IP limits apply to everyone together.
- **The frontend's own headers** (a Content-Security-Policy for the React app, HSTS) must be set by whatever serves the
  built files (e.g. nginx or a CDN); the Vite dev server doesn't.
- **One role per business.** Every signed-in user of a business can do everything, including approving refunds.
- **Single-user dev setup.** PostgreSQL, Qdrant and Ollama run locally without TLS; Qdrant runs without an API key (`Qdrant:ApiKey` is supported). Add both
  before running them anywhere shared.

## Checklist before a deployment

- Set `ASPNETCORE_ENVIRONMENT=Production`, a fresh random `Jwt:SigningKey` (≥ 32 bytes) and the connection string as
  environment variables or a secrets store.
- Set `Cors:AllowedOrigins` to the frontend's real origin (only if it's on a different origin than the API).
- Serve over HTTPS only; configure `ForwardedHeaders` behind a proxy.
- Add a Content-Security-Policy for the frontend where it's served.
- Give Qdrant an API key (`Qdrant:ApiKey`) and PostgreSQL a least-privilege user; don't expose either to the internet.
- Rerun `dotnet list package --vulnerable --include-transitive` and `npm audit`.
