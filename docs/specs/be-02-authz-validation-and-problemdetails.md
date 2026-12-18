# Spec: Admin AuthZ Hardening, Fail-Fast Options, FluentValidation & RFC 7807 `ProblemDetails`

- **Slug:** `be-02-authz-validation-and-problemdetails`
- **Status:** `APPROVED` <!-- Approved by user on 2026-12-15 -->
- **Owner / Author:** `architect`
- **Target Repo:** `eco-api` (`Eco.sln`, `.NET 10 LTS`)
- **Related ADR / Debt ID:** `ADR-0001` / `BE-02`
- **Escalated Model Tier:** `inherit` *(or `pro` — REQUIRED per `AGENTS.md`: triggers criteria **(a)** AuthZ holes & JWT options validation, **(b)** cross-repo `ProblemDetails` contract sync via `api-contract-sync`, and **(e)** > ~5 files across `EcoAPI`, `EcoBO`, `EcoService`, `Directory.Packages.props`, `Dockerfile`, and `tests/EcoAPI.Tests`)*

---

## 1. Objective & Non-Goals

- **Objective:** Close the unauthenticated Admin authorization holes in `ContactController` and `FeedbackController`, fail fast on startup when critical configuration (`JwtOptions`, `PayOSOptions`, `CloudinaryOptions`, `ConnectionStrings:DefaultConnection`) is missing or invalid, standardize all request validation with `FluentValidation`, and emit 100% English **RFC 7807 `ProblemDetails`** (`application/problem+json` with canonical `errorCode`) across all 7 active controllers/services without leaking raw `ex.Message`. Ship lightweight `xUnit` + `WebApplicationFactory<Program>` tests (`tests/EcoAPI.Tests`) verifying AuthZ, fail-fast startup, validation, and `ProblemDetails` responses.
- **Out of Scope (Non-Goals — `implementer` & `qa-guardian` MUST NOT touch):**
  - Do **NOT** modify `PayOSService.VerifyAndProcessWebhook` (`try/catch` swallowing / `200 OK` bug), `DonationController.PayOSWebhook`, hardcoded `cancelUrl`/`returnUrl`, or `Idempotency-Key` (`BE-03`).
  - Do **NOT** refactor N+1 queries or hashtag `usage_count` in `CommunityService.GetPostsAsync` / `CreatePostAsync` (`BE-04`).
  - Do **NOT** split `DonationController` into `PaymentsController` / `PaymentWebhooksController`, wrap `PayOS`/`Cloudinary` behind 2-tier adapters, rename DTOs (`*FilterParam`, `PostDTOs.cs`, `{oderCode}` typo), or rename routes to `/api/v1/*` (`BE-04b`).
  - Do **NOT** strip NuGet SDK packages (`CloudinaryDotNet`, `payOS`, `JwtBearer`, EF Design) from `EcoBO.csproj` or add `Testcontainers` / `NetArchTest` (`BE-05`).
  - Do **NOT** modify `EcoBO/Models/*` (`EcoDbContext`) or add PostgreSQL migrations (`BE-06`).

---

## 2. Pre-Flight: Strict Secret-Handling Rule & Owner Config Migration Checklist

> [!CAUTION]
> **Strict Secret-Handling Rule for All Agents (`Orchestrator`, `implementer`, `qa-guardian`, `pr-reviewer`):**
> - **NEVER** read, list (`dotnet user-secrets list`), or modify `UserSecrets` (`secrets.json`), and **NEVER** access or modify Render environment variables or `eco-web-client/.env`.
> - Agents ONLY rename `*Settings` -> `*Options` inside repository source code (`EcoBO/Options/*`, `EcoAPI/Program.cs`, `EcoService/Services/PayOSService.cs`, `EcoService/Services/MediaService.cs`) and update `EcoAPI/appsettings.json` into a **complete sanitized template** where every secret/connection-string value is `""`.

### Owner Manual Migration Checklist *(Execute AFTER agent finishes, before local `dotnet run` / Render deploy)*

Per design decision **D5**, `BE-02` renames both C# classes (`*Settings` -> `*Options`) **and** configuration section keys (`JwtSettings` -> `JwtOptions`, `PayOS` -> `PayOSOptions`, `CloudinarySettings` -> `CloudinaryOptions`) immediately so `eco-api` starts cleanly under unified `*Options` naming. Because `ValidateOnStart()` will fail fast when any required field is missing/empty, the project owner will manually copy the structure from `EcoAPI/appsettings.json` into:

