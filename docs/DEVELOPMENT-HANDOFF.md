# Development Handoff

_Read this first when starting a fresh Claude Code session._

**Last updated:** 2026-12-01 · **Last completed chunk:** 2.5 (Phase 2 done) · **Next chunk:** 3.1 (awaiting approval)

> Start Claude Code **from `D:\Projects\AiSupportPlatform`**, so session history is stored with this project.

## Project location
`D:\Projects\AiSupportPlatform` (on D: because C: has only ~10 GB free). Git repo on branch `main`.

## Working agreement
- Learning-first: explain concepts, add meaningful *why* comments, no filler comments.
- One chunk at a time; **wait for approval** before the next chunk (the user may approve several at once).
- At the end of each chunk, update: README.md, docs/PROJECT-ROADMAP.md, docs/LEARNING-NOTES.md, this file.
- Don't regenerate working files; preserve existing functionality.
- Commit only when the user asks (one commit per chunk).

## Current implementation status
Users can register a business, sign in, and see a protected home page. Every API endpoint requires a JWT unless
marked public. Tenant isolation is enforced by EF Core query filters and covered by tests. No AI yet.

Git: 1.1 `b12e3e3`, 1.2 `8a348e3`, 1.3 `5a61e79`, 1.4 `f494991`, 2.1 `cc595ab`, 2.2 `d22ed00`, 2.3 `f0cea1d`,
2.4 `47835cb`, 2.5 committed after it.

### Backend (`backend/src/AiSupport.Api`)
| Path | Purpose |
|---|---|
| `Program.cs` | DI + pipeline. Order: HttpLogging → ExceptionHandler → StatusCodePages → (dev) OpenAPI/Scalar → HttpsRedirection → CORS → Authentication → Authorization → RateLimiter → controllers/health |
| `Common/Errors/GlobalExceptionHandler.cs` | Unhandled exceptions → ProblemDetails 500 (message only in Dev); client cancel → 499 |
| `Common/Configuration/` | `CorsSettings`, `QdrantSettings`, `JwtSettings` (options pattern, validated on start) |
| `Common/Health/` | `PostgresHealthCheck`, `QdrantHealthCheck`, JSON `HealthResponseWriter`; `/health` (readiness) and `/health/live` |
| `Common/Auth/AppClaimTypes.cs` | Custom claim name `business_id` |
| `Common/Tenancy/` | `ITenantContext` + `HttpTenantContext` (from JWT; null when missing/invalid); `ITenantOwned` marker |
| `Common/OpenApi/BearerSecuritySchemeTransformer.cs` | Bearer scheme in OpenAPI → auth box in Scalar |
| `Domain/Business.cs`, `Domain/AppUser.cs` | Tenant entity; `AppUser : IdentityUser<Guid>` with required `BusinessId` |
| `Data/AppDbContext.cs` | `IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>`; named `"Tenant"` query filter on `Business` and every `ITenantOwned` |
| `Data/Configurations/` | `BusinessConfiguration`, `IdentityConfigurations` (tables `users`, `roles`, ...; unique `ix_users_normalized_email`) |
| `Data/Migrations/` | `InitialCreate`, `AddIdentity` (both applied to the dev DB) |
| `Features/Auth/` | `AuthController` (register, login, me), `AuthService`, `JwtTokenService`, `AuthContracts` (DTOs) |
| `Features/Diagnostics/SystemController.cs` | `GET /api/system/info`; `GET /api/system/throw` (Dev only). `[AllowAnonymous]` |
| `appsettings.json` | `Cors`, `Qdrant`, `Jwt` (Issuer `AiSupport.Api`, Audience `AiSupport.Web`, 60 min), `RateLimiting:AuthRequestsPerMinute` 10 |
| `AiSupport.Api.http` | Ready-made requests incl. register → login → me |
| `Properties/launchSettings.json` | Ports: http **5080**, https **7080** |

Key behaviours: fallback authorization policy = authenticated user (anonymous unknown URL → 401, authenticated → 404);
lockout 5 failures → 15 min (login answers 429); per-IP fixed window 10/min on `/api/auth/*`; unknown-email logins run
a dummy hash check (timing); register inserts business + user in ONE `SaveChanges` (via UserManager on the same context).
Login's business-name lookup is the only `IgnoreQueryFilters(["Tenant"])` (anonymous request, justified in a comment).

### Tests (`backend/tests/AiSupport.Tests`), 20 passing
xUnit v3 (`xunit.v3` 4.0.3) on Microsoft Testing Platform (`backend/global.json`). `Infrastructure/ApiFactory.cs` =
`WebApplicationFactory<Program>` + Testcontainers `postgres:18`, environment `Testing`, config via `UseSetting`,
migrations applied once (assembly fixture). Suites: `Auth/AuthEndpointsTests`, `Tenancy/TenantIsolationTests`,
`Tenancy/HttpTenantContextTests`. Requires Docker Desktop running. Mutation check done: breaking the filter fails 2 tests.

