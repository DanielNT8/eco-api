# Database Design & Supabase Audit — `eco-api`

> **Methodology:** **DB-First / SQL-First** on **Supabase PostgreSQL**. Every schema change is authored as a versioned SQL file in `database/migrations/NNNN_<name>.sql` committed to Git, and scaffolded per module via isolated `efpt.config.json` files.

---

## 1. Audit of Current Supabase Database (10 Verified Defects)

Audited directly from live `information_schema`, `pg_constraint`, `pg_indexes`, and `pg_policies` metadata (`12` tables across `identity` and `userservices`):

| # | Severity | Verified Finding in Current DB | Impact | Required Redesign Fix |
| :--- | :--- | :--- | :--- | :--- |
| **1** | **CRITICAL** | `"rls_policies": null` across all 12 tables. | Zero Row-Level Security defense if PostgREST Data API + `anon` key is exposed. | Enable `ROW LEVEL SECURITY` (`deny-all` default for `anon`/`authenticated`) on every table + unexpose all 6+1 schemas in Supabase Data API settings. |
| **2** | **CRITICAL** | `userservices.transactionhistory`: `Amount` is `double precision` (`float8`), `OrderCode` has NO `UNIQUE` or index, core columns (`Amount`, `Status`, `OrderCode`) are nullable, lacks `user_id`, `purpose`, `idempotency_key`, and raw webhook log. | Floating-point money drift, duplicate webhook processing risk, full-table scan on order lookup. | Replace with `payments.payment_intents` + `payments.webhook_events` + `donations.donations`: `BIGINT NOT NULL CHECK (amount_vnd > 0)`, `UNIQUE (order_code)`, `UNIQUE (idempotency_key)`, strict `NOT NULL`. |
| **3** | **CRITICAL** | 5 physical cross-schema FKs from `userservices.*` to `identity.users(id)` (most using `ON DELETE CASCADE`). | Locks `Identity` and `Community` together (blocks extraction to microservices); hard-deleting a user wipes community threads. | Drop ALL cross-schema physical FKs. Keep logical `user_id`/`author_id UUID` + index only; use soft-delete / anonymization. |
| **4** | **HIGH** | `identity.{refresh_tokens,social_providers,verification_codes}`: nullable `user_id`, `column_default: null` on PKs, raw `token` stored instead of hash, missing `family_id` & `device_type`, OTP persisted in PostgreSQL. | Token theft cannot trigger family revocation; Web vs Unity token handling conflated; OTP rows bloat DB. | Make `user_id UUID NOT NULL`, proper PK defaults (`gen_random_uuid()` / `GENERATED ALWAYS AS IDENTITY`), store `token_hash UNIQUE NOT NULL` + `family_id` + `device_type`; **drop `verification_codes`** (move OTP to Upstash Redis). |
| **5** | **HIGH** | Naming clash inside `userservices`: `snake_case` tables vs quoted `"PascalCase"` tables (`contacts`, `feedbacks`, `transactionhistory`, `web_logs`). | Quoted SQL identifiers (`"Id"`, `"CreatedAt"`) cause brittle raw SQL and inconsistent EF mapping. | Standardize **100% lowercase `snake_case`** for every schema, table, column, and constraint. |
| **6** | **HIGH** | `feedbacks` and `web_logs` use `timestamp without time zone`; most `created_at`/`updated_at` allow `NULL`. | Timezone drift across client/Cloud Run/Supabase. | Standardize ALL audit timestamps to **`TIMESTAMPTZ NOT NULL DEFAULT now()`** (only `deleted_at`, `revoked_at`, `paid_at` nullable). |
| **7** | **MEDIUM** | 5 exact duplicate index pairs (`idx_refresh_token`, `idx_users_email`, `idx_users_username`, `idx_events_slug`, `idx_interactions_check` duplicating `UNIQUE` constraints). | Wastes Supabase 500MB storage cap and slows every `INSERT`/`UPDATE`. | Remove all 5 redundant non-unique indexes (`UNIQUE` constraints already back B-Tree indexes). |
| **8** | **MEDIUM** | `event_registrations` lacks `UNIQUE(event_id, participant_email)`; `users.email`/`username` lack case-insensitive partial unique indexes; `community_posts` lacks composite cursor index. | Duplicate event sign-ups, case-sensitive duplicate accounts, slow `OFFSET` pagination. | Add `UNIQUE (event_id, LOWER(participant_email))`, `CHECK (current_participants <= max_participants)`, `UNIQUE` on `LOWER(email)` / `LOWER(username) WHERE deleted_at IS NULL`, and `(status, created_at DESC, id DESC) WHERE deleted_at IS NULL`. |
| **9** | **MEDIUM** | `userservices.web_logs` stores every page-view (`IpAddress`, `UserAgent`, `TimeOnPage`) in Postgres. | Quickly exhausts Supabase Free 500MB limit and locks DB writes. | Move page analytics to **Cloudflare Web Analytics** + errors to **Sentry**; keep only compact `shared.audit_logs` (Admin/Financial actions) with 90-day `pg_cron` retention. |
| **10** | **LOW** | Good patterns worth keeping: `gin_trgm_ops` trigram search, `jsonb` metadata, composite PK on `community_post_tags`. | Positive foundation for fast search and flexible metadata. | Retain and expand `gin_trgm_ops` for posts, events, and hashtags. |