1. **Local `UserSecrets` (`EcoAPI/EcoAPI.csproj` — UserSecretsId `f5c00d87-bd2d-4141-b955-e829818e5441`):**
   - Migrate keys:
     - `ConnectionStrings:DefaultConnection` *(keep required)*
     - `JwtSettings:Key` -> `JwtOptions:Key` *(MUST be >= 32 characters for HS256 `[MinLength(32)]`)*
     - `JwtSettings:Issuer` -> `JwtOptions:Issuer`
     - `JwtSettings:Audience` -> `JwtOptions:Audience`
     - `PayOS:ClientId` -> `PayOSOptions:ClientId`
     - `PayOS:ApiKey` -> `PayOSOptions:ApiKey`
     - `PayOS:ChecksumKey` -> `PayOSOptions:ChecksumKey`
     - `PayOS:PartnerCode` -> `PayOSOptions:PartnerCode` *(optional)*
     - `CloudinarySettings:CloudName` -> `CloudinaryOptions:CloudName`
     - `CloudinarySettings:ApiKey` -> `CloudinaryOptions:ApiKey`
     - `CloudinarySettings:ApiSecret` -> `CloudinaryOptions:ApiSecret`
2. **Render Dashboard (Staging/Production before deploying `BE-02`):**
   - Set `JwtOptions__Key` (`>= 32` chars), `JwtOptions__Issuer`, `JwtOptions__Audience`, `PayOSOptions__ClientId`, `PayOSOptions__ApiKey`, `PayOSOptions__ChecksumKey`, `CloudinaryOptions__CloudName`, `CloudinaryOptions__ApiKey`, `CloudinaryOptions__ApiSecret`.

---

## 3. Design, DB & Contract Changes

### 3.1 AuthZ Hardening & Dead-Code Cleanup (`D4`)
- **`EcoAPI/Controllers/ContactController.cs`:**
  - Keep `[HttpPost]` (`CreateContact`) **public** (`[AllowAnonymous]`).
  - Keep `[Authorize(Roles = "Admin")]` on `GetContacts` and `UpdateStatus`.
  - Add **`[Authorize(Roles = "Admin")]`** + `[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]` + `[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]` to:
    - `GetContactById(Guid id)` (`GET /api/contacts/{id}`)
    - `DeleteContact(Guid id)` (`DELETE /api/contacts/{id}`)
- **`EcoAPI/Controllers/FeedbackController.cs`:**
  - Keep `[HttpPost]` (`Create`) **public** (`[AllowAnonymous]`).
  - Add **`[Authorize(Roles = "Admin")]`** + 401/403 `ProblemDetails` `[ProducesResponseType]` metadata to:
    - `GetAll([FromQuery] FeedbackFilterParam filter)` (`GET /api/feedbacks`)
    - `GetById(Guid id)` (`GET /api/feedbacks/{id}`)
    - `Update(Guid id, [FromBody] FeedbackRequest request)` (`PUT /api/feedbacks/{id}`)
    - `Delete(Guid id)` (`DELETE /api/feedbacks/{id}`)
  - Remove the duplicate `using EcoBO.DTO.Feedback;` on line 2/3.
- **Unsafe Claim Parsing Fix:**
  - In `EcoAPI/Controllers/CommunityController.cs` (`CreatePost`, `ToggleLike`, `CreateComment`) and `EcoAPI/Controllers/EventController.cs` (`CreateEvent`), replace unsafe `Guid.Parse(User.FindFirst(ClaimTypes.NameIdentifier).Value)` with safe `Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)`; if missing/invalid, return `Unauthorized` via RFC 7807 `ProblemDetails` (`ErrorCodes.AUTH_UNAUTHORIZED`) instead of throwing `NullReferenceException`/`FormatException`.
- **Dead-Code Removal:**
  - Delete `EcoAPI/WeatherForecast.cs`.
  - Delete `EcoAPI/Controllers/WeatherForecastController.cs`.
  - Delete unused private field `private readonly string _checksumKey;` in `EcoService/Services/PayOSService.cs`.

