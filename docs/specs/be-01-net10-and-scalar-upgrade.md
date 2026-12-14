# Spec: Upgrade to .NET 10 LTS, Central Package Management & Built-in OpenAPI + Scalar

- **Slug:** `be-01-net10-and-scalar-upgrade`
- **Status:** `APPROVED` <!-- Approved by user on 2026-12-12 -->
- **Owner / Author:** `architect`
- **Target Repo:** `eco-api (.NET 10 LTS)`
- **Related ADR / Debt ID:** `ADR-0001` / `BE-01`
- **Escalated Model Tier:** `inherit` *(or `pro` — REQUIRED because this slice triggers criteria **(b)** API contract / framework major upgrade and **(e)** > ~5 files across solution root, `Dockerfile`, 4 `.csproj` files, `Program.cs`, `launchSettings.json`, `efpt.config.json`, OpenAPI transformer, 7 controllers, and UTC timezone cleanup)*

---

## 1. Objective & Non-Goals
- **Objective:** Upgrade `eco-api` (`Eco.sln`) cleanly from `.NET 8` + `Swashbuckle.AspNetCore` to **.NET 10 LTS** (`net10.0`) with Central Package Management (`Directory.Packages.props`), aligned `EF Core 10` / `Npgsql 10` package versions, updated `Dockerfile`, built-in **OpenAPI (`Microsoft.AspNetCore.OpenApi`) + `Scalar.AspNetCore`** (`/openapi/v1.json` + `/scalar/v1`) enriched with accurate `[ProducesResponseType]` metadata for Postman and `openapi-typescript` (`FE-05`), and pure-UTC standardization (removing `ToVietnamTime()`).
- **Out of Scope (Non-Goals):**
  - Do **NOT** fix AuthZ holes in `ContactController`/`FeedbackController`, remove duplicate `using` in `FeedbackController`, delete `WeatherForecast*` or `_checksumKey`, or add `ProblemDetails` / `FluentValidation` / `ValidateOnStart` (`BE-02`).
  - Do **NOT** modify PayOS webhook `try/catch`, hardcoded `cancelUrl`/`returnUrl`, or idempotency in `PayOSService.cs` (`BE-03`) — ONLY remove `using EcoService.Helpers;` and `.ToVietnamTime()` on `PaidAt`.
  - Do **NOT** refactor N+1 queries in `CommunityService` (`BE-04`).
  - Do **NOT** introduce 2-tier adapters/DTO renames or migrate `payOS` `1.0.9` -> `2.x` unless `1.0.9` fails `.NET 10` compatibility (`BE-04b`).
  - Do **NOT** remove `CloudinaryDotNet` / `payOS` / `JwtBearer` / EF packages from `EcoBO.csproj` or add test projects/CI (`BE-05`).
  - Do **NOT** re-scaffold `EcoBO/Models` (`EcoDbContext`) or alter PostgreSQL schemas (`BE-06`).

---

## 2. Pre-Flight: Windows `.NET 10 LTS SDK` Setup
Verified local SDKs are currently `6.0.428` and `8.0.100` (`.NET 10 LTS` is **not** installed yet). Complete this prerequisite before invoking `implementer`:

1. **Install `.NET 10 LTS SDK` on Windows:**
   - Primary (PowerShell / Windows Terminal):
     ```powershell
     winget install Microsoft.DotNet.SDK.10
     ```
   - Fallback (official Microsoft installer): Download the **`.NET 10.0 SDK (x64)`** Windows installer from `https://dotnet.microsoft.com/en-us/download/dotnet/10.0` and run it.
   - **IDE Note:** Installing the standalone `.NET 10.0 SDK (x64)` is sufficient for CLI (`dotnet build`/`dotnet run`), Antigravity, and VS Code (no Visual Studio Installer required). If opening `Eco.sln` in Visual Studio IDE, **Visual Studio 2026** natively supports `.NET 10`, whereas Visual Studio 2022 lacks native `.NET 10` tooling support.
