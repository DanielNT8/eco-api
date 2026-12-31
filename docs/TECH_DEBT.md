# Master Backend Backlog & Technical Debt — `eco-api` (`EcoWebPage`)

> Every task below must be executed via an `APPROVED` Spec in `docs/specs/<slug>.md` (zero edits > 2 files without a spec).

## Summary Matrix

| ID | Phase | Priority | Title | Key Risk / Focus |
| :--- | :---: | :---: | :--- | :--- |
| **BE-00** | 1 | P0 | **[DONE]** Rename `EcoWebPage` -> `eco-api` (`Eco.sln`) | Completed: `Eco.sln`, local `eco-api` folder & GitHub remote synced |
| **BE-01** | 1 | P0 | **[DONE]** Upgrade to `.NET 10 LTS` + Built-in OpenAPI + `Scalar.AspNetCore` | Completed: `net10.0`, CPM, `/openapi/v1.json` + `/scalar/v1`, pure-UTC |
| **BE-02** | 1 | P0 | **[DONE]** Fix `ContactController` & `FeedbackController` AuthZ + `ProblemDetails` | Completed: Admin AuthZ, fail-fast `*Options`, `FluentValidation`, 22 RFC 7807 `ErrorCodes`, `EcoAPI.Tests` (`35/35`) |
| **BE-03** | 1 | P0 | **[DONE]** Fix PayOS Webhook Swallow + Hardcoded URLs + Idempotency | Completed: strict PayOS HMAC/amount check, atomic `ExecuteUpdateAsync`, `PayOSOptions` URLs, `Idempotency-Key` + 28 `ErrorCodes`, CI/Gitleaks + Dependabot, `EcoAPI.Tests` (`61/61`) |
| **BE-04** | 1 | P1 | **[DONE]** Eliminate N+1 Queries in `CommunityService` & `EventService` | Completed: O(1) batch reads, `.AsNoTracking()`, atomic `unnest/ON CONFLICT` hashtag counts, soft-delete `DELETE /api/community/posts/{id}`, early `Testcontainers.PostgreSql` (`101/101`) |
| **BE-04b** | 1 | P1 | 2-Tier Strategy/Adapter Abstraction & Naming Standardization | Decouple PayOS/Cloudinary SDKs; unify DTO/folder/verb names |
| **BE-05** | 1 | P1 | Decouple `EcoBO`, Direct Signed Upload & `NetArchTest` | CI/Gitleaks + Dependabot (`BE-03`) & `Testcontainers.PostgreSql` (`BE-04`) already completed early |
| **BE-06** | 2 | P1 | Execute DB-First 6-Schema Rebuild (`DATABASE_DESIGN.md`) | Fix 10 Supabase audit defects, RLS `deny-all`, `:6543` pooler |
| **BE-07** | 2 | P1 | Restructure `eco-api` + Migrate & Safely Delete `EcoIdentity` | `Modules.Identity` + Redis OTP + 4-step `EcoIdentity` deletion |
| **BE-08** | 2 | P1 | Deploy `eco-api` to Google Cloud Run & Retire Render | Secret Manager, Cloud Scheduler OIDC jobs, Sentry + Serilog |
| **BE-09a** | 3 | P2 | Audit Legacy Unity *Chạm* Game Repo & DB | `db_blueprint` SQL audit, migration script, Unity cutover plan |
| **BE-09** | 3 | P2 | Implement `Modules.Game` (`game.*`, Server-Authoritative) | Immutable `wallet_ledger_entries`, Outbox top-up/rewards |
| **BE-10** | 4 | P2 | Implement `Modules.AI` (`ai.*`) | Async moderation, `pgvector` RAG, Admin Analytics Copilot |

---

## Step-by-Step Task Details

### Phase 1 — Stabilize Core, Security, `.NET 10 LTS` & Abstractions