### 3.2 Fail-Fast `*Options` Configuration & `JwtBearerOptions` DI (`D5`)
- **Move & Rename Options Classes (`EcoBO/Options/` replacing `EcoBO/Settings/`):**
  - Delete `EcoBO/Settings/JwtSettings.cs`, `EcoBO/Settings/PayOSSettings.cs`, `EcoBO/Settings/CloudinarySettings.cs`.
  - Create `EcoBO/Options/JwtOptions.cs`:
    ```csharp
    using System.ComponentModel.DataAnnotations;

    namespace EcoBO.Options;

    public sealed class JwtOptions
    {
        public const string SectionName = "JwtOptions";

        [Required(AllowEmptyStrings = false)]
        [MinLength(32)]
        public string Key { get; set; } = string.Empty;

        [Required(AllowEmptyStrings = false)]
        public string Issuer { get; set; } = string.Empty;

        [Required(AllowEmptyStrings = false)]
        public string Audience { get; set; } = string.Empty;

        [Range(0, int.MaxValue)]
        public int AccessTokenExpirationMinutes { get; set; }

        [Range(0, int.MaxValue)]
        public int RefreshTokenExpirationDays { get; set; }
    }
    ```
  - Create `EcoBO/Options/PayOSOptions.cs`:
    ```csharp
    using System.ComponentModel.DataAnnotations;

    namespace EcoBO.Options;

    public sealed class PayOSOptions
    {
        public const string SectionName = "PayOSOptions";

        [Required(AllowEmptyStrings = false)]
        public string ClientId { get; set; } = string.Empty;

        [Required(AllowEmptyStrings = false)]
        public string ApiKey { get; set; } = string.Empty;

        [Required(AllowEmptyStrings = false)]
        public string ChecksumKey { get; set; } = string.Empty;

        public string? PartnerCode { get; set; }
    }
    ```
  - Create `EcoBO/Options/CloudinaryOptions.cs`:
    ```csharp
    using System.ComponentModel.DataAnnotations;

    namespace EcoBO.Options;

    public sealed class CloudinaryOptions
    {
        public const string SectionName = "CloudinaryOptions";

        [Required(AllowEmptyStrings = false)]
        public string CloudName { get; set; } = string.Empty;

        [Required(AllowEmptyStrings = false)]
        public string ApiKey { get; set; } = string.Empty;

        [Required(AllowEmptyStrings = false)]
        public string ApiSecret { get; set; } = string.Empty;
    }
    ```
- **Update Consumers & `EcoAPI/appsettings.json` (Complete Empty-Secret Template):**
  - Update `EcoService/Services/PayOSService.cs` and `EcoService/Services/MediaService.cs` to inject `IOptions<PayOSOptions>` and `IOptions<CloudinaryOptions>` (`using EcoBO.Options;`).
  - Update `EcoAPI/appsettings.json` to include every required key (including optional `PartnerCode`) with **all secret values set to `""`**:
    ```json
    {
      "Logging": {
        "LogLevel": {
          "Default": "Information",
          "Microsoft.AspNetCore": "Warning"
        }
      },
      "AllowedHosts": "*",
      "ConnectionStrings": {
        "DefaultConnection": ""
      },
      "JwtOptions": {
        "Key": "",
        "Issuer": "",
        "Audience": "",
        "AccessTokenExpirationMinutes": 0,
        "RefreshTokenExpirationDays": 0
      },
      "PayOSOptions": {
        "ClientId": "",
        "ApiKey": "",
        "ChecksumKey": "",
        "PartnerCode": ""
      },
      "CloudinaryOptions": {
        "CloudName": "",
        "ApiKey": "",
        "ApiSecret": ""
      },
      "AllowedOrigins": []
    }
    ```
- **Fail-Fast Registration in `EcoAPI/Program.cs`:**
  - Create `EcoBO/Options/DatabaseOptions.cs` (`SectionName = "ConnectionStrings"`, `[Required(AllowEmptyStrings = false)] public string DefaultConnection { get; set; } = string.Empty;`) and register all four options via:
    ```csharp
    builder.Services.AddOptions<DatabaseOptions>()
        .BindConfiguration(DatabaseOptions.SectionName)
        .ValidateDataAnnotations()
        .ValidateOnStart();

    builder.Services.AddOptions<JwtOptions>()
        .BindConfiguration(JwtOptions.SectionName)
        .ValidateDataAnnotations()
        .ValidateOnStart();

    builder.Services.AddOptions<PayOSOptions>()
        .BindConfiguration(PayOSOptions.SectionName)
        .ValidateDataAnnotations()
        .ValidateOnStart();

    builder.Services.AddOptions<CloudinaryOptions>()
        .BindConfiguration(CloudinaryOptions.SectionName)
        .ValidateDataAnnotations()
        .ValidateOnStart();
    ```
  - **CRITICAL DI Pattern for JWT:** Remove the imperative `builder.Configuration.GetSection("JwtSettings").Get<JwtSettings>()` in `Program.cs`. Instead, configure `JwtBearerOptions` lazily from `IOptions<JwtOptions>` so `ValidateOnStart()` runs properly and tests overriding `JwtOptions` work cleanly:
    ```csharp
    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer();

    builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
        .Configure<IOptions<JwtOptions>>((jwtBearerOptions, jwtOptionsAccessor) =>
        {
            var jwt = jwtOptionsAccessor.Value;
            jwtBearerOptions.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
                ValidateIssuer = true,
                ValidIssuer = jwt.Issuer,
                ValidateAudience = true,
                ValidAudience = jwt.Audience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            };
            // Attach OnChallenge / OnForbidden events to emit RFC 7807 ProblemDetails (see Section 3.3)
        });
    ```