2. **Refresh `PATH`:** Close and reopen all PowerShell/CMD terminals, Visual Studio, VS Code, and Antigravity IDE processes so `C:\Program Files\dotnet\` resolves the new SDK.
3. **Verify SDK activation:**
   ```powershell
   dotnet --list-sdks
   dotnet --version
   ```
   Confirm `10.0.xxx` is listed and `dotnet --version` outputs `10.0.xxx`.
4. **`global.json` Decision (Recommended: Add at Repo Root):**
   - Create `global.json` at `d:\Cún\ECO\Project\Web\eco-api\global.json` so local builds and Docker/CI fail fast if a `.NET 8` SDK is accidentally selected:
     ```json
     {
       "sdk": {
         "version": "10.0.100",
         "rollForward": "latestFeature"
       }
     }
     ```
   - `"rollForward": "latestFeature"` accepts any installed `10.0.x` feature/patch band `>= 10.0.100` while rejecting `8.x` or `11.x`.

---

## 3. Design, DB & Contract Changes

### 3.1 Central Package Management (`Directory.Packages.props`) & `net10.0` Alignment
- Create `Directory.Packages.props` at repo root with `<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>`.
- Set `<TargetFramework>net10.0</TargetFramework>` in all 4 projects: `EcoAPI`, `EcoBO`, `EcoRepository`, `EcoService`.
- Strip `Version="..."` from every `<PackageReference>` inside `EcoAPI/EcoAPI.csproj` and `EcoBO/EcoBO.csproj`.
- Centralize and align package versions (eliminating the current `Npgsql 9.0.4` vs `EF Core 8.0.22` drift):

| Package | Current Location & Version | Target Version in `Directory.Packages.props` | Notes |
| :--- | :--- | :--- | :--- |
| `Microsoft.AspNetCore.OpenApi` | *(new)* -> `EcoAPI` | `10.0.*` (pin exact stable `10.0.x`) | Replaces `Swashbuckle.AspNetCore 6.4.0` |
| `Scalar.AspNetCore` | *(new)* -> `EcoAPI` | `2.*` (latest stable `2.x` for .NET 10) | Serves `/scalar/v1` UI |
| `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore` | `EcoAPI` (`8.0.22`) | `10.0.*` | Match .NET 10 runtime |
| `Microsoft.AspNetCore.Authentication.JwtBearer` | `EcoBO` (`8.0.20`) | `10.0.*` | Keep in `EcoBO` until `BE-05` |
| `Microsoft.EntityFrameworkCore.Design` | `EcoBO` (`8.0.22`) | `10.0.*` | Retain `PrivateAssets`/`IncludeAssets` in `.csproj` |
| `Microsoft.EntityFrameworkCore.Tools` | `EcoBO` (`8.0.22`) | `10.0.*` | Retain `PrivateAssets`/`IncludeAssets` in `.csproj` |
| `Microsoft.Extensions.Configuration.Json` | `EcoBO` (`8.0.1`) | `10.0.*` | Match .NET 10 extensions |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | `EcoBO` (`9.0.4`) | `10.0.*` | Fixes EF8/Npgsql9 drift |
| `CloudinaryDotNet` | `EcoBO` (`1.27.9`) | `1.27.9` | Decoupling deferred to `BE-05` |
| `payOS` | `EcoBO` (`1.0.9`) | `1.0.9` | Behavior-preserving; verify compat |
| `Swashbuckle.AspNetCore` | `EcoAPI` (`6.4.0`) | **REMOVED** | Replaced by Built-in OpenAPI + Scalar |

### 3.2 `Dockerfile` Update
- Update base images to `.NET 10`:
  - `FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base`
  - `FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build`
- Explicitly copy root build/CPM files **before** `RUN dotnet restore "./EcoAPI/EcoAPI.csproj"`:
  ```dockerfile
  COPY ["Directory.Packages.props", "./"]
  COPY ["global.json", "./"]
  ```
  (Leaving `Directory.Packages.props` out breaks `dotnet restore` inside Docker because CPM requires it at restore time.)

### 3.3 Compatibility Verification (`payOS`, EF Core Power Tools, `InvariantGlobalization`) & UTC Timezone Cleanup
1. **`payOS 1.0.9` Forward-Compatibility:**
   - Keep `payOS 1.0.9` in `BE-01` to preserve existing `PayOSService` / `DonationController` behavior without breaking `PayOSClient` changes.
   - Verify `dotnet build` and DI/startup/client instantiation (`new PayOS(...)` and OpenAPI schema generation for `PaymentLinkInformation` / `WebhookType`).
   - **Contingency Plan:** If `payOS 1.0.9` fails compilation, NuGet restore, or runtime type loading on `net10.0`, halt `BE-01` and ask the user to approve either (a) pinning the conflicting transitive package in `Directory.Packages.props`, or (b) pulling `payOS 2.x` (`PayOSClient`) migration forward via `BE-04b`.
2. **`EcoBO/efpt.config.json` & EF Core Power Tools:**
   - Update `"CodeGenerationMode": 4` -> `"CodeGenerationMode": 6` (EF Core 10) in `EcoBO/efpt.config.json`.
   - Document developer workstation action: update the Visual Studio **EF Core Power Tools** extension (and/or `efcpt` CLI) to the EF Core 10-compatible release.
   - **Do NOT** run re-scaffolding during `BE-01` (`EcoBO/Models` must remain untouched until `BE-06`).
3. **Pure-UTC Timezone Cleanup (Remove `ToVietnamTime()`):**
   - Delete `EcoService/Helpers/DateTimeExtensions.cs` (`ToVietnamTime()`).
   - In `EcoService/Services/PayOSService.cs`: remove `using EcoService.Helpers;` and update line 79 from `PaidAt = t.DateTrade.ToVietnamTime()` to `PaidAt = t.DateTrade` (strictly NO webhook/URL edits).
   - In `EcoService/Services/FeedbackService.cs`: update line 74 from `CreatedAt = DateTime.Now` to `CreatedAt = DateTime.UtcNow` (strictly NO other edits).
4. **`<InvariantGlobalization>true</InvariantGlobalization>` (`EcoAPI/EcoAPI.csproj`):**
   - Verify at runtime that `Npgsql 10` DB queries and `/health` (`AddDbContextCheck<EcoDbContext>`) succeed with `<InvariantGlobalization>true</InvariantGlobalization>`. If `Npgsql 10` throws globalization/culture exceptions during runtime verification, flag as a finding before flipping to `false`.

### 3.4 Replace Swashbuckle with Built-in OpenAPI + `Scalar.AspNetCore`
- **`.NET 10` `Microsoft.OpenApi` v2 Breaking Change:**
  - `Microsoft.AspNetCore.OpenApi` `10.0.x` ships **`Microsoft.OpenApi` v2.x**.
  - `Microsoft.OpenApi.Models` namespace was removed; use `using Microsoft.OpenApi;` directly.
  - `OpenApiSecurityScheme.Reference` was removed; use `OpenApiSecuritySchemeReference("Bearer", document)` as the key in `OpenApiSecurityRequirement`.
- **New Document Transformer (`EcoAPI/OpenApi/BearerSecuritySchemeTransformer.cs`):**
  - Implement `IOpenApiDocumentTransformer` (injecting `IAuthenticationSchemeProvider`).
  - When `"Bearer"` scheme is registered, populate `document.Components.SecuritySchemes["Bearer"]` (`SecuritySchemeType.Http`, `Scheme = "bearer"`, `BearerFormat = "JWT"`, `In = ParameterLocation.Header`) and append `new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] }` to `document.Security`.
- **`EcoAPI/Program.cs` Changes:**
  - Remove `AddEndpointsApiExplorer()`, `AddSwaggerGen(...)`, `app.UseSwagger()`, `app.UseSwaggerUI()`.
  - Register `builder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecuritySchemeTransformer>());`.
  - Under `if (app.Environment.IsDevelopment())`:
    ```csharp
    app.MapOpenApi(); // -> /openapi/v1.json
    app.MapScalarApiReference(options =>
    {
        options.WithTitle("EcoAPI v1");
        options.AddPreferredSecuritySchemes("Bearer");
    }); // -> /scalar/v1
    ```
    *(Verify exact `Scalar.AspNetCore` `2.x` fluent/property syntax against the restored package during build.)*
- **`EcoAPI/Properties/launchSettings.json`:**
  - Update `"launchUrl": "swagger"` -> `"launchUrl": "scalar/v1"` in all 3 profiles (`http`, `https`, `IIS Express`).

### 3.5 OpenAPI Contract Metadata (`[ProducesResponseType]` on 7 Active Controllers)
Add **metadata-only** `[ProducesResponseType]` attributes to the 7 active controllers (preserving all existing routes, `[Authorize]` attributes, return shapes, and status codes; **do NOT touch `WeatherForecastController`**). This enables accurate Postman collections and `openapi-typescript` generation (`FE-05`):

| Controller | Action & Route | `[ProducesResponseType]` Metadata |
| :--- | :--- | :--- |
| `CommunityController` | `GetPosts` (`GET api/community/posts`) | `200` (`PagedResult<PostDto>`) |
| `CommunityController` | `CreatePost` (`POST api/community/posts`) | `200`, `401` |
| `CommunityController` | `ToggleLike` (`POST api/community/posts/{id}/like`) | `200`, `401` |
| `CommunityController` | `GetPostBySlug` (`GET api/community/posts/{slug}`) | `200` (`PostDto`) |
| `CommunityController` | `SearchHashtags` (`GET api/community/hashtags/search`) | `200` (`List<HashtagDto>`) |
| `CommunityController` | `GetTrendingHashtags` (`GET api/community/hashtags/trending`) | `200` (`List<HashtagDto>`) |
| `CommunityController` | `GetComments` (`GET api/community/posts/{postId}/comments`) | `200` (`PagedResult<CommentDto>`) |
| `CommunityController` | `CreateComment` (`POST api/community/comments`) | `200`, `401` |
| `ContactController` | `CreateContact` (`POST api/contacts`) | `200` (`ContactResponse`), `400` |
| `ContactController` | `GetContacts` (`GET api/contacts`) | `200` (`PagedResult<ContactResponse>`), `401`, `403` |
| `ContactController` | `GetContactById` (`GET api/contacts/{id}`) | `200` (`ContactResponse`), `404` |
| `ContactController` | `UpdateStatus` (`PUT api/contacts/{id}/status`) | `200` (`ContactResponse`), `401`, `403`, `404` |
| `ContactController` | `DeleteContact` (`DELETE api/contacts/{id}`) | `204`, `404` |
| `DashboardController` | `GetDashboard` (`GET api/dashboard`) | `200` (`DashboardResponse`), `401`, `403` |
| `DonationController` | `Donation` (`POST api/donations`) | `200` (`DonationResponse`), `400`, `500` |
| `DonationController` | `PayOSWebhook` (`POST api/donations/webhook`) | `200`, `400` |
| `DonationController` | `GetPaymentInfo` (`GET api/donations/{oderCode}`) | `200` (`PaymentLinkInformation`) |
| `DonationController` | `GetPublicDonationHistory` (`GET api/donations/history`) | `200` (`IEnumerable<DonationHistoryDto>`), `500` |
| `EventController` | `GetEvents` (`GET api/events`) | `200` (`PagedResult<EventDto>`) |
| `EventController` | `GetEventDetail` (`GET api/events/{slug}`) | `200` (`EventDto`), `404` |
| `EventController` | `CreateEvent` (`POST api/events`) | `200`, `400`, `401`, `403` |
| `EventController` | `JoinEvent` (`POST api/events/{id}/join`) | `200`, `400` |
| `FeedbackController` | `GetAll` (`GET api/feedbacks`) | `200` (`PagedResult<FeedbackResponse>`) |
| `FeedbackController` | `GetById` (`GET api/feedbacks/{id}`) | `200` (`FeedbackResponse`), `404` |
| `FeedbackController` | `Create` (`POST api/feedbacks`) | `200` |
| `FeedbackController` | `Update` (`PUT api/feedbacks/{id}`) | `200` |
| `FeedbackController` | `Delete` (`DELETE api/feedbacks/{id}`) | `200` |
| `MediaController` | `UploadImage` (`POST api/media/image`) | `200`, `400`, `401` |
| `MediaController` | `UploadVideo` (`POST api/media/video`) | `200`, `400`, `401` |

- **Client Sync Impact:** Runtime routes, DTO shapes, and auth rules do **not** change in `BE-01`; however, `/openapi/v1.json` becomes the official OpenAPI 3.x document URL (replacing `/swagger/v1/swagger.json`) for `eco-web-client` `openapi-typescript` (`FE-05`).

---

## 4. Allowed Files (Strict Scope for `implementer` & `qa-guardian`)

### Production Code & Build Config (`implementer`)
- `global.json` *(new)*
- `Directory.Packages.props` *(new)*
- `Dockerfile`
- `EcoAPI/EcoAPI.csproj`
- `EcoBO/EcoBO.csproj`
- `EcoRepository/EcoRepository.csproj`
- `EcoService/EcoService.csproj`
- `EcoBO/efpt.config.json`
- `EcoAPI/OpenApi/BearerSecuritySchemeTransformer.cs` *(new)*
- `EcoAPI/Program.cs`
- `EcoAPI/Properties/launchSettings.json`
- `EcoService/Helpers/DateTimeExtensions.cs` *(delete)*
- `EcoService/Services/PayOSService.cs` *(remove `using EcoService.Helpers;` and `.ToVietnamTime()` on line 79 only)*
- `EcoService/Services/FeedbackService.cs` *(change `DateTime.Now` -> `DateTime.UtcNow` on line 74 only)*
- `EcoAPI/Controllers/CommunityController.cs`
- `EcoAPI/Controllers/ContactController.cs`
- `EcoAPI/Controllers/DashboardController.cs`
- `EcoAPI/Controllers/DonationController.cs`
- `EcoAPI/Controllers/EventController.cs`
- `EcoAPI/Controllers/FeedbackController.cs`
- `EcoAPI/Controllers/MediaController.cs`

### Verification / Tests (`qa-guardian`)
- *(No test project exists yet — xUnit/Testcontainers harness is deferred to `BE-05`.)* `qa-guardian` performs build, runtime OpenAPI/Scalar/Health endpoint smoke verification, and optional Docker build verification without adding new test projects.

---

## 5. Acceptance Criteria
- [ ] `dotnet --version` outputs `10.0.xxx` and `global.json` locks the solution to `.NET 10` (`rollForward: latestFeature`).
- [ ] `Directory.Packages.props` manages all NuGet versions centrally (`ManagePackageVersionsCentrally=true`); all 4 `.csproj` files target `net10.0` with zero inline `Version="..."` attributes and zero `Swashbuckle.AspNetCore` references.
- [ ] `Npgsql.EntityFrameworkCore.PostgreSQL`, EF Core `Design`/`Tools`, `JwtBearer`, `HealthChecks.EntityFrameworkCore`, `Configuration.Json`, and `Microsoft.AspNetCore.OpenApi` are aligned to `10.0.x` with zero package downgrade/version-drift warnings (`NU1605`/`NU1107`).
- [ ] `EcoBO/efpt.config.json` has `"CodeGenerationMode": 6`, and `EcoBO/Models` is untouched.
- [ ] `EcoService/Helpers/DateTimeExtensions.cs` (`ToVietnamTime()`) is deleted, `PayOSService.cs` returns `t.DateTrade` directly, and `FeedbackService.cs` creates records with `DateTime.UtcNow`.
- [ ] `dotnet build Eco.sln --nologo` passes cleanly with zero errors and zero new warnings.
- [ ] Running `EcoAPI` in `Development` serves valid OpenAPI JSON at `GET /openapi/v1.json` (including `Bearer` security scheme and typed schemas from `[ProducesResponseType]`), renders Scalar UI at `GET /scalar/v1`, and responds on `GET /health` without `Npgsql 10` / `InvariantGlobalization` startup failures.
- [ ] `payOS 1.0.9` initializes cleanly on `.NET 10` (`PayOSService` / `DonationController`) without breaking existing endpoints.
- [ ] `Dockerfile` builds cleanly (`aspnet:10.0` / `sdk:10.0`, copying `Directory.Packages.props` and `global.json` before `dotnet restore`).

---

## 6. Verification Commands
```powershell
# 1. Verify .NET 10 SDK & restore/build
dotnet --version
dotnet restore Eco.sln
dotnet build Eco.sln --nologo -c Release