#### `BE-00` — Rename Repo `EcoWebPage` -> `eco-api` (`Eco.sln`) *[DONE]*
- **Hiện trạng:** Hoàn tất toàn bộ Chặng 0: đã đổi `EcoWebPage.sln` -> `Eco.sln`, đổi tên GitHub repo & thư mục local sang `eco-api`, cập nhật `origin` thành `https://github.com/DanielNT8/eco-api.git` và push xong.
- **Các bước xử lý:**
  1. `[DONE]` Đổi `EcoWebPage.sln` -> `Eco.sln` và cập nhật `AGENTS.md`, `dotnet-safe-refactor/SKILL.md`, `docs/specs/_template.md`.
  2. `[DONE]` Đóng Antigravity rồi đổi tên repository trên GitHub `DanielNT8/EcoWebPage` -> `eco-api` (GitHub tự redirect URL cũ).
  3. `[DONE]` Đổi tên thư mục local `EcoWebPage` -> `eco-api`, chạy `git remote set-url origin https://github.com/DanielNT8/eco-api.git`, và đặt tên service Cloud Run là `eco-api`.
  4. `[DONE]` Mở lại Antigravity tại workspace `eco-api` cho phiên Chặng 1 mới.
- **Tiêu chí hoàn thành:** `dotnet build Eco.sln --nologo` pass tại thư mục `eco-api`; Git remote mới hợp lệ.

#### `BE-01` — Upgrade to `.NET 10 LTS`, `Directory.Packages.props` & `Scalar.AspNetCore` *[DONE]*
- **Hiện trạng:** Hoàn tất nâng cấp toàn bộ `Eco.sln` lên `.NET 10 LTS` (`10.0.405`, khóa bởi `global.json`), quản lý gói tập trung qua `Directory.Packages.props` (`CentralPackageTransitivePinningEnabled=true`, ghim chính xác `EF Core 10.0.16`, `Npgsql 10.0.4`, `Microsoft.AspNetCore.OpenApi 10.0.16`, `Scalar.AspNetCore 2.21.0`, `payOS 1.0.9`), chuẩn hóa `Dockerfile` (`aspnet:10.0` / `sdk:10.0`), `efpt.config.json` (`CodeGenerationMode: 6`), chuẩn hóa Pure-UTC (xóa `ToVietnamTime()`, `FeedbackService` dùng `DateTime.UtcNow`), và gắn `[ProducesResponseType]` trên 7 controller đang hoạt động.
- **Các bước xử lý:**
  1. `[DONE]` Cài đặt **.NET 10 LTS SDK** (`10.0.405`) và thêm `global.json` (`10.0.100`, `rollForward: latestFeature`).
  2. `[DONE]` Tạo `Directory.Packages.props` ở root (ghim phiên bản cố định, tránh lỗi `NU1011`), đồng bộ 4 `.csproj` sang `net10.0`, nâng `Dockerfile` sang `sdk:10.0` / `aspnet:10.0` (`COPY Directory.Packages.props` & `global.json` trước `dotnet restore`).
  3. `[DONE]` Kiểm chứng tương thích `payOS 1.0.9`, `InvariantGlobalization=true` + `Npgsql 10` (`/health` `200 Healthy`), Docker build (`eco-api:net10-check`), và cập nhật `EcoBO/efpt.config.json` sang `CodeGenerationMode: 6`.
  4. `[DONE]` Gỡ `Swashbuckle.AspNetCore`; bật Built-in OpenAPI + `Scalar.AspNetCore` kèm `BearerSecuritySchemeTransformer` (`Microsoft.OpenApi` v2) và `[ProducesResponseType]` trên 7 controller.
- **API Contract Sync (`api-contract-sync` -> `FE-05`):** Đường dẫn OpenAPI 3.1.1 chính thức của `eco-api` là **`/openapi/v1.json`** (thay thế `/swagger/v1/swagger.json`), UI tại **`/scalar/v1`**. `eco-web-client` sẽ dùng `/openapi/v1.json` làm nguồn sinh type `openapi-typescript` ở `FE-05`.
- **Tiêu chí hoàn thành:** `dotnet build Eco.sln --nologo -c Release`, `/openapi/v1.json`, `/scalar/v1`, `/health` (`200 Healthy`), và `docker build` đều PASS.

