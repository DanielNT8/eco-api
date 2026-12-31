# AGENTS.md — EcoWebPage -> eco-api (Backend Modular Monolith)

## 1. Identity & Architecture
- **Repo Evolution:** `EcoWebPage` evolves into **`eco-api`** (`Eco.sln`, targeting **.NET 10 LTS**, EF Core 10, Npgsql 10, Built-in OpenAPI + `Scalar.AspNetCore`, `HybridCache` + Upstash Redis).
- **Target 6 Modules (`database/migrations/*.sql` DB-First):** `Identity`, `Payments`, `Donations`, `Community` (`Posts/`, `Events/`, `Inquiries/`), `Game` (*Chạm*, Server-Authoritative), `AI` (`pgvector` + moderation) + `shared` schema (`outbox_messages`, `audit_logs`). No `Modules.Admin`.
- **Docs:** `docs/ARCHITECTURE.md`, `docs/DATABASE_DESIGN.md`, `docs/BUSINESS_LOGIC.md`, `docs/TECH_DEBT.md`, `docs/adr/`, `docs/specs/`.

## 2. Commands
- Current Build: `dotnet build Eco.sln --nologo`
- Current Run: `dotnet run --project EcoAPI` (`/health`, `/swagger` -> migrating to `/scalar/v1`)
- Test (once added): `dotnet test Eco.sln --nologo`

## 3. Hard Rules
- **Spec-First:** Never implement features/refactors touching > 2 files without an `APPROVED` spec in `docs/specs/<slug>.md`.
- **Git PR Flow:** Implement every slice on a `feat/*|fix/*|docs/*|chore/*` branch -> push and open 1 single PR via `gh pr create` -> **NEVER auto-merge** (always return the PR URL so the owner verifies green CI and manually Squash-and-merges into `main`; NEVER push directly to `main`).
- **Secret Boundary:** NEVER read, list (`dotnet user-secrets list`), or modify `UserSecrets` (`secrets.json`), real `.env` files, or Render/Vercel/Cloudflare env vars; only update empty/placeholder templates (`appsettings.json`, `.env.example`).
- **Pre-PR Verification Gate:** After build/test/`pr-reviewer` PASS, always stop before committing, pushing, or opening a PR and print any newly added config template keys so the owner can verify locally first.
- **Rule Evolution:** Whenever the owner introduces a new long-term workflow or standard, proactively propose updating `AGENTS.md` or the relevant skill and wait for explicit approval before editing.
- **Commits & Language:** English Conventional Commits (`feat|fix|refactor|test|docs|chore|perf(scope): summary`). 100% English code, DB (`snake_case`), routes (`kebab-case`), and RFC 7807 `ProblemDetails` error codes/messages.
- **Module & DB Boundaries:** Zero cross-schema physical Foreign Keys or cross-module table queries. Keep Domain/BO/Contracts free of infrastructure SDKs.
- **Security & Cloud Run:** Zero hardcoded secrets/URLs (`UserSecrets`/GCP Secret Manager). Protect `/internal/jobs/*` with OIDC/secret header. Use Direct Signed Upload for Cloudinary; use `:6543` pooler with `Max Auto Prepare=0` and RLS `deny-all`.
- **Contract Sync & Proactive Docs Sync:** Any DTO/route/error change must trigger `api-contract-sync` with `eco-web-client` / Unity. After every completed slice or business-rule change, proactively sync `docs/BUSINESS_LOGIC.md`, `docs/ARCHITECTURE.md`, `docs/DATABASE_DESIGN.md`, and `docs/TECH_DEBT.md` via `pr-changelog-sync`.
- **Owner Clarity & Proactive Coaching:** Always explain what each new config/technology does and why it supports security/performance/scalability. Proactively suggest the best slash commands (`/compact`, `/plan`, `/grill-me`, `/learn`, `/boost`) and skills (`dotnet-safe-refactor`, `api-contract-sync`, `adr-writer`, `pr-changelog-sync`) whenever they add value.

## 4. Orchestration & Token Guardrails
- **Native Orchestrator First:** Handle small/linear tasks directly in the main `Orchestrator` mode rather than spinning up all 4 subagents.
- **Shared Plugin (`eco-dev`):** 4 global subagents + 3 cross-repo skills live in `eco-dev` (`architect` & `pr-reviewer` on `inherit`; `implementer` & `qa-guardian` default `flash` for CRUD/UI/lint/routine refactors).
- **Criteria-Based Escalation:** Orchestrator MUST pass `Model: "inherit"` (or `"pro"`) if ANY applies: (a) money/wallet/ledger/payments/auth/token/security; (b) cross-module/cross-repo or API contract/DB schema changes; (c) concurrency/transactions/idempotency; (d) ambiguous spec/design decisions; (e) > ~5 files; (f) `flash` failed once on the slice. *(Frontmatter cannot pin Neon/Carbon/Opus; select it in the chat menu and pass `Model: "inherit"`.)*
- **Session Continuity & Return Contract:** Proceed directly from `Status: APPROVED` Spec to execution in the **same chat session** (no mandatory reset); proactively suggest `/compact` when context grows long, or a fresh session only when workspace/SDK changes. Subagents return <= 25-line summaries only (load `dotnet-safe-refactor` on demand).