---

## 2. Target 6-Module Schema Blueprint (+ `shared`)

### Schema `identity` (`Modules.Identity`)
- `users`: `id UUID PK`, `username TEXT NOT NULL`, `email TEXT NOT NULL`, `phone_number TEXT`, `password_hash TEXT`, `security_stamp TEXT NOT NULL`, `status SMALLINT NOT NULL`, `email_confirmed BOOLEAN NOT NULL DEFAULT false`, `avatar_url TEXT`, `role TEXT NOT NULL DEFAULT 'User'`, `created_at`, `updated_at`, `deleted_at`. Partial unique indexes on `LOWER(email)` and `LOWER(username)` `WHERE deleted_at IS NULL`.
- `refresh_tokens`: `id UUID PK`, `user_id UUID NOT NULL FK -> identity.users`, `family_id UUID NOT NULL`, `device_type TEXT NOT NULL CHECK (device_type IN ('WEB','UNITY_GAME'))`, `token_hash TEXT UNIQUE NOT NULL`, `expires_at TIMESTAMPTZ NOT NULL`, `revoked_at TIMESTAMPTZ`, `replaced_by_hash TEXT`, `created_at TIMESTAMPTZ NOT NULL`.
- `social_providers`: `id BIGINT GENERATED ALWAYS AS IDENTITY PK`, `user_id UUID NOT NULL FK -> identity.users`, `provider TEXT NOT NULL`, `provider_user_id TEXT NOT NULL`, `created_at TIMESTAMPTZ NOT NULL`, `UNIQUE (provider, provider_user_id)`.