#### `BE-02` — Fix AuthZ Holes (`ContactController`, `FeedbackController`), Fail-Fast `*Options` & RFC 7807 `ProblemDetails` *[DONE]*
- **Hiện trạng:** Hoàn tất toàn bộ hạng mục bảo mật và chuẩn hóa lỗi tầng API: đã gắn `[Authorize(Roles = "Admin")]` cho `ContactController` (`GET/{id}`, `DELETE/{id}`) và `FeedbackController` (`GET`, `GET/{id}`, `PUT/{id}`, `DELETE/{id}` — giữ `POST` public), sửa parse claim `Guid.TryParse` ở `CommunityController` & `EventController`, xóa `WeatherForecast*`, `_checksumKey` và `using` trùng; nâng cấp `EcoBO/Options/{JwtOptions,PayOSOptions,CloudinaryOptions,DatabaseOptions}` kèm `ValidateDataAnnotations().ValidateOnStart()` (`JwtOptions.Key` `[MinLength(32)]`) và cấu hình `JwtBearerOptions` qua `IOptions<JwtOptions>`; thêm `FluentValidation` (`ValidationActionFilter` + 10 validator), `GlobalExceptionHandler` (`IExceptionHandler`), `UseStatusCodePages`, và 22 mã `ErrorCodes` tiếng Anh chuẩn RFC 7807 `ProblemDetails` (đã đồng bộ 1-to-1 với `eco-web-client` ở `FE-02`).
- **Các bước xử lý:**
  1. `[DONE]` Gắn `[Authorize(Roles = "Admin")]` cho mọi endpoint quản trị ở `ContactController` và `FeedbackController`; xóa `using` trùng, `WeatherForecast*`, và `_checksumKey`.
  2. `[DONE]` Đổi `*Settings` -> `*Options` (kèm section key `JwtOptions`, `PayOSOptions`, `CloudinaryOptions`), chuẩn hóa `appsettings.json` mẫu rỗng, và bật `ValidateDataAnnotations().ValidateOnStart()`.
  3. `[DONE]` Thêm `FluentValidation` + Global `IExceptionHandler` + `JwtBearerEvents` trả chuẩn RFC 7807 `ProblemDetails` (100% `errorCode` và `detail` tiếng Anh, không lộ `ex.Message`).
  4. `[DONE]` Dựng sớm `tests/EcoAPI.Tests` (`xUnit` + `WebApplicationFactory`, strip `secrets.json`, stub 7 service) và verify `35/35` test PASS + `/openapi/v1.json` `200 OK`.
- **Tiêu chí hoàn thành:** `dotnet build Eco.sln --nologo -c Release` (`0` lỗi), `dotnet test Eco.sln --nologo -c Release` (`35/35` PASS), `pr-reviewer` PASS, và xác thực thực tế `/health`, `/scalar/v1`, `401/403`, `400` validation, `404` đều PASS.

#### `BE-03` — Fix PayOS Webhook Integrity, Hardcoded URLs, Idempotency & Early CI/Gitleaks *[DONE]*
- **Hiện trạng:** Hoàn tất toàn bộ phạm vi không đổi schema DB trước `BE-06`: đã bỏ `try/catch` nuốt lỗi và `Console.WriteLine` trong `PayOSService.VerifyAndProcessWebhook` & `DonationController.PayOSWebhook` (chữ ký thiếu/sai -> `400` `PAYMENT_WEBHOOK_INVALID_SIGNATURE`, lệch số tiền/non-finite -> `400` `PAYMENT_WEBHOOK_AMOUNT_MISMATCH`, đơn không tồn tại gồm probe `123` / đã `PAID` / `code != "00"` -> `200 OK` idempotent, lỗi DB -> `500` để PayOS retry), cập nhật trạng thái nguyên tử bằng EF Core 10 `ExecuteUpdateAsync` (không ghi đè `Amount`), thêm `ReturnUrl`/`CancelUrl` fail-fast (`[Required, Url]`) vào `PayOSOptions` (giữ `""` mẫu trong `appsettings.json`), truyền `PartnerCode` cho `PayOS` client khi có giá trị, bắt buộc header `Idempotency-Key` trên `POST /api/donations` (`MemoryPaymentIdempotencyStore` 256-stripe `SemaphoreSlim[]` + `IMemoryCache` TTL 30p + SHA-256 fingerprint), đồng bộ 28 canonical `ErrorCodes` với `eco-web-client` (`FE-04`), và kéo sớm `.github/workflows/ci.yml` (`Gitleaks` + hygiene + `jq` kiểm tra `appsettings.json` rỗng + `.NET 10` build/test) cùng `.github/dependabot.yml` từ `BE-05`. *(Phần lưu DB bền vững `payments.payment_intents`, `payments.webhook_events` JSONB, `channel`, và `UNIQUE(provider, external_transaction_id)` giữ theo dõi ở `BE-06` qua `TODO(BE-06)`.)*
- **Các bước xử lý:**
  1. `[DONE]` Bỏ `try/catch` nuốt lỗi và `Console.WriteLine` trong webhook; xác thực HMAC chặt (`400`), kiểm tra số tiền chống `NaN` (`400`), cập nhật `PAID` nguyên tử (`ExecuteUpdateAsync`), để lỗi DB nổi lên `500` cho PayOS retry.
  2. `[DONE]` Đưa `ReturnUrl` / `CancelUrl` vào `PayOSOptions` (`[Required, Url]`, `ValidateOnStart()`) với key mẫu rỗng `""` trong `EcoAPI/appsettings.json`.
  3. `[DONE]` Bắt buộc `Idempotency-Key` (`IMemoryCache` single-flight 256-stripe, không cache lỗi, `409` khi lệch payload), đồng bộ 28 `ErrorCodes` với `FE-04`; chuyển đổi sang `payments.payment_intents` & `payments.webhook_events` JSONB ở `BE-06` (`TODO(BE-06)`).
  4. `[DONE]` Kéo sớm `.github/workflows/ci.yml` (`Gitleaks` + hygiene + `jq` + `.NET 10` build/test `-c Release`) + `.github/dependabot.yml` từ `BE-05` và bổ sung test (`61/61` PASS).