### 3.3 Canonical `ErrorCodes`, `AppException` Hierarchy & Global RFC 7807 `ProblemDetails` (`D3`, `D4`)
- **Strict Pure RFC 7807 Format (`api-contract-sync`):**
  - Content-Type: `application/problem+json`.
  - Fields: `type`, `title`, `status`, `detail`, `instance`, `traceId`, `errorCode`, plus `errors` (dictionary `field -> string[]` on `400` validation failures).
  - **100% English** `title`, `detail`, and `errorCode`. **Never** add a non-standard `message` property on error responses, and **never** expose raw `ex.Message` or stack traces on `500` responses.
- **Canonical Error Codes (`EcoBO/Common/ErrorCodes.cs` — MUST match `eco-web-client` `src/shared/lib/apiError.js` 1-to-1):**

| `ErrorCodes` Constant | HTTP Status | Default English `title` / `detail` | Trigger Scope |
| :--- | :---: | :--- | :--- |
| `VALIDATION_FAILED` | `400` | Validation Failed | FluentValidation filter (`errors` populated) |
| `AUTH_UNAUTHORIZED` | `401` | Unauthorized — Authentication is required or token is invalid | JWT challenge / missing NameIdentifier claim |
| `AUTH_FORBIDDEN` | `403` | Forbidden — You do not have permission to access this resource | Non-Admin calling `[Authorize(Roles = "Admin")]` |
| `RESOURCE_NOT_FOUND` | `404` | Resource Not Found | Fallback `NotFoundException` / 404 status code |
| `CONFLICT` | `409` | Conflict | Fallback `ConflictException` |
| `INTERNAL_SERVER_ERROR` | `500` | Internal Server Error — An unexpected error occurred | Unhandled exception in `GlobalExceptionHandler` |
| `CONTACT_NOT_FOUND` | `404` | Contact not found | `ContactController` `GET/{id}`, `PUT/{id}/status`, `DELETE/{id}` |
| `FEEDBACK_NOT_FOUND` | `404` | Feedback not found | `FeedbackController`/`FeedbackService` `GET/{id}`, `UpdateAsync`, `DeleteAsync` |
| `POST_NOT_FOUND` | `404` | Post not found | `CommunityService.GetPostDetailBySlugAsync`, `ToggleLikeAsync`, `CreateCommentAsync` (if post missing) |
| `EVENT_NOT_FOUND` | `404` | Event not found | `EventService.GetEventDetailAsync`, `JoinEventAsync` |
| `EVENT_INVALID_DATE_RANGE` | `400` | End date must be later than start date | `EventService.CreateEventAsync` |
| `EVENT_IN_THE_PAST` | `400` | Cannot create an event in the past | `EventService.CreateEventAsync` |
| `EVENT_NOT_PUBLISHED` | `400` | Event is not open for registration | `EventService.JoinEventAsync` |
| `EVENT_ENDED` | `400` | Event has already ended | `EventService.JoinEventAsync` |
| `EVENT_FULL` | `409` | Event has reached maximum participant capacity | `EventService.JoinEventAsync` |
| `EVENT_ALREADY_REGISTERED` | `409` | You have already registered for this event | `EventService.JoinEventAsync` (User ID or Email duplicate) |
| `DONATION_INVALID_AMOUNT` | `400` | Donation amount must be greater than zero | `DonationRequestValidator` / `DonationController` |
| `PAYMENT_CREATION_FAILED` | `502` | Failed to create payment link with payment provider | `DonationController.Donation` PayOS/external failure |
| `MEDIA_FILE_REQUIRED` | `400` | Media file is required | `MediaController` empty/null `IFormFile` |
| `MEDIA_INVALID_FILE_TYPE` | `400` | Unsupported media file format | `MediaController` disallowed extension |
| `MEDIA_FILE_TOO_LARGE` | `400` | Media file exceeds maximum allowed size | `MediaController` video > 50MB |
| `MEDIA_UPLOAD_FAILED` | `502` | Media upload failed | `MediaController` when `result.Error != null` |

- **Exception Hierarchy (`EcoBO/Exceptions/`):**
  - `AppException(int statusCode, string errorCode, string title, string detail, Exception? innerException = null)` (abstract base class).
  - `NotFoundException(string errorCode, string detail)` -> `404`.
  - `ConflictException(string errorCode, string detail)` -> `409`.
  - `BusinessRuleException(string errorCode, string detail)` -> `400`.
  - `ExternalServiceException(string errorCode, string detail, Exception? innerException = null)` -> `502`.
