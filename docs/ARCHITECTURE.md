# System & Backend Architecture — `eco-api` (evolving from `EcoWebPage`)

> **Decision Authority:** [ADR-0001: Modular Monolith, .NET 10 LTS & $0 Cloud Architecture](./adr/0001-modular-monolith-and-ai-architecture.md) (`Status: Accepted`)  
> **Database Blueprint & Audit:** [DATABASE_DESIGN.md](./DATABASE_DESIGN.md)

## 1. Current State (As-Is Baseline)
- **`eco-api`** (`Eco.sln`, **`.NET 10 LTS`** — `BE-00`/`BE-01`/`BE-02`/`BE-03`/`BE-04` **[DONE]**): Currently layered `EcoAPI` -> `EcoService` -> `EcoRepository` -> `EcoBO` with Central Package Management (`Directory.Packages.props`), `global.json`, EF Core `10.0.16` + Npgsql `10.0.4`, Built-in OpenAPI (`/openapi/v1.json`, OpenAPI 3.1.1 with JWT `Bearer` transformer & `[ProducesResponseType]`) + `Scalar.AspNetCore` (`/scalar/v1`), pure-UTC timestamps, Admin `[Authorize(Roles = "Admin")]` across `Contact`/`Feedback`/`Event`/`Dashboard`, fail-fast `*Options` (`JwtOptions`/`PayOSOptions` incl. `ReturnUrl`/`CancelUrl`/`CloudinaryOptions`/`DatabaseOptions` via `ValidateOnStart()`), `FluentValidation` (`ValidationActionFilter`), global `IExceptionHandler` emitting pure English RFC 7807 `ProblemDetails` (`28` canonical `ErrorCodes` synced 1-to-1 with `eco-web-client`), hardened PayOS webhook (strict HMAC + finite amount check + atomic EF Core `ExecuteUpdateAsync` + `500` retry propagation), mandatory `Idempotency-Key` (`MemoryPaymentIdempotencyStore` 256-stripe single-flight + 30m `IMemoryCache` until `BE-06`), O(1) batch reads & `.AsNoTracking()` across `Community`/`Event` repositories, atomic deadlock-free PostgreSQL `unnest`/`ON CONFLICT` hashtag usage counts + soft-delete `DELETE /api/community/posts/{id}` (Author/Admin AuthZ), 2-tier `tests/EcoAPI.Tests` (`xUnit` + `WebApplicationFactory` + `Testcontainers.PostgreSql` `4.17.0` with `SqlQueryCounterInterceptor`, `101/101` tests), and GitHub Actions CI (`Gitleaks` + hygiene + `appsettings.json` empty-secret check + Release build/test) + Dependabot. Integrates PayOS, Cloudinary, and JWT verification; still queries `userservices.*` and scaffolds `identity.users` prior to `BE-06`/`BE-07`.
- **`EcoIdentity`** (`.NET 8`, `LEGACY / MIGRATING`): Owns `identity.*` (JWT Issuer, Google OAuth, BCrypt, MailKit SMTP, FluentValidation).
- **Unity Game Backend (External Legacy Repo):** Separate repo/DB for game progress & inventory, disconnected from Web identity.
- **`eco-web-client`** (`React 19 + Vite 6 + Tailwind v4`): Public Web + Admin Portal.

## 2. Target Architecture (To-Be): `eco-api` Modular Monolith (`.NET 10 LTS`)
`EcoWebPage` evolves into **`eco-api`** (`Eco.sln`), a single **Extract-Ready Modular Monolith** on **.NET 10 LTS + EF Core 10 + Npgsql 10**, using **Built-in OpenAPI + `Scalar.AspNetCore`** and **`.NET 10 HybridCache` + Upstash Redis Free**.

```mermaid
flowchart LR
    Web["eco-web-client\n(Cloudflare Pages *.pages.dev)"] -->|"/api/* Functions Proxy\n(HttpOnly Cookie + SSE)"| CR["eco-api (.NET 10 LTS)\nGoogle Cloud Run (asia-southeast1)"]
    Web -->|"Direct Signed Upload"| CLD["Cloudinary Free"]
    Unity["eco-game-client (Cham)\nUnity REST Client"] -->|"Direct HTTPS + JWT"| CR
    PayOS["PayOS Gateway"] -->|"Direct Webhook + HMAC"| CR
    Sched["Cloud Scheduler / pg_cron"] -->|"OIDC / Secret\n/internal/jobs/*"| CR

    subgraph EcoApi["eco-api (Eco.sln — 6 Isolated Modules)"]
        Host["EcoApi.Host (OpenAPI/Scalar, ProblemDetails, RateLimit, AdminDashboard BFF)"]
        Host --> Id["Modules.Identity (identity.*)"]
        Host --> Pay["Modules.Payments (payments.*)"]
        Host --> Don["Modules.Donations (donations.*)"]
        Host --> Com["Modules.Community (community.*)"]
        Host --> Game["Modules.Game (game.* — Server-Authoritative)"]
        Host --> AI["Modules.AI (ai.* — pgvector + Moderation)"]
    end

    CR --- Host
    EcoApi -->|"Supavisor :6543\n(Max Auto Prepare=0, RLS deny-all)"| Supa[("Supabase PostgreSQL\n6 Schemas + shared.* + pgvector")]
    EcoApi --> Redis[("Upstash Redis Free\nOTP / RateLimit / Cache")]
    EcoApi --> Mail["MailKit SMTP :587 (StartTls)"]
    EcoApi --> Mon["Sentry Free + Serilog"]
```