- **Tiêu chí hoàn thành:** `dotnet build Eco.sln --nologo -c Release` (`0` lỗi), `dotnet test Eco.sln --nologo -c Release` (`61/61` PASS), `pr-reviewer` PASS, kiểm tra local PASS.

#### `BE-04` — Eliminate N+1 Queries in `CommunityService` & `EventService` *[DONE]*
- **Hiện trạng:** Hoàn tất khử toàn bộ N+1 đọc và chuẩn hóa vòng đời hashtag kèm kiểm chứng trên PostgreSQL thật: `CommunityService.GetPostsAsync` chuyển sang batch `GetHashtagsByPostIdsAsync` + `GetLikedPostIdsAsync` (hằng số **2** SQL trang rỗng / **3** SQL ẩn danh / **4** SQL đăng nhập), `CommunityService.GetPostDetailBySlugAsync` tái sử dụng tag đã `.Include` sẵn và tăng `ViewCount` nguyên tử bằng `ExecuteUpdateAsync`, toàn bộ query chỉ đọc ở `CommunityRepository` & `EventRepository.GetEventBySlugAsync` bật `.AsNoTracking()` + lọc `DeletedAt == null`, và `EventService.GetEventsAsync` dùng batch `GetRegisteredEventIdsAsync` (**2** / **3** SQL). `CreatePostAsync` chuẩn hóa + khử trùng lặp + sort alphabet + validate max `50` ký tự/tag và dùng 1 transaction PostgreSQL `INSERT ... SELECT FROM unnest(@tagNames) ORDER BY t.tag_name ON CONFLICT (tag_name) DO UPDATE` (`ChangeTracker.Clear()` đầu retry). Bổ sung endpoint soft-delete `DELETE /api/community/posts/{id}` (Author hoặc Admin AuthZ, `ForbiddenException` `403`, `ExecuteUpdateAsync` có điều kiện `DeletedAt == null` + CTE `ORDER BY tag_name FOR UPDATE` giảm `usage_count` chặn sàn `>= 0`). Kéo sớm **`Testcontainers.PostgreSql` `4.17.0`** (`postgres:16-alpine`) + **`SqlQueryCounterInterceptor`** từ `BE-05` làm nền test 2 tầng lâu dài.
- **Các bước xử lý:**
  1. `[DONE]` Thêm batch repository queries (`GetHashtagsByPostIdsAsync`, `GetLikedPostIdsAsync`, `GetRegisteredEventIdsAsync`) dùng `Contains` + `.AsNoTracking()` và lọc `DeletedAt == null`.
  2. `[DONE]` Hoàn thiện tăng/giảm `usage_count` nguyên tử chống race/deadlock khi tạo bài và xóa mềm (`DELETE /api/community/posts/{id}`), kèm `CreatePostRequestValidator` max `50` ký tự/tag.
  3. `[DONE]` Kéo sớm `Testcontainers.PostgreSql` `4.17.0` + `SqlQueryCounterInterceptor` (`[Trait("Category", "Integration")]`) chứng minh O(1) SQL count & concurrency thật trên PostgreSQL (`96/96` Tier 1, `101/101` Tier 1+2 PASS).