- **Pipeline Plumbing (`EcoAPI/Infrastructure/`):**
  - `ProblemDetailsHelper.cs` (or shared builder): creates RFC 7807 `ProblemDetails` consistently with `Status`, `Title`, `Detail`, `Type = $"https://eco-api.eco.info.vn/errors/{kebabErrorCode}"`, `Instance = context.Request.Path`, `Extensions["traceId"]`, `Extensions["errorCode"]`.
  - `GlobalExceptionHandler : IExceptionHandler`:
    - Logs structured warning (`AppException`) or error (`Exception`, full stack trace server-side via `ILogger`).
    - Maps `AppException` -> its `StatusCode` / `ErrorCode` / English `Detail`.
    - Maps any unexpected `Exception` -> `500`, `ErrorCodes.INTERNAL_SERVER_ERROR`, generic detail `"An unexpected error occurred. Please try again later."` (**zero `ex.Message` or stack trace exposure**).
  - Registration in `EcoAPI/Program.cs`:
    - `builder.Services.AddProblemDetails(options => ...)` (adds `traceId` + default `errorCode`).
    - `builder.Services.AddExceptionHandler<GlobalExceptionHandler>();`
    - `app.UseExceptionHandler();` (early in pipeline, after `UseForwardedHeaders`).
    - `app.UseStatusCodePages();` (so framework-produced 404/405/415 also return `ProblemDetails`).
    - `JwtBearerEvents.OnChallenge` and `JwtBearerEvents.OnForbidden` emit RFC 7807 `ProblemDetails` with `AUTH_UNAUTHORIZED` (`401`) and `AUTH_FORBIDDEN` (`403`) — call `context.HandleResponse()` on `OnChallenge` before writing JSON so Kestrel writes clean `application/problem+json`.

### 3.4 `FluentValidation` & Controller/Service English Standardization (`D4`)
- **FluentValidation Setup (.NET 10 Standard):**
  - Install **`FluentValidation.DependencyInjectionExtensions`** (exact stable version pinned in `Directory.Packages.props`; do **NOT** install deprecated `FluentValidation.AspNetCore`).
  - Configure `AddControllers` with `options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true` and `options.Filters.Add<ValidationActionFilter>()`, plus `ApiBehaviorOptions.InvalidModelStateResponseFactory` producing the same RFC 7807 `ValidationProblemDetails` with `errorCode: "VALIDATION_FAILED"` for malformed JSON / type-binding errors.
  - Register `builder.Services.AddValidatorsFromAssemblyContaining<ContactRequestValidator>();` in `Program.cs`.
  - Add global **`ValidationActionFilter : IAsyncActionFilter`** (`EcoAPI/Filters/ValidationActionFilter.cs`): when any action argument implements `IValidator<T>`, run `ValidateAsync`; on failure, short-circuit with `400 BadRequest` `ValidationProblemDetails` containing `errorCode = ErrorCodes.VALIDATION_FAILED` and `errors`. All DTO validation failures return `errorCode: "VALIDATION_FAILED"` + `errors` (`DONATION_INVALID_AMOUNT` is emitted when `BusinessRuleException` is thrown from Donation domain/controller logic).