### Schema `payments` (`Modules.Payments` — Shared Real-Money Gateway)
- `payment_intents`: `id UUID PK`, `user_id UUID` (logical ref, nullable for guest donation), `purpose TEXT NOT NULL CHECK (purpose IN ('DONATION','GAME_TOPUP'))`, `channel TEXT NOT NULL CHECK (channel IN ('WEB','ANDROID','IOS','PC'))`, `reference_id UUID`, `order_code BIGINT UNIQUE NOT NULL`, `idempotency_key TEXT UNIQUE NOT NULL`, `amount_vnd BIGINT NOT NULL CHECK (amount_vnd > 0)`, `currency CHAR(3) NOT NULL DEFAULT 'VND'`, `provider TEXT NOT NULL DEFAULT 'PAYOS' CHECK (provider IN ('PAYOS','VNPAY','MOMO','STRIPE','GOOGLE_PLAY','APPLE_IAP'))`, `external_transaction_id TEXT` (with `UNIQUE (provider, external_transaction_id)` preventing webhook & Mobile IAP replay), `provider_link_id TEXT`, `checkout_url TEXT`, `status TEXT NOT NULL CHECK (status IN ('PENDING','PAID','CANCELLED','EXPIRED','FAILED'))`, `paid_at TIMESTAMPTZ`, `created_at`, `updated_at`.
- `webhook_events`: `id UUID PK`, `provider TEXT NOT NULL`, `order_code BIGINT NOT NULL`, `signature TEXT NOT NULL`, `is_verified BOOLEAN NOT NULL`, `payload JSONB NOT NULL`, `processing_status TEXT NOT NULL`, `error_message TEXT`, `received_at TIMESTAMPTZ NOT NULL`, `processed_at TIMESTAMPTZ`.

### Schema `donations` (`Modules.Donations`)
- `campaigns`: `id UUID PK`, `title TEXT NOT NULL`, `slug TEXT UNIQUE NOT NULL`, `description TEXT`, `target_amount_vnd BIGINT NOT NULL CHECK (target_amount_vnd > 0)`, `raised_amount_vnd BIGINT NOT NULL DEFAULT 0`, `trees_target INT`, `status TEXT NOT NULL`, `starts_at TIMESTAMPTZ`, `ends_at TIMESTAMPTZ`, `created_at`, `updated_at`.
- `donations`: `id UUID PK`, `payment_intent_id UUID UNIQUE NOT NULL` (logical ref to `payments.payment_intents`), `campaign_id UUID FK -> donations.campaigns`, `donor_user_id UUID` (logical ref), `donor_display_name TEXT NOT NULL`, `is_anonymous BOOLEAN NOT NULL DEFAULT false`, `amount_vnd BIGINT NOT NULL CHECK (amount_vnd > 0)`, `message TEXT`, `paid_at TIMESTAMPTZ NOT NULL`, `created_at TIMESTAMPTZ NOT NULL`.
- `csr_sponsors`: `id UUID PK`, `organization_name TEXT NOT NULL`, `contact_email TEXT NOT NULL`, `tier TEXT NOT NULL`, `committed_amount_vnd BIGINT NOT NULL`, `status TEXT NOT NULL`, `created_at`, `updated_at`.

### Schema `community` (`Modules.Community` — Vertical Slices: `Posts/`, `Events/`, `Inquiries/`)
- `posts`: `id UUID PK`, `author_id UUID NOT NULL` (logical ref), `title VARCHAR(255) NOT NULL`, `slug VARCHAR(300) UNIQUE NOT NULL`, `content TEXT NOT NULL`, `thumbnail_url TEXT`, `media_urls TEXT[]`, `metadata JSONB`, `view_count INT NOT NULL DEFAULT 0`, `like_count INT NOT NULL DEFAULT 0`, `comment_count INT NOT NULL DEFAULT 0`, `status VARCHAR(20) NOT NULL DEFAULT 'PUBLISHED'`, `moderation_status VARCHAR(20) NOT NULL DEFAULT 'PENDING'`, `created_at`, `updated_at`, `deleted_at`. Index: `(status, created_at DESC, id DESC) WHERE deleted_at IS NULL`.
- `comments`, `hashtags`, `post_tags`, `interactions` (normalized `snake_case`, zero cross-schema FKs).
- `events` & `event_registrations`: `current_participants <= max_participants` `CHECK`, `UNIQUE (event_id, LOWER(participant_email))`.
- `inquiries`: Unified `contacts` + `feedbacks` (`id UUID PK`, `inquiry_type TEXT CHECK (inquiry_type IN ('CONTACT','FEEDBACK'))`, `user_name`, `contact_info`, `message`, `status`, `created_at`, `updated_at`, `deleted_at`), retaining `gin_trgm_ops` search index.