- **API Contract Sync (`api-contract-sync` -> `FE-05`):** Bổ sung `DELETE /api/community/posts/{id}` (`204`/`401`/`403`/`404`) vào `/openapi/v1.json`; tái sử dụng nguyên vẹn **28** `ErrorCodes` hiện có (`AUTH_UNAUTHORIZED`, `AUTH_FORBIDDEN`, `POST_NOT_FOUND`), không cần sửa `eco-web-client`.
- **Tiêu chí hoàn thành:** `dotnet build Eco.sln --nologo -c Release` (`0` lỗi), Tier 1 (`96/96`) & Tier 1+2 Testcontainers PostgreSQL (`101/101`) PASS, số SQL query của `GetPostsAsync` & `GetEventsAsync` là hằng số O(1) bất kể `pageSize`, `pr-reviewer` PASS.

#### `BE-04b` — 2-Tier Strategy/Adapter Abstraction & Naming Standardization
- **Hiện trạng:** `IPayOSService`/`PayOSService` gộp thanh toán với lịch sử donation và để lọt `Net.payOS.Types.WebhookType` vào `DonationController`; `IMediaService` trả thẳng `CloudinaryDotNet.Actions.ImageUploadResult`/`VideoUploadResult`/`DeletionResult` ra `MediaController` (và nhận video 50MB vượt trần 32MB Cloud Run); các tên `*Settings`, `{oderCode}`, `VerifyAndProcessWebhook`, `PostDTOs.cs`, `Transactionhistory`, `DonationController.Donation`, `*FilterParam`, `Interface/` vs `Interfaces/`, `Models/` vs `Entities/`, file nhiều class (`AuthRequests.cs` 8 class, `DashboardResponse.cs` 3 class), và động từ CRUD không đồng nhất.
- **Các bước xử lý:**
  1. Tách thanh toán theo chuẩn Strategy/Adapter 2 tầng: `PaymentsController` + `PaymentWebhooksController` (`/api/v1/webhooks/payments/{provider}`), `IPaymentService`, `ICheckoutPaymentGateway`, `IPaymentGatewayResolver`, chừa `IIapReceiptVerifier` (interface cho Mobile IAP, chưa implement), `PayOSPaymentGateway` + `PayOSOptions`; chuyển `GetPublicDonationHistoryAsync` về `IDonationService`; bỏ `WebhookType` khỏi Controller.
  2. Bọc `IMediaService` thành `IMediaUploadSigner` + `CloudinaryMediaStorage` + `CloudinaryOptions` (trả DTO nội bộ, không trả SDK `*Result`).
  3. Đổi toàn bộ `*Settings` còn lại -> `*Options` (`SmtpEmailOptions`, `GoogleOAuthOptions`; `PayOSOptions`/`CloudinaryOptions`/`JwtOptions` đã xong ở `BE-02`); đặt adapter `SmtpMailKitEmailSender` (`IEmailSender`), `GoogleAuthProvider` (`ISocialAuthProvider`).
  4. Sửa tên & cấu trúc: `{oderCode}` -> `{orderCode}`, `VerifyAndProcessWebhook` -> `VerifyAndProcessWebhookAsync`, `PostDTOs.cs` -> `PostDto.cs`, `Transactionhistory` -> `PaymentIntent` / `Donation`, `DonationController.Donation(...)` -> `CreatePaymentIntentAsync` / `CreateDonationAsync`, chuẩn hóa `*FilterParam`/`*FilterRequest` -> `*Query`/`*Request` & `*Response`, đồng bộ `Interfaces/` & `Entities/`, tách `AuthRequests.cs` & `DashboardResponse.cs` thành 1 file/class, thống nhất động từ (`Create/Update/Delete` ở Service; `Add/Update/Remove/GetById` ở Repository).
- **Tiêu chí hoàn thành:** 0 kiểu SDK bên thứ ba xuất hiện ở Controllers/Interfaces; `dotnet build` pass 100%.