- **Validators to Add (`EcoService/Validators/` or `EcoBO/Validators/` — keep inside `EcoService/Validators/` alongside services so `EcoBO` gains zero new SDK dependencies):**
  - `ContactRequestValidator`: `UserName` required (max 100), `ContactInfo` max 255, `Message` max 2000.
  - `ContactFilterParamValidator`: `PageNumber >= 1`, `PageSize` `1..100`, optional `Status` valid `ContactStatus` if supplied.
  - `FeedbackRequestValidator`: `UserName` required (max 100), `Message` required (max 2000), `ContactInfo` max 255.
  - `FeedbackFilterParamValidator`: `PageIndex >= 1`, `PageSize` `1..100`.
  - `CreatePostRequestValidator`: `Title` required (max 200), `Content` required (max 20000), `Hashtags` <= 10 items.
  - `PostFilterRequestValidator`: `PageIndex >= 1`, `PageSize` `1..100`.
  - `CreateCommentRequestValidator`: `PostId` not empty, `Content` required (max 2000).
  - `CreateEventRequestValidator`: `Title` required (max 200), `Location` required (max 300), `EndDate > StartDate`, `MaxParticipants` `> 0` when provided.
  - `JoinEventRequestValidator`: `ParticipantName` required (max 100), `ParticipantEmail` required + valid email, `ParticipantPhone` max 30.
  - `DonationRequestValidator`: `Amount > 0` (at least `2000` VND or `> 0` to preserve existing minimum check — enforce `> 0` with `DONATION_INVALID_AMOUNT` via message/validator so existing valid tests aren't broken unless specified), `Description` max 250.
  - *(Clean up `[Required(ErrorMessage = "Tên sự kiện là bắt buộc")]` / Vietnamese DataAnnotations on `CreateEventRequest.cs` and `JoinEventRequest.cs` so DataAnnotations never re-introduce Vietnamese messages during model binding!)*
- **Controller/Service Refactoring Rules:**
  - `ContactController`: remove manual `if (string.IsNullOrWhiteSpace(request.UserName)) return BadRequest(...)`; use `NotFoundException(ErrorCodes.CONTACT_NOT_FOUND, "Contact not found.")` for `GET/{id}`, `PUT/{id}/status`, `DELETE/{id}`.
  - `FeedbackService` & `FeedbackController`: replace `throw new Exception("Feedback not found")` with `NotFoundException(ErrorCodes.FEEDBACK_NOT_FOUND, "Feedback not found.")`; throw `NotFoundException` on `GetById` or return cleanly; make success messages English (`"Feedback created successfully"`, `"Feedback updated successfully"`, `"Feedback deleted successfully"`).
  - `CommunityService` & `CommunityController`: replace `throw new Exception("Bài viết không tồn tại")` & `"Post not found"` with `NotFoundException(ErrorCodes.POST_NOT_FOUND, "Post not found.")`; replace `"Bình luận thành công"` with `"Comment created successfully"`; `GetComments` query `page`/`size` clamped or validated cleanly (`page >= 1`, `size` 1..100).
  - `EventService` & `EventController`: remove controller `try/catch` swallowing exceptions into generic 400/404 `{ message = ex.Message }`; throw typed exceptions (`NotFoundException`, `BusinessRuleException`, `ConflictException`) with exact `ErrorCodes.EVENT_*` constants and 100% English details; change controller `Ok` responses to English (`"Event created successfully."`, `"Registered for event successfully."`).
  - `DonationController`: remove `try/catch` returning raw `ex.Message` on `Donation` and `GetPublicDonationHistory`; keep `DonationRequest` validation (`Amount > 0`), wrap PayOS `CreatePaymentLinkAsync` unexpected failure cleanly (`ExternalServiceException(ErrorCodes.PAYMENT_CREATION_FAILED, ...)` logged server-side, or let `GlobalExceptionHandler` catch history failures as `500` `INTERNAL_SERVER_ERROR`). **DO NOT touch `PayOSWebhook` or hardcoded `cancelUrl`/`returnUrl` (`BE-03`).**
  - `MediaController`: return `Problem(...)` / throw `BusinessRuleException` / `ExternalServiceException` with `MEDIA_FILE_REQUIRED`, `MEDIA_INVALID_FILE_TYPE`, `MEDIA_FILE_TOO_LARGE`, `MEDIA_UPLOAD_FAILED` — zero Vietnamese strings and zero `result.Error.Message` pass-through if sensitive (log full Cloudinary error server-side, return `"Media upload failed."` externally).
  - Annotate all affected controller actions with `[ProducesResponseType(typeof(ProblemDetails), ...)]` / `[ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest)]` so `/openapi/v1.json` accurately exposes error schemas for `FE-05`.

### 3.5 Lightweight Test Project (`tests/EcoAPI.Tests`) (`D6`)
- Add `tests/EcoAPI.Tests/EcoAPI.Tests.csproj` (`net10.0`, `IsPackable=false`, added to `Eco.sln`) referencing `EcoAPI.csproj`.
- Pin all NuGet versions in root `Directory.Packages.props` (exact versions, **NO floating `*` wildcards** — avoids `NU1011`):
  - `FluentValidation` & `FluentValidation.DependencyInjectionExtensions` (latest stable `11.11.0` or `12.x` compatible with .NET 10 — verify `dotnet restore`)
  - `Microsoft.AspNetCore.Mvc.Testing` (`10.0.16`, matching `Microsoft.AspNetCore.OpenApi` `10.0.16`)
  - `Microsoft.NET.Test.Sdk` (`17.13.0` or latest `17.x`/`18.x` verified at restore)
  - `xunit` (`2.9.3`), `xunit.runner.visualstudio` (`2.8.2` or `3.x`), `coverlet.collector` (`6.0.4`)
- Implement `EcoApiWebApplicationFactory : WebApplicationFactory<Program>`:
  - **MUST remove any `secrets.json` `JsonConfigurationSource`** (so local developer `UserSecrets` are NEVER read or depended upon by tests) and inject obvious non-secret dummy config values (e.g., `"test-only-jwt-signing-key-minimum-32-bytes!"` — never high-entropy strings) via `ConfigureAppConfiguration` / `UseSetting(...)`.
  - Replaces `IContactService`, `IFeedbackService`, `ICommunityService`, `IEventService`, `IPayOSService`, `IMediaService`, `IDashboardService` with lightweight in-memory test fakes/stubs (zero real Postgres/PayOS/Cloudinary network calls).
  - Helper to mint valid HS256 JWTs signed with the test `JwtOptions:Key` for `"User"` and `"Admin"` roles.
- Required test classes:
  - `AuthzEndpointTests.cs`: Verifies `401` (unauthenticated), `403` (User role), and `200`/`204` (Admin role) for all protected routes in `ContactController` and `FeedbackController`, plus `200`/`400` public access for `POST /api/contacts` and `POST /api/feedbacks`, confirming `application/problem+json` + `errorCode` (`AUTH_UNAUTHORIZED`, `AUTH_FORBIDDEN`).
  - `OptionsValidationTests.cs`: Runs in `Production` environment (with `secrets.json` stripped) and verifies host startup **fails immediately** with `OptionsValidationException` when `JwtOptions:Key` is missing or `< 32` chars, or `PayOSOptions:ChecksumKey` / `CloudinaryOptions:ApiSecret` / `ConnectionStrings:DefaultConnection` is empty.
  - `ProblemDetailsAndValidationTests.cs`: Verifies `FluentValidation` `400` (`VALIDATION_FAILED` + `errors`), `NotFoundException` `404` (`CONTACT_NOT_FOUND` / `FEEDBACK_NOT_FOUND` / `POST_NOT_FOUND`), `ConflictException` `409` (`EVENT_FULL`), unhandled `Exception` -> `500` (`INTERNAL_SERVER_ERROR`) **without** leaking `"secret database details"` from `ex.Message`, and `GET /openapi/v1.json` in `Development` (with `secrets.json` stripped + dummy config) returns `200 OK`.

---

## 4. Allowed Files (Strict Scope for `implementer` & `qa-guardian`)

### Production Code (`implementer`)
- `Directory.Packages.props` *(pin `FluentValidation.DependencyInjectionExtensions` + test packages — exact versions only)*
- `Eco.sln` *(add `tests/EcoAPI.Tests` project)*
- `Dockerfile` *(if needed to keep build/restore aligned when solution/projects change)*
- `EcoAPI/EcoAPI.csproj`
- `EcoAPI/Program.cs`
- `EcoAPI/appsettings.json`
- `EcoAPI/Filters/ValidationActionFilter.cs` *(new)*
- `EcoAPI/Infrastructure/ProblemDetailsHelper.cs` *(new)*
- `EcoAPI/Infrastructure/GlobalExceptionHandler.cs` *(new)*
- `EcoAPI/Controllers/ContactController.cs`
- `EcoAPI/Controllers/FeedbackController.cs`
- `EcoAPI/Controllers/CommunityController.cs`
- `EcoAPI/Controllers/EventController.cs`
- `EcoAPI/Controllers/DonationController.cs` *(ONLY `Donation` & `GetPublicDonationHistory` — do NOT touch `PayOSWebhook` or hardcoded `returnUrl`/`cancelUrl`)*
- `EcoAPI/Controllers/MediaController.cs`
- `EcoAPI/Controllers/DashboardController.cs` *(401/403 `typeof(ProblemDetails)` OpenAPI annotations only)*
- **DELETE** `EcoAPI/WeatherForecast.cs` and `EcoAPI/Controllers/WeatherForecastController.cs`
- `EcoBO/Common/ErrorCodes.cs` *(new)*
- `EcoBO/Exceptions/AppException.cs`, `NotFoundException.cs`, `ConflictException.cs`, `BusinessRuleException.cs`, `ExternalServiceException.cs` *(new)*
- `EcoBO/Options/JwtOptions.cs`, `PayOSOptions.cs`, `CloudinaryOptions.cs`, `DatabaseOptions.cs` *(new)*
- **DELETE** `EcoBO/Settings/JwtSettings.cs`, `EcoBO/Settings/PayOSSettings.cs`, `EcoBO/Settings/CloudinarySettings.cs`
- `EcoBO/DTO/Event/CreateEventRequest.cs`, `EcoBO/DTO/Event/JoinEventRequest.cs` *(remove Vietnamese DataAnnotations messages)*
- `EcoService/EcoService.csproj` *(reference `FluentValidation` / `FluentValidation.DependencyInjectionExtensions`)*
- `EcoService/Validators/*.cs` *(new FluentValidation validators for active Request & Filter DTOs)*
- `EcoService/Services/FeedbackService.cs`
- `EcoService/Services/CommunityService.cs` *(ONLY exception/message standardization — do NOT touch N+1 loops)*
- `EcoService/Services/EventService.cs`
- `EcoService/Services/PayOSService.cs` *(ONLY inject `IOptions<PayOSOptions>` and delete unused `_checksumKey` — do NOT touch `VerifyAndProcessWebhook` or `CreatePaymentLinkAsync` logic)*
- `EcoService/Services/MediaService.cs` *(ONLY inject `IOptions<CloudinaryOptions>`)*

### Tests (`qa-guardian`)
- `Directory.Packages.props` *(pin any missing exact test package versions only — zero wildcards)*
- `Eco.sln` *(add `tests/EcoAPI.Tests/EcoAPI.Tests.csproj`)*
- `tests/EcoAPI.Tests/EcoAPI.Tests.csproj` *(new)*
- `tests/EcoAPI.Tests/Fixtures/EcoApiWebApplicationFactory.cs` *(new)*
- `tests/EcoAPI.Tests/AuthzEndpointTests.cs` *(new)*
- `tests/EcoAPI.Tests/OptionsValidationTests.cs` *(new)*
- `tests/EcoAPI.Tests/ProblemDetailsAndValidationTests.cs` *(new)*

---

## 5. Acceptance Criteria
- [ ] `dotnet --version` resolves `10.0.405` via `global.json`; `dotnet build Eco.sln --nologo -c Release` succeeds with `0` errors.
- [ ] `ContactController` (`GET/{id}`, `DELETE/{id}`) and all `FeedbackController` read/update/delete routes (`GET`, `GET/{id}`, `PUT/{id}`, `DELETE/{id}`) enforce `[Authorize(Roles = "Admin")]` (`401` for anonymous, `403` for non-Admin); `POST /api/contacts` and `POST /api/feedbacks` remain public.
- [ ] `WeatherForecast.cs`, `WeatherForecastController.cs`, duplicate `using EcoBO.DTO.Feedback;`, and `_checksumKey` in `PayOSService.cs` are removed.
- [ ] Missing or invalid `JwtOptions` (`Key.Length < 32`, empty `Issuer`/`Audience`), `PayOSOptions`, `CloudinaryOptions`, or `ConnectionStrings:DefaultConnection` fails immediately on host startup (`OptionsValidationException`).
- [ ] All invalid Request/Query DTOs are rejected via `FluentValidation` with HTTP `400` `application/problem+json` containing `errorCode: "VALIDATION_FAILED"` and `errors`.
- [ ] All error responses (including `401`, `403`, `404`, `409`, `400`, `500`, `502`) follow RFC 7807 `ProblemDetails`, use exact English `ErrorCodes` values, contain zero Vietnamese messages, and never leak `ex.Message` on `500`.
- [ ] `PayOSWebhook` (`BE-03`) and `CommunityService` N+1 (`BE-04`) remain untouched; `/openapi/v1.json` remains valid OpenAPI `3.1.1`.
- [ ] `dotnet test Eco.sln --nologo` executes all `EcoAPI.Tests` cases and passes 100%.

---

## 6. Verification Commands
```powershell
# 1. Verify .NET 10 SDK & Clean Release Build (including tests)
dotnet --version
dotnet restore Eco.sln
dotnet build Eco.sln --nologo -c Release

# 2. Run Automated Tests (AuthZ, ValidateOnStart, FluentValidation, RFC 7807)
dotnet test Eco.sln --nologo -c Release

# 3. Verify no Vietnamese strings or Settings leftovers remain in active Backend code
Select-String -Path "EcoAPI\**\*.cs", "EcoBO\**\*.cs", "EcoService\**\*.cs" -Pattern "JwtSettings|CloudinarySettings|PayOSSettings|WeatherForecast"

# 4. Verify OpenAPI schema via EcoAPI.Tests (no UserSecrets touched) or optionally in a one-off ephemeral session with temporary dummy env vars:
# $env:ASPNETCORE_ENVIRONMENT="Development"; $env:ConnectionStrings__DefaultConnection="Host=localhost;Database=dummy"; $env:JwtOptions__Key="test-only-jwt-signing-key-minimum-32-bytes!"; $env:JwtOptions__Issuer="test"; $env:JwtOptions__Audience="test"; $env:PayOSOptions__ClientId="test"; $env:PayOSOptions__ApiKey="test"; $env:PayOSOptions__ChecksumKey="test"; $env:CloudinaryOptions__CloudName="test"; $env:CloudinaryOptions__ApiKey="test"; $env:CloudinaryOptions__ApiSecret="test"
# dotnet run --project EcoAPI --no-build --urls http://127.0.0.1:5099
```

---

## 7. Execution Handoff Checklist
- [x] User reviewed Section 2 (`UserSecrets`/Render migration rules), Section 3, and Decisions D4/D5/D6, and approved `Status: APPROVED` on 2026-12-15.
- [ ] Proceed in the current session with `Model: "inherit"` (`implementer` + `qa-guardian` -> `pr-reviewer` -> stop before commit/push for owner `.env`/`UserSecrets` copy).
