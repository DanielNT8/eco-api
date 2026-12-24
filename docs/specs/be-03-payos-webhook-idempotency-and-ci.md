# Spec: PayOS Webhook Integrity, Fail-Fast `PayOSOptions` URLs, `Idempotency-Key` & Early CI/Gitleaks

- **Slug:** `be-03-payos-webhook-idempotency-and-ci`
- **Status:** `APPROVED` <!-- Change to APPROVED only after explicit user approval -->
- **Owner / Author:** `architect`
- **Target Repo:** `eco-api` (`Eco.sln`, `.NET 10 LTS`)
- **Related ADR / Debt ID:** `ADR-0001` / `BE-03` *(plus `.github/workflows/ci.yml` + `.github/dependabot.yml` pulled early from `BE-05`)*
- **Escalated Model Tier:** `inherit` *(Required: (a) money/payments/security, (b) cross-repo API contract sync with `eco-web-client` `FE-04`, (c) concurrency/idempotency, (e) > 5 files)*
- **Git Workflow:** Branch `feat/be-03-payos-webhook-idempotency-and-ci` (branched from local `main` carrying `6da8668` `docs(skills)`) -> open PR -> wait for green GitHub Actions CI -> merge into `main` (never push directly to `main`).

---

## 1. Objective & Non-Goals
- **Objective:** Eliminate PayOS webhook exception swallowing (which currently returns `200 OK` on invalid HMAC signatures and DB failures), move hardcoded `ReturnUrl`/`CancelUrl` into fail-fast `PayOSOptions`, enforce mandatory `Idempotency-Key` deduplication on `POST /api/donations` plus atomic SQL webhook state transitions (without modifying the legacy `userservices.transactionhistory` DB schema before `BE-06`), synchronize 6 new canonical RFC 7807 `ErrorCodes` with `eco-web-client` (`FE-04`), and pull `.github/workflows/ci.yml` + `.github/dependabot.yml` early from `BE-05` to gate all PRs.
- **Out of Scope (Non-Goals):**
  - Zero DB schema DDL / `ALTER TABLE` on Supabase (`payments.payment_intents`, `payments.webhook_events` raw JSONB log, `channel`, `BIGINT` money, and `UNIQUE (idempotency_key)` belong to `BE-06`).
  - Zero changes to `CommunityService` N+1 queries (`BE-04`).
  - Zero changes to Strategy/Adapter refactoring (`PaymentsController`, `PaymentWebhooksController`, `{oderCode}` route rename, `IPayOSService` split -> `BE-04b`).
  - Zero `EcoBO` SDK decoupling, Testcontainers, or `NetArchTest` (`BE-05`).
  - Zero reads, listings (`dotnet user-secrets list`), or edits to `UserSecrets` (`secrets.json`) or Render environment variables.

---

## 2. Design, DB, Contract & Security Changes

### 2.1 Absolute Secret-Handling Rule
- **NEVER** read, list, or modify `UserSecrets` (`secrets.json`) or Render environment variables.
- Only add empty template keys `"ReturnUrl": ""` and `"CancelUrl": ""` under `"PayOSOptions"` in `EcoAPI/appsettings.json` so the owner can populate `UserSecrets` and Render manually.
- `tests/EcoAPI.Tests` continues stripping `secrets.json` inside `WebApplicationFactory` and injecting obvious low-entropy test values (e.g., `https://eco.test/donation/return`, `https://eco.test/donation/cancel`).

### 2.2 `PayOSOptions` Fail-Fast URLs
- **Files:** `EcoBO/Options/PayOSOptions.cs`, `EcoAPI/appsettings.json`, `EcoService/Services/PayOSService.cs`.
- Add required URL-validated properties (already bound with `.ValidateDataAnnotations().ValidateOnStart()` in `Program.cs`):
  ```csharp
  [Required(AllowEmptyStrings = false)]
  [Url]
  public string ReturnUrl { get; set; } = string.Empty;

  [Required(AllowEmptyStrings = false)]
  [Url]
  public string CancelUrl { get; set; } = string.Empty;
  ```