## 3. Hard Architectural Rules
1. **Strict 6-Module & Schema Isolation:**
   - `Modules.Identity` (`identity.*`), `Modules.Payments` (`payments.*`), `Modules.Donations` (`donations.*`), `Modules.Community` (`community.*` with `Posts/`, `Events/`, `Inquiries/` vertical slices), `Modules.Game` (`game.*`), `Modules.AI` (`ai.*`), plus `shared.*` (`outbox_messages`, `inbox_messages`, `audit_logs`).
   - **No `Modules.Admin`:** Admin commands live inside each data-owning module; cross-module `AdminDashboard` summary lives in `Host` calling `*.Contracts`.
   - **Zero Cross-Schema Physical Foreign Keys or Direct Table Joins:** enforced via `NetArchTest` and DB-First SQL scripts.
2. **Server-Authoritative Game Economy & Financial Safety:**
   - `Modules.Payments` is the shared real-money gateway (`DONATION` & `GAME_TOPUP`), emitting `PaymentSucceededIntegrationEvent` via `shared.outbox_messages`.
   - `Modules.Game` processes economy changes strictly on the server with immutable `wallet_ledger_entries` + `idempotency_key`.
3. **Cloud Run & Free-Tier Resilience:**
   - No long-lived in-process loops assuming always-on CPU; Outbox & payment reconciliation run via protected `/internal/jobs/*` triggered by Cloud Scheduler / `pg_cron`.
   - Web client uses Cloudflare Pages Functions `/api/*` proxy for same-site `HttpOnly; Secure; SameSite=Lax` cookies; Unity & PayOS Webhook call Cloud Run directly.
   - Media uploads use Direct Signed Upload straight from browser to Cloudinary (avoiding Cloud Run's 32MB request limit).
4. **100% English Code & API Contract Standard:**
   - All C# identifiers, DB tables/columns (`snake_case`), routes (`/api/v1/kebab-case`), and RFC 7807 `ProblemDetails` `errorCode`/messages are English; `eco-web-client` handles UI localization.
5. **2-Tier Strategy/Adapter Naming Standard (Vendor Isolation):**
   - **Vendor-Agnostic Domain/Application Tier:** `PaymentsController`, `PaymentWebhooksController` (`/api/v1/webhooks/payments/{provider}`), `IPaymentService`, `ICheckoutPaymentGateway`, `IPaymentGatewayResolver`, `IIapReceiptVerifier` (placeholder contract for future Mobile IAP), `IMediaUploadSigner`, `IEmailSender`, `ISocialAuthProvider`.
   - **Vendor-Specific Infrastructure Adapters & Options (`*Options` suffix):** `PayOSPaymentGateway` + `PayOSOptions`, `CloudinaryMediaStorage` + `CloudinaryOptions`, `SmtpMailKitEmailSender` + `SmtpEmailOptions`, `GoogleAuthProvider` + `GoogleOAuthOptions`.

## 4. 4-Phase Evolution Roadmap (Tracked in `docs/TECH_DEBT.md`)
- **Phase 1:** Repo/workspace rename (`BE-00` **[DONE]**: `EcoWebPage` -> `eco-api` / `Eco.sln`), `.NET 10 LTS` + Built-in OpenAPI (`/openapi/v1.json`) & `Scalar.AspNetCore` (`/scalar/v1`) upgrade (`BE-01` **[DONE]**), Admin AuthZ + fail-fast `*Options` + `FluentValidation` + RFC 7807 `ProblemDetails` + `EcoAPI.Tests` (`BE-02` **[DONE]**), PayOS webhook integrity + `PayOSOptions` URLs + `Idempotency-Key` + early CI/Gitleaks & Dependabot (`BE-03` **[DONE]**), Community/Event O(1) N+1 elimination + atomic hashtag counts + post soft-delete + early `Testcontainers.PostgreSql` (`BE-04` **[DONE]**), naming/abstraction Strategy/Adapter refactors (`BE-04b`), `EcoBO` decoupling, Direct Signed Upload & `NetArchTest` (`BE-05`).
- **Phase 2:** DB-First 6-schema rebuild (`BE-06` / `DATABASE_DESIGN.md`), Modular Monolith restructuring (`BE-07`: `Eco.sln` + `EcoIdentity` -> `Modules.Identity` + Upstash Redis OTP), Google Cloud Run deployment (`BE-08`), then safely delete `EcoIdentity` (4-step retirement with `git bundle` backup) & shut down all Render services.
- **Phase 3:** Legacy Unity game repo/DB audit, account-linking & migration/cutover plan (`BE-09a`), followed by `Modules.Game` implementation + Outbox reward/top-up flows (`BE-09`).
- **Phase 4:** Product AI (`BE-10`: `Modules.AI` async moderation, `pgvector` RAG, Admin Analytics Copilot).
