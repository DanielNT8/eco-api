# .NET 10 & DB-First Coding Standards (`eco-api`)

## 1. Naming, Verbs & File Organization (100% English)
| Concept | DO (Standard) | DON'T (Anti-Pattern) |
| :--- | :--- | :--- |
| **Config Classes** | `*Options` (`PayOSOptions`, `CloudinaryOptions`, `SmtpEmailOptions`, `GoogleOAuthOptions`, `JwtOptions`) | `*Settings` |
| **DTO Files & Suffixes** | 1 class/file; `*Request`, `*Query`, `*Response`, `*Dto` (`PostDto.cs`, `ContactQuery.cs`) | Multi-class files (`AuthRequests.cs`, `DashboardResponse.cs`), `PostDTOs.cs`, `*FilterParam` |
| **Folders & Entities** | Consistent `Interfaces/`, `Entities/`, `DTOs/`, `PaymentIntent` / `Donation` | Mixing `Interface/` vs `Interfaces/`, `Models/` vs `Entities/`, `Transactionhistory` |
| **Method Verbs & Routes** | Services: `Create/Update/Delete*Async`; Repos: `Add/Update/Remove/GetByIdAsync`; `{orderCode}` | `DonationController.Donation`, missing `Async` (`VerifyAndProcessWebhook`), `{oderCode}` |
| **Error Language** | 100% English `errorCode` + `ProblemDetails` (`AUTH_INVALID_CREDENTIALS`, `PAYMENT_ORDER_NOT_FOUND`) | Mixing VN/EN messages (`"Post created successfully"` vs `"Bình luận thành công"`) |

## 2. 2-Tier Strategy / Adapter Naming (Vendor Isolation)
| Concern | Vendor-Agnostic Tier (`Application / Contracts / API`) | Vendor Adapter & Options (`Infrastructure`) |
| :--- | :--- | :--- |
| **Payments** | `PaymentsController`, `PaymentWebhooksController` (`/api/v1/webhooks/payments/{provider}`), `IPaymentService`, `ICheckoutPaymentGateway`, `IPaymentGatewayResolver`, `IIapReceiptVerifier` | `PayOSPaymentGateway` + `PayOSOptions` |
| **Media** | `IMediaUploadSigner` (returns signed params; never expose `ImageUploadResult`) | `CloudinaryMediaStorage` + `CloudinaryOptions` |
| **Email & OAuth** | `IEmailSender`, `ISocialAuthProvider` | `SmtpMailKitEmailSender` + `SmtpEmailOptions`, `GoogleAuthProvider` + `GoogleOAuthOptions` |

## 3. Error Handling & Security
- **DO:** Use `Result<T>` + Global `IExceptionHandler` returning RFC 7807 `ProblemDetails`. Validate inputs via `FluentValidation` and options via `ValidateDataAnnotations().ValidateOnStart()`.
- **DO:** Configure `JwtBearerOptions` lazily via `AddOptions<JwtBearerOptions>(...).Configure<IOptions<JwtOptions>>(...)` alongside `ValidateDataAnnotations().ValidateOnStart()`, and strip `secrets.json` inside `WebApplicationFactory` tests so developer `UserSecrets` are never read.
- **DO:** Protect every admin/private endpoint with `[Authorize(Roles/Policy)]`, and `/internal/jobs/*` with OIDC token / Secret Manager header.
- **DON'T:** Swallow exceptions in `catch` returning `200 OK` (fatal in PayOS webhook), leak raw `ex.Message` in 500s, hardcode redirect URLs, read config eagerly via `Configuration.GetSection(...).Get<T>()` inside `Program.cs` (bypasses `ValidateOnStart()`), or pass SDK types (`WebhookType`, `ImageUploadResult`) into Controllers/Interfaces.

## 4. EF Core 10, DB-First & Cloud Run Safety
- **DO:** Always use `.AsNoTracking()` for read-only EF Core queries (including lookup queries before `ExecuteUpdateAsync`), and guard every legacy `double` monetary comparison with `double.IsFinite(...)` until `BE-06` migrates money columns to `BIGINT`.
- **DO:** Call `_context.ChangeTracker.Clear()` at the start of every `CreateExecutionStrategy().ExecuteAsync(...)` lambda that invokes `SaveChangesAsync`, and enforce identical SQL `ORDER BY` row-lock ordering (e.g., `tag_name`) across concurrent upsert and decrement transactions to prevent `40P01` deadlocks.
- **DO:** `AsNoTracking()` on reads; batch lookups (`Contains`/`ANY`) to eliminate N+1; configure Supabase Pooler `:6543` with `Max Auto Prepare=0; No Reset On Close=true;`.
- **DO:** Author versioned SQL migrations in `database/migrations/`, use `BIGINT`/`NUMERIC` for money, `TIMESTAMPTZ NOT NULL DEFAULT now()`, `channel` + `UNIQUE(provider, external_transaction_id)` on `payment_intents`, immutable `wallet_ledger_entries` (`idempotency_key`), zero cross-schema FKs, and RLS `deny-all`.
- **DON'T:** Reference infrastructure SDKs in Domain/BO/Contracts, use `double` for money, store OTPs in Postgres (use `HybridCache` + Upstash Redis), or rely on long-lived in-process background loops on Cloud Run.