- Update `EcoAPI/appsettings.json` `"PayOSOptions"` section template (all secret/URL values remain `""`):
  ```json
  "PayOSOptions": {
    "ClientId": "",
    "ApiKey": "",
    "ChecksumKey": "",
    "PartnerCode": "",
    "ReturnUrl": "",
    "CancelUrl": ""
  }
  ```
- In `PayOSService` constructor: pass `settings.PartnerCode` to `new PayOS(settings.ClientId, settings.ApiKey, settings.ChecksumKey, settings.PartnerCode)` when `!string.IsNullOrWhiteSpace(settings.PartnerCode)`.

### 2.3 Mandatory `Idempotency-Key` on `POST /api/donations` (Zero DB DDL Before `BE-06`)
- **Controller (`EcoAPI/Controllers/DonationController.cs`):**
  - Update `Donation` action signature to accept `[FromHeader(Name = "Idempotency-Key")] string? idempotencyKey` (exposes header in `/openapi/v1.json`) and `CancellationToken cancellationToken`.
  - Header validation (before calling `IPayOSService`):
    - Missing or whitespace -> throw `BusinessRuleException(ErrorCodes.PAYMENT_IDEMPOTENCY_KEY_REQUIRED, "The Idempotency-Key header is required.")` (`400 Bad Request`).
    - Trim and validate regex `^[A-Za-z0-9._:-]{1,128}$` -> mismatch throws `BusinessRuleException(ErrorCodes.PAYMENT_IDEMPOTENCY_KEY_INVALID, "The Idempotency-Key header must be 1 to 128 URL-safe ASCII characters.")` (`400 Bad Request`).
  - Remove hardcoded `cancelUrl`/`returnUrl` (`"https://www.eco.info.vn/"`) and remove the redundant `try/catch` in `DonationController.Donation` (centralize error translation cleanly in `PayOSService` + `GlobalExceptionHandler`).
  - Add `[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]` to OpenAPI metadata.
- **Idempotency Store (`IPaymentIdempotencyStore` / `MemoryPaymentIdempotencyStore`):**
  - Interface: `EcoService/Interfaces/IPaymentIdempotencyStore.cs`.
  - Implementation: `EcoAPI/Infrastructure/MemoryPaymentIdempotencyStore.cs`, registered in `EcoAPI/Program.cs` via `builder.Services.AddMemoryCache();` and `builder.Services.AddSingleton<IPaymentIdempotencyStore, MemoryPaymentIdempotencyStore>();`.
  - **Single-flight concurrency guard:** fixed **256-stripe `SemaphoreSlim[]`** indexed by SHA-256 hash of the normalized key modulo `256`, so concurrent duplicate requests serialize cleanly with zero unbounded lock dictionary leaks.
  - **Payload fingerprint:** canonical SHA-256 hash of `$"{amount}|{normalizedDescription}"` where `normalizedDescription = string.IsNullOrWhiteSpace(req.Description) ? "Donation" : req.Description.Trim()`.
  - **Behavior:**
    - Cache hit with **matching fingerprint** -> return cached `DonationResponse` immediately without calling PayOS or DB again.
    - Cache hit with **different fingerprint** -> throw `ConflictException(ErrorCodes.PAYMENT_IDEMPOTENCY_CONFLICT, "This Idempotency-Key was already used with a different payment payload.")` (`409 Conflict`).
    - Cache miss -> generate collision-free monotonic `orderCode` (thread-safe `Interlocked` loop over `DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()`), call PayOS using `PayOSOptions.CancelUrl` / `PayOSOptions.ReturnUrl`, persist `Transactionhistory` (`CreatedAt = DateTime.UtcNow`), and cache `{ Fingerprint, Response }` in `IMemoryCache` for **30 minutes** (`AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30)`).
    - **Failed PayOS or DB calls are NOT cached** so the client can safely retry with the same `Idempotency-Key`.
  - Add explicit tracking comment:
    `// TODO(BE-06): migrate idempotency persistence from IMemoryCache to payments.payment_intents UNIQUE(idempotency_key)`
  - *Note:* `IMemoryCache` provides single-instance protection (`max-instances=1` on Render/Cloud Run free tiers) until `BE-06` promotes idempotency into Postgres `UNIQUE(idempotency_key)`.

