# Backend Safe Refactor Checklist (`EcoWebPage` -> `eco-api` Modular Monolith)

## 1. Pre-Flight Gates
- [ ] Approved Spec exists in `docs/specs/<slug>.md` with explicit `Allowed Files` and `Out of Scope`.
- [ ] Baseline `dotnet build` passes before edits; Characterization Tests exist for target endpoints.

## 2. `.NET 10 LTS` & Modular Monolith Rules
- [ ] All NuGet versions centralized in `Directory.Packages.props` (`net10.0`, EF Core `10.x`, Npgsql `10.x`, `Microsoft.AspNetCore.OpenApi`, `Scalar.AspNetCore`).
- [ ] `EcoBO` / `SharedKernel` / `*.Contracts` contain zero infrastructure SDK dependencies.
- [ ] Module boundaries verified with `NetArchTest` across the 6 modules: `Identity`, `Payments`, `Donations`, `Community`, `Game`, `AI`.
- [ ] Each module owns an isolated `DbContext` + PostgreSQL schema + versioned SQL scripts in `database/migrations/` + scoped `efpt.config.json`.
- [ ] Cross-module workflows use `Outbox` (`shared.outbox_messages`) processed by Cloud Scheduler / `pg_cron` hitting protected `/internal/jobs/process-outbox`.

## 3. Financial & Auth Regression Checks
- [ ] PayOS webhook verifies HMAC signature, enforces `UNIQUE (order_code)` / `idempotency_key`, logs raw payload to `payments.webhook_events`, and returns non-200 on failure so PayOS retries.
- [ ] Refresh tokens store `token_hash` + `family_id` + `device_type` with reuse detection.