# 2. Run API in Development & verify OpenAPI, Scalar, and Health endpoints
dotnet run --project EcoAPI --launch-profile http
# In a second terminal:
curl.exe -sS -o NUL -w "openapi:%{http_code}\n" http://localhost:5283/openapi/v1.json
curl.exe -sS -o NUL -w "scalar:%{http_code}\n" http://localhost:5283/scalar/v1
curl.exe -sS -i http://localhost:5283/health
# Inspect Bearer security scheme & paths in OpenAPI JSON:
curl.exe -sS http://localhost:5283/openapi/v1.json | Select-String -Pattern "Bearer|api/donations|api/community"

# 3. Optional Docker verification (if Docker Desktop is running)
docker build -t eco-api:net10-check .
```

---

## 7. Risks & Locked Decisions
- **Locked Decisions (Approved 2026-12-12):**
  - Keep `payOS 1.0.9` in `BE-01` (defer `2.x` `PayOSClient` migration to `BE-04b`, unless `.NET 10` compatibility fails).
  - Create root `global.json` (`10.0.100`, `latestFeature`) and add `[ProducesResponseType]` metadata across the 7 active controllers.
  - Remove `ToVietnamTime()` (`EcoService/Helpers/DateTimeExtensions.cs`) and standardize `FeedbackService.cs` to `DateTime.UtcNow`.
- **[Blocker — Prerequisite]** `.NET 10 LTS SDK` is not yet installed on the local machine (`6.0.428` and `8.0.100` only). `implementer` cannot build or verify until the user completes Section 2.
- **[Major — Compatibility]** `payOS 1.0.9` was built prior to `.NET 10`; while expected to run via netstandard/net8 compatibility, any NuGet or runtime failure triggers the Contingency Plan in Section 3.3.
- **[Minor — Globalization]** `<InvariantGlobalization>true</InvariantGlobalization>` in `EcoAPI.csproj` with `Npgsql 10` must be runtime-checked via `/health` and donation/community endpoints.
- **[Minor — EF Core Power Tools]** Developers using VS EF Core Power Tools must update their VS extension / `efcpt` CLI to `10.x` before `BE-06`.

---

## 8. Session Handoff Checklist
- [x] User reviewed and flipped `Status` from `DRAFT` to `APPROVED` (2026-12-12)
- [ ] User installed `.NET 10 LTS SDK` on Windows and verified `dotnet --version` -> `10.0.xxx`
- [ ] Start a **fresh chat session** (loading the updated `eco-api` workspace) for execution (`implementer` on `Model: "inherit"`), loading ONLY this Spec + `Allowed Files`