### Frontend (`frontend/src`)
| Path | Purpose |
|---|---|
| `api/httpClient.ts` | Only `fetch` caller; adds Bearer token; 401-with-token → `onUnauthorized`; `ApiError.fieldErrors` (camelCase) from ValidationProblemDetails; `get`/`post` |
| `api/authApi.ts`, `api/systemApi.ts` | Typed API modules mirroring backend DTOs |
| `auth/AuthProvider.tsx` | Auth state (`checking`/`anonymous`/`authenticated`), validates stored token with `/me`, auto-logout at expiry, registers callbacks with httpClient (`configureAuth`) |
| `auth/authContext.ts` | `AuthContext` + `useAuth()` (separate file for Fast Refresh) |
| `auth/RouteGuards.tsx` | `ProtectedRoute` (→ /login with `state.from`), `GuestOnlyRoute` (→ /) |
| `auth/tokenStorage.ts` | localStorage key `aisupport.auth` (`accessToken`, `expiresAtUtc`); trade-off documented |
| `pages/` | `HomePage` (protected), `LoginPage`, `RegisterPage` (server field errors), `NotFoundPage` |
| `routes.tsx`, `main.tsx` | Route table with guard layout routes; `AuthProvider` wraps `RouterProvider` |
| `components/Layout.tsx` | Header shows business · email + Sign out, or Sign in / Register |

### Packages
Backend: `Microsoft.AspNetCore.OpenApi` 10.0.12, `Scalar.AspNetCore` 3.4.0, `Npgsql` 10.0.4,
`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 (→ EF Core 10.0.15), `Microsoft.EntityFrameworkCore.Design` 10.0.15,
`EFCore.NamingConventions` 10.0.1, `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.12,
`Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.12. ASP.NET Core packages are pinned to **10.0.12** to match the
installed runtime. Tests: `Microsoft.AspNetCore.Mvc.Testing` 10.0.12, `Testcontainers.PostgreSql` 4.17.0,
`xunit.v3` 4.0.3, `xunit.runner.visualstudio` 4.0.1, `Microsoft.NET.Test.Sdk` 18.12.0.
Frontend: React 19.3, React Router 8.5, Vite 8.4, TypeScript 7.0 (native tsc), oxlint. Use `SubmitEvent` (not the
deprecated `FormEvent`) for form submit handlers.

### Secrets (user-secrets of AiSupport.Api; never print values)
`ConnectionStrings:Default` (set by `infra/postgres/setup-database.ps1`), `Jwt:SigningKey` (64 random bytes, Base64).

### Verification status (2.x)
Backend build 0 warnings; `dotnet test` 20/20. Frontend `npm run build` + `npm run lint` clean.
Manual API smoke test (curl): register/duplicate/weak password/validation, login, timing-equalised 401s, `/me`,
tampered `business_id` → 401, `alg:none` → 401, lockout → 429, rate limit → 429 on the 11th request, public endpoints 200.
Browser E2E (Playwright + installed Chrome, scratchpad script, not in repo): 11 scenarios incl. redirect to login,
server field errors, reload persistence, sign out, wrong password, rejected stored token → logout, not-found page.
Test accounts created during manual checks were deleted; the dev DB has 0 users / 0 businesses.

## Environment facts (verified 2026-12-01)
- .NET SDK 10.0.401 (+ 9.0.305); ASP.NET Core runtime 10.0.12; target **net10.0**. `dotnet-ef` 10.0.15 (global).
- Node v24.13.1, npm 11.10.0 (we use npm).
- PostgreSQL **18** Windows service `postgresql-x64-18` on port **5435** (PG16/17 also installed). `psql`:
  `"C:\Program Files\PostgreSQL\18\bin\psql.exe"`. `postgres` password reset on 2026-11-30 (user knows it);
  `pg_hba.conf` all `scram-sha-256` (backups `.orig`, `.bak` next to it).
- Docker 27.5.1 + Compose v2.32 (WSL2): Qdrant container + Testcontainers. Images `postgres:18` and ryuk are cached.
- Chrome and Edge installed (usable by Playwright via `channel: 'chrome'`, no browser download).
- Ollama: **not installed**.
- Hardware: i7-10510U 4C/8T, 32 GB RAM, Intel UHD iGPU only (CPU inference).

## Exact next task: Chunk 3.1 (Business profile API + page)
1. `Features/Businesses/`: `GET /api/business` (current tenant's business) and `PUT /api/business` (rename, validation)
   — rely on the tenant filter (`db.Businesses.SingleAsync()`), never take a business id from the request.
2. Entity validation in `Business.Rename` (trim, length); DTOs `BusinessResponse`, `UpdateBusinessRequest`.
3. Integration tests: get/update own business; tenant B can't see or change A's (isolation).
4. Frontend: `api/businessApi.ts`, profile page with edit form, nav link; update the header name after a rename
   (expose a `refreshUser`/`updateUser` from AuthProvider).
5. Update docs.
Also planned for **3.2** (first `ITenantOwned` entity, `Assistant`): stamp `BusinessId` from `ITenantContext` on insert in
`SaveChangesAsync`, reject changing it / writing another tenant's rows, and test that guard.

## Known issues / watch-outs
- `/health` endpoints are mapped with `MapHealthChecks`, so they don't appear in the OpenAPI doc (expected).
- No refresh tokens: a session ends after 60 minutes; the frontend signs out automatically.
- Registration reveals whether an email is already registered (usability trade-off, rate limited).
- Low space on C:. Set `OLLAMA_MODELS` env var to a D: folder **before** pulling models (Chunk 4.1).
- Verify current stable versions of OllamaSharp, Microsoft.Extensions.AI, Qdrant.Client, Hangfire.PostgreSql,
  and Microsoft Agent Framework when each is introduced.