### Schema `game` (`Modules.Game` — Unity *Chạm*, Server-Authoritative)
- `player_profiles`: `user_id UUID PK` (1–1 logical ref to `identity.users.id`, exposed to both Unity and Web profile), `display_name TEXT NOT NULL`, `level INT NOT NULL DEFAULT 1 CHECK (level >= 1)`, `exp BIGINT NOT NULL DEFAULT 0 CHECK (exp >= 0)`, `trees_planted INT NOT NULL DEFAULT 0`, `progress_data JSONB NOT NULL DEFAULT '{}'::jsonb`, `created_at`, `updated_at`.
- `wallets`: `user_id UUID PK FK -> game.player_profiles(user_id)`, `eco_coin_balance BIGINT NOT NULL DEFAULT 0 CHECK (eco_coin_balance >= 0)`, `version INT NOT NULL DEFAULT 0` (optimistic concurrency), `updated_at TIMESTAMPTZ NOT NULL`.
- `wallet_ledger_entries`: `id UUID PK`, `user_id UUID NOT NULL`, `entry_type TEXT NOT NULL CHECK (entry_type IN ('TOPUP_CREDIT','DONATION_REWARD','ITEM_PURCHASE','ADMIN_ADJUST'))`, `delta_amount BIGINT NOT NULL CHECK (delta_amount <> 0)`, `balance_after BIGINT NOT NULL CHECK (balance_after >= 0)`, `reference_type TEXT NOT NULL`, `reference_id TEXT NOT NULL`, `idempotency_key TEXT UNIQUE NOT NULL`, `created_at TIMESTAMPTZ NOT NULL`.
- `item_catalog` & `player_inventory`: Server-authoritative item prices, ownership, and quantity constraints.

### Schema `ai` (`Modules.AI`)
- `knowledge_documents`: `id UUID PK`, `source_type TEXT NOT NULL`, `title TEXT NOT NULL`, `content_hash TEXT NOT NULL`, `status TEXT NOT NULL`, `updated_at`.
- `knowledge_chunks`: `id UUID PK`, `document_id UUID NOT NULL FK -> ai.knowledge_documents`, `chunk_index INT NOT NULL`, `content TEXT NOT NULL`, `embedding VECTOR(768) NOT NULL` (HNSW cosine index), `metadata JSONB`.
- `moderation_logs` & `usage_logs`: Async moderation audit + per-user daily token/cost caps.

### Schema `shared` (Cross-Cutting Platform Infrastructure)
- `outbox_messages`: `id UUID PK`, `event_type TEXT NOT NULL`, `payload JSONB NOT NULL`, `occurred_at TIMESTAMPTZ NOT NULL`, `processed_at TIMESTAMPTZ`, `retry_count INT NOT NULL DEFAULT 0`, `last_error TEXT`.
- `inbox_messages`: `message_id UUID NOT NULL`, `consumer_module TEXT NOT NULL`, `processed_at TIMESTAMPTZ NOT NULL`, `PK (message_id, consumer_module)`.
- `audit_logs`: `id UUID PK`, `actor_user_id UUID`, `module TEXT NOT NULL`, `action TEXT NOT NULL`, `target_id TEXT`, `metadata JSONB`, `created_at TIMESTAMPTZ NOT NULL`.

---

## 3. Supabase Production Operations ($0 Safe)
1. **Connection Pooling:** `.NET 10` connects via Supavisor Transaction Pooler (`:6543`) with `Max Auto Prepare=0; No Reset On Close=true;` (prevents `42P05`).
2. **Retention (`500MB` Cap):** `pg_cron` job deletes processed `outbox_messages` > 14 days and `audit_logs` > 90 days.
3. **Backup:** Weekly/daily GitHub Actions workflow runs `pg_dump` over direct port `:5432` and encrypts the artifact before upload.