### 2.4 Strict PayOS Webhook Verification, Amount Check & Atomic DB Update (`POST /api/donations/webhook`)
- **Controller (`EcoAPI/Controllers/DonationController.cs`):**
  - Remove `try/catch` and `Console.WriteLine` from `PayOSWebhook`.
  - Update OpenAPI annotations:
    - `[ProducesResponseType(StatusCodes.Status200OK)]`
    - `[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]`
    - `[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]`
  - Return `Ok(new { status = "processed" })`.
- **Service (`EcoService/Services/PayOSService.cs`):**
  - Remove the outer exception-swallowing `try/catch` and `Console.WriteLine` from `VerifyAndProcessWebhook`.
  - Exact execution flow:
    1. **Null / missing signature guard:** if `webhookBody is null || webhookBody.data is null || string.IsNullOrWhiteSpace(webhookBody.signature)` -> log warning (NO signature/secret logged) and throw `BusinessRuleException(ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE, "Invalid or missing PayOS webhook signature.")` (`400`).
    2. **Narrow HMAC verification:** wrap **ONLY** `_client.verifyPaymentWebhookData(webhookBody)` in `try/catch` -> on any exception, log warning with `orderCode` (no secrets/raw signature) and throw `BusinessRuleException(ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE, "Invalid PayOS webhook signature.")` (`400`).
    3. **Structured audit log:** log via `ILogger<PayOSService>` (`OrderCode`, `Code`, `Amount`, `Reference` — never raw signature or secrets) with comment:
       `// TODO(BE-06): persist raw webhook JSONB payload in payments.webhook_events`
    4. **Lookup transaction:** `var transaction = await _transactionRepo.GetByOrderCodeAsync(orderCodeStr);`
       - If `transaction is null` -> log warning (`unknown orderCode`, covers PayOS confirm-webhook probe `orderCode: 123`) and return cleanly (`200 OK`, idempotent no-op).
       - If `string.Equals(transaction.Status?.Trim(), "PAID", StringComparison.OrdinalIgnoreCase)` -> log info and return cleanly (`200 OK`, idempotent no-op).
    5. **Success code gate:** if `!string.Equals(data.code, "00", StringComparison.Ordinal)` -> log info and return cleanly (`200 OK`, do not mark `PAID`).
    6. **Amount verification:** if `transaction.Amount is null || Math.Abs(transaction.Amount.Value - data.amount) > 0.01` -> log warning (`expected` vs `received`), refuse to update status or overwrite `Amount`, and throw `BusinessRuleException(ErrorCodes.PAYMENT_WEBHOOK_AMOUNT_MISMATCH, "Webhook payment amount does not match recorded transaction amount.")` (`400`).
    7. **Atomic SQL transition:** call new `ITransactionHistoryRepository.TryMarkAsPaidAsync(string orderCode, DateTime paidAtUtc, CancellationToken cancellationToken = default)` implemented in `TransactionHistoryRepository` using EF Core 10 `ExecuteUpdateAsync`:
       - Filter: `t.OrderCode == orderCode && t.DeletedAt == null && (t.Status == null || t.Status.ToUpper().Trim() != "PAID")`
       - Setters: `Status = "PAID"`, `DateTrade = paidAtUtc`, `UpdatedAt = paidAtUtc` (does **NOT** overwrite `Amount`; pure UTC).
       - If `rowsAffected == 0` -> log concurrent duplicate acknowledgement and return cleanly (`200 OK`).
       - Any DB/EF/Npgsql exception propagates uncaught to `GlobalExceptionHandler` -> **`500 Internal Server Error`** (`INTERNAL_SERVER_ERROR`, zero `ex.Message` leak) so PayOS automatically retries.
- **Testability note:** Keep `verifyPaymentWebhookData` executing the real `Net.payOS` HMAC verification logic against dummy `PayOSOptions` keys in tests. For `createPaymentLink` unit tests without live PayOS HTTP calls, inject a thin optional/internal seam or delegate inside `PayOSService` (without introducing unnecessary abstractions outside `Allowed Files`).

