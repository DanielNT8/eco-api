# Business Logic Baseline — `eco-api`

> **Note:** Baseline synthesized from existing controllers/services and approved To-Be product requirements. Every implementation slice must lock exact rules in `docs/specs/<slug>.md` + Characterization Tests. All API responses/error codes use **100% English**.

## 1. `Modules.Identity` (`identity.*`)
- Email/password registration (BCrypt), login (`JWT HS256`), Refresh Token Rotation with family reuse detection (`HttpOnly; Secure; SameSite=Lax` cookie for Web via `/api/*` proxy; explicit refresh payload for Unity *Chạm*).
- Google OAuth sign-in (`Google.Apis.Auth`) and password reset.
- OTP verification stored as `HMAC-SHA256(OTP)` in **Upstash Redis** via `.NET 10 HybridCache` (5-min TTL, max 5 attempts, 60s resend cooldown) — never persisted in PostgreSQL.
- Policy/Permission-based authorization + basic user profile (`username`, `avatar_url`).

## 2. `Modules.Payments` (`payments.*`)
- Shared real-money payment gateway (PayOS) serving **both** Forest Donations (`DONATION`) and Unity Game Top-Ups (`GAME_TOPUP`).
- Enforces `Idempotency-Key` on payment creation, verifies PayOS HMAC signatures strictly (never swallows exceptions or returns `200 OK` on failure), logs raw webhook JSONB, and publishes `PaymentSucceededIntegrationEvent` via `shared.outbox_messages`.
- Scheduled reconciliation endpoint (`/internal/jobs/reconcile-payments`, OIDC/secret protected) resolves stale `PENDING` intents.

## 3. `Modules.Donations` (`donations.*`)
- Manages tree-planting campaigns, public transparent donation history, and CSR sponsor commitments.
- Records verified donations upon receiving `PaymentSucceededIntegrationEvent` (`Purpose == DONATION`) and emits downstream reward events for `Modules.Game`.

## 4. `Modules.Community` (`community.*` — `Posts/`, `Events/`, `Inquiries/`)
- **Posts:** Create/filter/soft-delete posts (`DELETE /api/community/posts/{id}` by Author or Admin), atomic hashtag `usage_count` maintenance (floored at `0`), nested comments, likes/interactions, Cursor Pagination, and async AI moderation status (`PENDING` -> `APPROVED` / `FLAGGED`). Media uses Direct Signed Upload to Cloudinary.
- **Events:** Admin-created events (`[Authorize(Roles = "Admin")]`) and capacity-guarded user/guest registrations (`UNIQUE(event_id, LOWER(participant_email))`).
- **Inquiries:** Unified CSR contacts and user feedbacks with strict Admin AuthZ on read-by-id, status update, and delete.

## 5. `Modules.Game` (`game.*` — Unity *Chạm*, Server-Authoritative)
- Manages `player_profiles` (1–1 logical link to `identity.users.id`, exposed to both Unity and Web user profile), `wallets`, immutable double-entry `wallet_ledger_entries`, `item_catalog`, and `player_inventory`.
- **Server-Authoritative Rule:** Unity client submits player intent (`purchase_item`, `complete_stage`); server validates balance/rules atomically and writes ledger entries. Real-money `GAME_TOPUP` and `DONATION` badges credit automatically via Outbox events.

## 6. `Modules.AI` (`ai.*`)
- **Async Community Moderation:** Triggered via Outbox/Scheduler; flags policy violations without blocking `POST /posts` or `POST /comments`.
- **ECO / CSR RAG Assistant:** Streams answers over SSE using Supabase `pgvector` embeddings + citations.
- **Admin Analytics Copilot:** Summarizes KPIs strictly via typed read-only module contracts (zero raw AI SQL) with per-user daily token caps.
