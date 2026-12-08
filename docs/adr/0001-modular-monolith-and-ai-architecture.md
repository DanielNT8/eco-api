# ADR-0001: Consolidate Backend into a .NET 10 LTS Extract-Ready Modular Monolith (`eco-api`) on $0 Cloud Infrastructure

- **Date:** 2026-12-08
- **Status:** Accepted
- **Deciders:** Project Owner & Principal Software Architect
- **Related Docs:** `docs/ARCHITECTURE.md`, `docs/DATABASE_DESIGN.md`, `docs/TECH_DEBT.md`

## 1. Context
The ECO ecosystem currently spans `EcoIdentity` (.NET 8 Auth/OAuth/SMTP), `EcoWebPage` (.NET 8 Community/Events/Donations/Admin), and a separate legacy Unity Game (*Chạm*) backend with its own database. `EcoWebPage` directly queries `identity.users` in the same Supabase PostgreSQL instance (creating a Distributed Monolith), and the product roadmap adds shared real-money PayOS flows (supporting both Forest Donations and Unity Game currency top-ups), Server-Authoritative game economics, and product AI features — all constrained to **$0 / ultra-low-cost hosting without purchasing a custom domain**.

## 2. Decision Drivers
- Strict financial & security isolation for PayOS webhooks and Game virtual currency (`Server-Authoritative` ledger).
- $0 / ultra-low-cost production hosting with no cold-start downtime traps and future extractability to microservices.
- Clean unified Web + Unity Game account/profile experience and built-in OpenAPI contract safety for `eco-web-client`.

## 3. Considered Options
1. **Option A — .NET 10 LTS Extract-Ready Modular Monolith (`eco-api`) on Google Cloud Run [CHOSEN]:** Evolve `EcoWebPage` into `eco-api` (`Eco.sln`) with 6 isolated modules (`Identity`, `Payments`, `Donations`, `Community`, `Game`, `AI`) + `shared` schema on Supabase PostgreSQL, Upstash Redis (`HybridCache`), and Google Cloud Run (`asia-southeast1`).
   - *Pros:* Eliminates Render's 750h multi-service cap & 512MB OOM risk, enables transactional Outbox without RabbitMQ ops, leverages Google AI Pro's $10/mo Cloud credits + 2M Always Free requests/mo, keeps every module extractable via strict schema isolation.
   - *Cons:* Requires `Max Auto Prepare=0` for Supabase `:6543` pooler, Cloud Scheduler / `pg_cron` to trigger Outbox jobs (since Cloud Run freezes CPU when scaled to zero), and Direct Signed Upload to bypass Cloud Run's 32MB request cap.
2. **Option B — Keep Render Free (2+ Services):**
   - *Cons:* 750h account cap only keeps 1 service awake 24/7; 0.1 CPU / 512MB RAM risks OOM on .NET + AI + PayOS workloads.
3. **Option C — Full Microservices (3+ Services + YARP + RabbitMQ):**
   - *Cons:* High cost and operational complexity for current team size.

## 4. Decision
We adopt **Option A**:
- Rename/evolve `EcoWebPage` -> **`eco-api`** (`Eco.sln`), upgrading to **.NET 10 LTS + EF Core 10 + Npgsql 10 + Built-in OpenAPI + `Scalar.AspNetCore`**.
- Freeze `EcoIdentity` as legacy migration source until consolidated into `Modules.Identity`.
- Enforce **6 isolated modules** (`Identity`, `Payments`, `Donations`, `Community`, `Game`, `AI`) using DB-First versioned SQL (`database/migrations/*.sql`), **zero cross-schema physical Foreign Keys**, `NetArchTest` guards, and Supabase RLS `deny-all`.
- Keep `MailKit` + Gmail App Password (port `587` `StartTls` behind `IEmailSender`) since no custom domain is used, `HybridCache` + Upstash Redis for OTP/rate limits/cache, Cloudinary Direct Signed Upload, Sentry Free + Serilog, and Google Cloud Run (`asia-southeast1`) with `max-instances` cap + budget alerts.

## 5. Consequences
- **Positive:** Production-grade architecture, zero distributed-monolith DB coupling, strong financial/game-economy integrity, and $0-friendly cloud topology.
- **Trade-offs:** Requires disciplined adherence to Cloud Run statelessness (scheduled `/internal/jobs/*` instead of persistent in-memory loops) and upfront `.NET 10 SDK` + DB migration setup.
- **Follow-up Actions:** User reviews and accepts this ADR, then executes Phase 1–4 backlog specs in `docs/TECH_DEBT.md`.