### 2.5 API Contract Sync (`api-contract-sync` -> `eco-web-client` `FE-04`)
- Add 6 new canonical constants to `EcoBO/Common/ErrorCodes.cs` (total grows from **22 -> 28**, synced 1-to-1 with `eco-web-client/src/shared/lib/apiError.js`):

| ErrorCode | HTTP Status | Emitter | Meaning |
| :--- | :---: | :--- | :--- |
| `PAYMENT_IDEMPOTENCY_KEY_REQUIRED` | `400` | `eco-api` | Missing/blank `Idempotency-Key` header on `POST /api/donations` |
| `PAYMENT_IDEMPOTENCY_KEY_INVALID` | `400` | `eco-api` | Header fails `^[A-Za-z0-9._:-]{1,128}$` |
| `PAYMENT_IDEMPOTENCY_CONFLICT` | `409` | `eco-api` | Key reused with a different `(amount, description)` payload |
| `PAYMENT_WEBHOOK_INVALID_SIGNATURE` | `400` | `eco-api` | Missing or invalid PayOS HMAC signature |
| `PAYMENT_WEBHOOK_AMOUNT_MISMATCH` | `400` | `eco-api` | Webhook amount does not match stored transaction amount |
| `TURNSTILE_VERIFICATION_FAILED` | `403` | `FE-04` Edge Proxy *(reserved for `BE-07`)* | Missing or failed Cloudflare Turnstile `siteverify` check |

- **Rollout Coordination:** `BE-03` enforces `Idempotency-Key` immediately on `POST /api/donations`; `FE-04` (`Sponsor.jsx`) sends `Idempotency-Key` (`crypto.randomUUID()` reused on retry for identical payload). Merge/deploy `FE-04` together with (or before) `BE-03` production cutover.
- **OpenAPI Impact:** `/openapi/v1.json` documents the `Idempotency-Key` header parameter on `POST /api/donations`, `409 Conflict` response, and `400`/`500` `ProblemDetails` on `POST /api/donations/webhook`.

### 2.6 Early CI & Dependabot (Pulled from `BE-05`)
- **`.github/workflows/ci.yml`:**
  - Triggers on `push` (`branches: [main]`) and `pull_request`.
  - `permissions`: `contents: read`, `security-events: write`.
  - Steps:
    1. `actions/checkout@v4` (`fetch-depth: 0` for full Gitleaks scan).
    2. `gitleaks/gitleaks-action@v2` (uses `GITHUB_TOKEN`).
    3. Repository hygiene check: fail if any `.env*` (except `.env.example`) or `secrets.json` is tracked, AND verify via `jq` that secret/URL fields in `EcoAPI/appsettings.json` (`ConnectionStrings.DefaultConnection`, `JwtOptions.Key`, `PayOSOptions.{ClientId,ApiKey,ChecksumKey,PartnerCode,ReturnUrl,CancelUrl}`, `CloudinaryOptions.{CloudName,ApiKey,ApiSecret}`) remain `""`.
    4. `actions/setup-dotnet@v4` (`global-json-file: global.json`).
    5. `dotnet restore Eco.sln`.
    6. `dotnet build Eco.sln --no-restore -c Release --nologo`.
    7. `dotnet test Eco.sln --no-build -c Release --nologo`.
- **`.github/dependabot.yml`:** weekly updates for `nuget` and `github-actions` at `/`.

---

## 3. Allowed Files (Strict Scope for `implementer` & `qa-guardian`)

### Production Code (`implementer`)
- `EcoBO/Common/ErrorCodes.cs`
- `EcoBO/Options/PayOSOptions.cs`
- `EcoAPI/appsettings.json`
- `EcoAPI/Program.cs`
- `EcoAPI/Controllers/DonationController.cs`
- `EcoAPI/Infrastructure/MemoryPaymentIdempotencyStore.cs` *(new)*
- `EcoRepository/Interfaces/ITransactionHistoryRepository.cs`
- `EcoRepository/Repositories/TransactionHistoryRepository.cs`
- `EcoService/Interfaces/IPayOSService.cs`
- `EcoService/Interfaces/IPaymentIdempotencyStore.cs` *(new)*
- `EcoService/Services/PayOSService.cs`
- `.github/workflows/ci.yml` *(new)*
- `.github/dependabot.yml` *(new)*