#### `BE-05` — Decouple Domain/BO, Direct Signed Upload & Test/CI Harness
- **Hiện trạng:** `EcoBO.csproj` chứa `CloudinaryDotNet`, `payOS`, `JwtBearer`, EF Design; upload media đi qua API RAM; chưa có test project hay GitHub Actions.
- **Các bước xử lý:**
  1. Gỡ sạch SDK hạ tầng khỏi `EcoBO`/Domain/Contracts.
  2. Triển khai `POST /api/v1/media/upload-signature` (`IMediaUploadSigner`) để trình duyệt upload thẳng lên Cloudinary (tránh trần 32MB Cloud Run).
  3. Mở rộng `tests/EcoAPI.Tests` (`xUnit` + `WebApplicationFactory` đã khởi tạo ở `BE-02`) với **`NetArchTest`** kiểm tra ranh giới module. *(GitHub Actions `.github/workflows/ci.yml` + `Gitleaks` + `.github/dependabot.yml` đã hoàn tất sớm ở `BE-03`; `Testcontainers.PostgreSql` `4.17.0` + `SqlQueryCounterInterceptor` đã hoàn tất sớm ở `BE-04`.)*
- **Tiêu chí hoàn thành:** CI chạy pass build, unit/integration tests, `NetArchTest` và secret scan trên mọi PR.

---

### Phase 2 — DB-First 6-Schema Rebuild, Modular Monolith & Cloud Run

#### `BE-06` — Execute 6-Schema DB-First Rebuild (`DATABASE_DESIGN.md`)
- **Hiện trạng:** 12 bảng hiện tại dính 10 lỗi (không có RLS, `double` tiền tệ, 5 FK chéo schema, `verification_codes` ở DB, `"PascalCase"` có ngoặc kép, `timestamp without time zone`, 5 index trùng, `web_logs` phình 500MB).
- **Các bước xử lý:**
  1. Viết versioned SQL migrations trong `database/migrations/` cho 6 schemas (`identity`, `payments`, `donations`, `community`, `game`, `ai`) + `shared` (gồm `channel` & `UNIQUE(provider, external_transaction_id)` trên `payments.payment_intents`).
  2. Tách `efpt.config.json` riêng cho từng module (`DbContext` độc lập theo schema).
  3. Bật RLS `deny-all` trên toàn bộ bảng, bỏ expose các schema nghiệp vụ trong Supabase Data API, cấu hình connection string `:6543` với `Max Auto Prepare=0; No Reset On Close=true;`.
- **Tiêu chí hoàn thành:** Migration chạy sạch trên Testcontainers & Supabase; `NetArchTest` & SQL verify 0 cross-schema FKs và 100% bảng bật RLS.

#### `BE-07` — Restructure `eco-api` (`Eco.sln`), Consolidate `Modules.Identity` & Safely Delete `EcoIdentity`
- **Hiện trạng:** `EcoIdentity` chạy rời, lưu OTP trong Postgres và Refresh Token dạng thô.
- **Các bước xử lý:**
  1. Tái cấu trúc `eco-api` (`Eco.sln`) thành `Host`, `SharedKernel`, và các module `Identity`, `Payments`, `Donations`, `Community`.
  2. Chuyển toàn bộ Auth/JWT `HS256`/Google OAuth từ `EcoIdentity` vào `Modules.Identity`; bổ sung Refresh Token Rotation + `family_id` reuse detection, **`.NET 10 HybridCache` + Upstash Redis Free** cho OTP (`HMAC-SHA256`, 5 phút) & Rate Limit, `SmtpMailKitEmailSender` cổng `587` `StartTls`, và `shared.audit_logs`.
  3. **Quy trình XÓA AN TOÀN 4 bước `EcoIdentity`:**
     - Bước 1: Xác nhận `Modules.Identity` chạy ổn định trên Cloud Run cho cả `eco-web-client` và Unity Game *Chạm*.
     - Bước 2: Xuất 1 file dự phòng ngoài workspace: `git -C EcoIdentity bundle create ..\..\EcoIdentity-backup.bundle --all`.
     - Bước 3: Xóa service `EcoIdentity` trên Render.
     - Bước 4: Xóa repo `EcoIdentity` trên GitHub, xóa thư mục local `EcoIdentity` và gỡ khỏi Antigravity workspace.
- **Tiêu chí hoàn thành:** Web & Unity đăng nhập/refresh/OTP chạy 100% qua `eco-api`; `EcoIdentity` được gỡ sạch an toàn sau backup.

