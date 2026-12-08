# .NET 10 & DB-First Coding Standards (`eco-api`)

## 1. Naming, Language & Project Hygiene (100% English)
- **DO:** Use English for all C# symbols (`PascalCase`), SQL tables/columns (`snake_case` lowercase without quotes), routes (`/api/v1/kebab-case`), and API error codes/messages (`AUTH_INVALID_CREDENTIALS`, `PAYMENT_ORDER_NOT_FOUND`).
- **DON'T:** Mix Vietnamese and English in API responses (`"Post created successfully"` vs `"Bình luận thành công"`), misspell route parameters (`{oderCode}` -> `{orderCode}`), or mix `Interface/` vs `Interfaces/` and `Models/` vs `Entities/`.

## 2. Error Handling & Security
- **DO:** Use `Result<T>` + Global `IExceptionHandler` returning RFC 7807 `ProblemDetails` with `errorCode`. Validate inputs via `FluentValidation` and configs via `ValidateDataAnnotations().ValidateOnStart()`.
- **DO:** Protect every admin/private endpoint with `[Authorize(Roles/Policy)]`, and protect `/internal/jobs/*` with Google Cloud IAM / OIDC token or Secret Manager header.
- **DON'T:** Swallow exceptions inside `catch` and return `200 OK` (fatal in `PayOSService.VerifyAndProcessWebhook`), leak raw `ex.Message` in 500s, or hardcode redirect URLs in controllers.

## 3. EF Core 10, Npgsql 10 & Supabase Pooler
- **DO:** Use `AsNoTracking()` on read queries and batch lookups (`Where(x => ids.Contains(x.Id))`) to avoid N+1 loops (fix `CommunityService.GetPostsAsync`).
- **DO:** Configure Supabase Transaction Pooler (`:6543`) with `Max Auto Prepare=0; No Reset On Close=true;` in connection options to prevent `42P05` prepared statement errors.
- **DON'T:** Reference infrastructure SDKs (`CloudinaryDotNet`, `payOS`, `JwtBearer`, EF Design) in Domain/BO/Contracts assemblies.

## 4. Database, Money & Cloud Run Safety
- **DO:** Use `BIGINT` (VND / `ECO_COIN`) or `NUMERIC(18,2)` with `CHECK` constraints for money, `TIMESTAMPTZ NOT NULL DEFAULT now()` for audit timestamps, and immutable `wallet_ledger_entries` + `idempotency_key` for `Server-Authoritative` game economy.
- **DO:** Keep zero physical cross-schema Foreign Keys; enable RLS `deny-all` on all tables; generate Direct Signed Upload signatures for Cloudinary (bypassing Cloud Run's 32MB limit); send `MailKit` via port `587` (`StartTls`) behind `IEmailSender` without unawaited `Task.Run`.
- **DON'T:** Use `double`/`float` for money, store OTPs in PostgreSQL (use `HybridCache` + Upstash Redis), or rely on in-process background loops assuming always-on CPU on Cloud Run.