### Tests (`qa-guardian`)
- `tests/EcoAPI.Tests/Fixtures/EcoApiWebApplicationFactory.cs`
- `tests/EcoAPI.Tests/OptionsValidationTests.cs`
- `tests/EcoAPI.Tests/PayOSWebhookAndIdempotencyTests.cs` *(new)*

---

## 4. Acceptance Criteria
- [ ] Missing or invalid PayOS HMAC signature returns `400 Bad Request` (`application/problem+json`, `errorCode: "PAYMENT_WEBHOOK_INVALID_SIGNATURE"`) and never returns `200 OK`.
- [ ] Valid PayOS webhook with unknown `orderCode` (including test probe `123`) returns `200 OK` without DB error.
- [ ] Valid PayOS webhook with duplicate delivery / already `PAID` / concurrent race (`TryMarkAsPaidAsync` returning `0` rows) returns `200 OK` and processes only once.
- [ ] Valid PayOS webhook with mismatched `amount` returns `400 Bad Request` (`PAYMENT_WEBHOOK_AMOUNT_MISMATCH`), leaves transaction `PENDING`, and never overwrites `Amount`.
- [ ] Simulated DB exception during webhook processing bubbles to `GlobalExceptionHandler` and returns `500 Internal Server Error` (`INTERNAL_SERVER_ERROR`) with zero `ex.Message` leak so PayOS retries.
- [ ] `POST /api/donations` rejects missing `Idempotency-Key` (`400`, `PAYMENT_IDEMPOTENCY_KEY_REQUIRED`) and malformed key (`400`, `PAYMENT_IDEMPOTENCY_KEY_INVALID`).
- [ ] Replaying identical `Idempotency-Key` + payload (sequential or concurrent) returns the cached `DonationResponse` with exactly 1 payment creation call; reusing the same key with a different payload returns `409 Conflict` (`PAYMENT_IDEMPOTENCY_CONFLICT`); failed PayOS/DB calls are NOT cached.
- [ ] `PayOSOptions.ReturnUrl` and `PayOSOptions.CancelUrl` are enforced via `ValidateDataAnnotations().ValidateOnStart()` (`[Required]`, `[Url]`); `EcoAPI/appsettings.json` keeps both as `""` and contains zero secrets.
- [ ] Zero `Console.WriteLine` calls and zero hardcoded `eco.info.vn` URLs remain in `DonationController.cs` and `PayOSService.cs`.
- [ ] `EcoBO/Common/ErrorCodes.cs` defines all 28 canonical English codes matching `eco-web-client/src/shared/lib/apiError.js`.
- [ ] `.github/workflows/ci.yml` and `.github/dependabot.yml` are valid and pass on PR once pushed.
- [ ] `dotnet build Eco.sln --nologo -c Release` and `dotnet test Eco.sln --nologo -c Release` pass with zero errors.

---

## 5. Verification Commands
```powershell
dotnet --version
dotnet build Eco.sln --nologo -c Release
dotnet test Eco.sln --nologo -c Release
Select-String -Path 'EcoAPI\Controllers\DonationController.cs','EcoService\Services\PayOSService.cs' -Pattern 'Console\.WriteLine|eco\.info\.vn'
git status -sb
```

---

## 6. Execution Handoff Checklist
- [x] User reviewed and flipped `Status` to `APPROVED`
- [ ] Execute `implementer` + `qa-guardian` with `Model: "inherit"` on branch `feat/be-03-payos-webhook-idempotency-and-ci`
- [ ] Run `pr-reviewer` (`Model: "inherit"`) before committing
- [ ] Sync living docs (`docs/TECH_DEBT.md`, `docs/ARCHITECTURE.md`) via `pr-changelog-sync`, push feature branch, open PR, wait for green GitHub Actions CI, and merge into `main`