#### `BE-08` — Deploy `eco-api` to Google Cloud Run (`asia-southeast1`) & Shut Down Render
- **Hiện trạng:** Đang chạy trên Render Free (750h/tháng, 512MB RAM, ngủ đông ~50s).
- **Các bước xử lý:**
  1. Chuẩn hóa `Dockerfile` (`.NET 10`, port `8080`, non-root user) và hướng dẫn từng bước cấu hình GCP: bật Cloud Run + Secret Manager + Cloud Scheduler, đặt `max-instances=1` (hoặc 2) và Billing Budget Alert chống phát sinh phí.
  2. Nạp toàn bộ secret (`ConnectionStrings__DefaultConnection`, `JwtOptions__Key`, `PayOSOptions__*`, `CloudinaryOptions__*`, `UpstashRedis__*`, `SmtpEmailOptions__*`) vào Google Secret Manager.
  3. Tạo endpoint `/internal/jobs/{process-outbox,reconcile-payments}` bảo vệ bằng Google Cloud IAM OIDC Token (hoặc Secret Header) + đặt lịch **Cloud Scheduler** (hoặc `pg_cron`) kích hoạt định kỳ.
  4. Thiết lập `pg_cron` dọn `outbox_messages` > 14 ngày & `audit_logs` > 90 ngày; thêm GitHub Actions backup `pg_dump` (mã hóa) hàng tuần; bật **Sentry Free + Serilog**.
  5. Sau khi Cloud Run chạy ổn định trên production, **tắt và xóa toàn bộ các service còn lại trên Render**.
- **Tiêu chí hoàn thành:** `eco-api` phục vụ ổn định trên `*.run.app` với Sentry + Scheduler jobs hoạt động; tài khoản Render sạch service.

---

### Phase 3 — Unity Game (*Chạm*) Integration (`Modules.Game`)

#### `BE-09a` — Audit Legacy Unity *Chạm* Game Repo & DB
- **Hiện trạng:** Game Unity *Chạm* đang chạy backend & database tách biệt với hệ thống web.
- **Các bước xử lý:**
  1. User chạy câu SQL `db_blueprint` trên DB game cũ và gửi kết quả JSON (cùng danh sách endpoint hiện tại của Unity client).
  2. Audit schema/endpoints, viết script migrate dữ liệu sang `game.*` (`player_profiles`, `wallets`, `player_inventory`).
  3. Thiết kế chiến lược liên kết tài khoản game cũ với `identity.users` và kế hoạch cutover/rollback endpoint cho Unity client.
- **Tiêu chí hoàn thành:** Spec `docs/specs/game-audit-and-migration.md` được `APPROVED` trước khi code `Modules.Game`.

#### `BE-09` — Implement `Modules.Game` (`game.*`, Server-Authoritative)
- **Hiện trạng:** Chưa tích hợp dữ liệu game vào `eco-api`.
- **Các bước xử lý:**
  1. Xây dựng `player_profiles` (1–1 logic với `identity.users.id`, hiển thị cả trên Unity lẫn Web profile), `wallets`, `wallet_ledger_entries` bất biến (`idempotency_key`), `item_catalog`, `player_inventory`.
  2. Áp dụng nguyên tắc **Server-Authoritative**: mọi giao dịch mua vật phẩm/cộng thưởng tính toán nguyên tử trên server.
  3. Lắng nghe `PaymentSucceededIntegrationEvent` (`GAME_TOPUP` và `DONATION` rewards) qua Outbox/Inbox để cộng `ECO_COIN` / huy hiệu tự động.
- **Tiêu chí hoàn thành:** Integration tests chứng minh mua đồ đồng thời không gây âm xu hoặc nhân đôi vật phẩm; nạp tiền PayOS cộng xu chính xác.

---

### Phase 4 — Product AI (`Modules.AI`)

#### `BE-10` — Implement `Modules.AI` (`ai.*` + `Microsoft.Extensions.AI`)
- **Hiện trạng:** Chưa có tính năng AI trong sản phẩm.
- **Các bước xử lý:**
  1. Cài đặt `Microsoft.Extensions.AI` cùng `ai.*` (`knowledge_documents`, `knowledge_chunks` dùng Supabase `pgvector` HNSW, `moderation_logs`, `usage_logs`).
  2. Triển khai **Async Community Moderation** qua Outbox/Scheduler (không block request đăng bài).
  3. Triển khai **Forest/CSR RAG Assistant** (SSE streaming + citations) và **Admin Analytics Copilot** (chỉ gọi read-only Contracts, không sinh SQL thô) kèm hạn mức token ngày/user.
- **Tiêu chí hoàn thành:** Moderation, RAG streaming và Copilot chạy ổn định trong giới hạn token/rate-limit.
