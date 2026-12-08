# API Contract Sync Reference (`eco-api` <-> `eco-web-client` / Unity)

## 1. Module Surface & Client Mapping
| `eco-api` Module | Route Prefix | Consumers |
| :--- | :--- | :--- |
| `Modules.Identity` | `/api/v1/auth/*`, `/api/v1/users/*` | `eco-web-client` (`features/auth`, `features/admin`) + `eco-game-client` (Unity) |
| `Modules.Payments` | `/api/v1/payments/*`, `/api/v1/webhooks/payos` | Web + Unity (create intent); PayOS (direct Cloud Run webhook) |
| `Modules.Donations` | `/api/v1/donations/*`, `/api/v1/campaigns/*` | `eco-web-client` (`features/donations`, `features/admin`) |
| `Modules.Community` | `/api/v1/community/*`, `/api/v1/events/*`, `/api/v1/inquiries/*` | `eco-web-client` (`features/community`, `events`, `admin`) |
| `Modules.Game` | `/api/v1/game/*` | `eco-game-client` (Unity direct Cloud Run) + `eco-web-client` (`features/game-profile`) |
| `Modules.AI` | `/api/v1/ai/*` | `eco-web-client` (`features/ai-assistant`, `features/admin`, SSE via proxy) |
| `Host` (Internal/BFF) | `/api/v1/admin/dashboard`, `/internal/jobs/*` | Admin Portal (`/admin/dashboard`); Cloud Scheduler / `pg_cron` (OIDC/secret) |

## 2. Standard Envelopes & Error Format
- **Error Format:** RFC 7807 `ProblemDetails` (`type`, `title`, `status`, `detail`, `traceId`, `errors`, `errorCode`).
- **Error Language Rule:** `eco-api` returns 100% English `errorCode` (e.g., `AUTH_INVALID_CREDENTIALS`, `PAYMENT_DUPLICATE_ORDER`, `GAME_INSUFFICIENT_COINS`) and English `detail`; `eco-web-client` maps `errorCode` to Vietnamese/English UI copy.
- **Pagination:** Keyset/Cursor pagination (`items`, `nextCursor`, `hasMore`) for feeds/logs; offset `PagedResult<T>` only for bounded Admin tables.
- **Timestamps & Money:** UTC ISO-8601 (`DateTimeOffset`) and integer `long` VND / `ECO_COIN` (zero floats).
- **Direct Media Upload:** `POST /api/v1/media/upload-signature` returns Cloudinary signed params; client uploads directly to Cloudinary, then submits URL to `eco-api`.
