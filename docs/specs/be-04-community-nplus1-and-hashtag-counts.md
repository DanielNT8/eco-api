# Spec: Eliminate Community & Event N+1 Queries, Atomic Hashtag Usage Counts, Soft-Delete & Testcontainers PostgreSQL

- **Slug:** `be-04-community-nplus1-and-hashtag-counts`
- **Status:** `APPROVED` <!-- Approved by owner on 2026-12-26 -->
- **Owner / Author:** `architect`
- **Target Repo:** `eco-api` (`Eco.sln`, `.NET 10 LTS`)
- **Related ADR / Debt ID:** `ADR-0001` / `BE-04` *(plus `Testcontainers.PostgreSql` + `DbCommandInterceptor` SQL counter pulled early from `BE-05`)*
- **Escalated Model Tier:** `inherit` *(Required: (a) auth/AuthZ on `DELETE /api/community/posts/{id}`, (b) API contract addition in `/openapi/v1.json`, (c) DB transactions / concurrency / atomic `ON CONFLICT` & `ExecuteUpdateAsync`, (e) > 5 files)*
- **Git Workflow:** Branch `feat/be-04-community-nplus1-and-hashtag-counts` (branched from synced `main` at `53daca9`) -> open 1 PR -> wait for green GitHub Actions CI (including PostgreSQL Testcontainers) -> Squash and merge into `main` (never push directly to `main`).

---

## 1. Objective & Non-Goals
- **Objective:** Eliminate N+1 SQL queries in `CommunityService.GetPostsAsync` and `EventService.GetEventsAsync`, eliminate the redundant hashtag query and full-entity update in `CommunityService.GetPostDetailBySlugAsync`, enable `.AsNoTracking()` across all read-only Community and Event repository queries, implement transactional hashtag normalization/deduplication/atomic `usage_count` increment (deadlock-free PostgreSQL `INSERT ... SELECT FROM unnest(...) ON CONFLICT (tag_name) DO UPDATE`), add soft-delete endpoint `DELETE /api/community/posts/{id}` (Author or Admin AuthZ, atomic conditional `ExecuteUpdateAsync` + floored `usage_count` decrement), and establish the permanent 2-tier test pyramid (`FakeRepository` unit + HTTP contract tests + `Testcontainers.PostgreSql` `4.17.0` with `postgres:16-alpine` and EF Core `DbCommandInterceptor` SQL query counting).
- **Out of Scope (Non-Goals):**
  - Zero DB schema DDL / `ALTER TABLE` on Supabase (6-schema rebuild & versioned SQL migrations belong to `BE-06`).
  - Zero renaming of DTOs/folders/controllers/routes (`PostDTOs.cs`, `PaymentsController`, `{oderCode}` route rename belong to `BE-04b`).
  - Zero `EcoBO` SDK decoupling, Direct Signed Cloudinary Upload, or `NetArchTest` (`BE-05`).
  - Zero changes to `ToggleLikeAsync` / `CreateCommentAsync` counter concurrency beyond ensuring `GetPostByIdAsync` filters `DeletedAt == null` (full counter concurrency/Outbox belongs to `BE-06`).
  - Zero changes to `eco-web-client` code (only document the new `DELETE /api/community/posts/{id}` endpoint for `api-contract-sync` / `FE-05`; zero new `ErrorCodes` required since `AUTH_UNAUTHORIZED`, `AUTH_FORBIDDEN`, and `POST_NOT_FOUND` already exist in the 28-code contract).
  - **Absolute Secret Boundary:** NEVER read, list (`dotnet user-secrets list`), or modify `UserSecrets` (`secrets.json`), real `.env` files, or hosting environment variables (Render/Vercel/Cloudflare). Zero new config template keys are required in `EcoAPI/appsettings.json`.

---

## 2. Design, DB, Contract & Security Changes

### 2.1 Batch O(1) Reads & `.AsNoTracking()` (`CommunityService`, `CommunityRepository`, `EventService`, `EventRepository`)
- **`ICommunityRepository` / `CommunityRepository`:**
  - Add `Task<Dictionary<Guid, List<string>>> GetHashtagsByPostIdsAsync(IReadOnlyCollection<Guid> postIds, CancellationToken cancellationToken = default)`:
    - Short-circuit empty `postIds` -> return empty `Dictionary<Guid, List<string>>` without querying DB.
    - Query `CommunityPostTags.AsNoTracking().Where(pt => postIds.Contains(pt.PostId)).Select(pt => new { pt.PostId, pt.Hashtag.TagName })` and group into `Dictionary<Guid, List<string>>`.
  - Add `Task<HashSet<Guid>> GetLikedPostIdsAsync(Guid userId, IReadOnlyCollection<Guid> postIds, CancellationToken cancellationToken = default)`:
    - Short-circuit empty `postIds` -> return empty `HashSet<Guid>` without querying DB.
    - Query `CommunityInteractions.AsNoTracking().Where(x => x.UserId == userId && x.TargetType == "POST" && x.InteractionType == "LIKE" && postIds.Contains(x.TargetId)).Select(x => x.TargetId)`.
  - Add `Task IncrementPostViewCountAsync(Guid postId, CancellationToken cancellationToken = default)`:
    - Atomic EF Core 10 `ExecuteUpdateAsync` on `p.Id == postId && p.DeletedAt == null` setting `ViewCount = (p.ViewCount ?? 0) + 1`.
  - Add `Task<Guid?> GetPostAuthorIdAsync(Guid postId, CancellationToken cancellationToken = default)`:
    - `.AsNoTracking()` scalar projection of `p.UserId` where `p.Id == postId && p.DeletedAt == null` (returns `null` if missing or soft-deleted).
  - Filter `p.DeletedAt == null` on `GetPostsAsync`, `GetPostByIdAsync`, `GetPostBySlugAsync`, and `GetPostAuthorIdAsync`.
  - Normalize `filter.Tag` in `GetPostsAsync` using `.Trim().TrimStart('#').ToLowerInvariant()`.
  - Add `.AsNoTracking()` to **all** read-only queries in `CommunityRepository`:
    - `GetPostBySlugAsync`
    - `GetHashtagsByPostIdAsync`
    - `SearchHashtagsAsync`
    - `GetTrendingHashtagsAsync` (also filter `(h.UsageCount ?? 0) > 0` with deterministic `.OrderByDescending(h => h.UsageCount).ThenBy(h => h.TagName)`)
    - `GetCommentsByPostIdAsync`
    - `GetPostAuthorIdAsync`
- **`CommunityService.GetPostsAsync`:**
  - Collect `postIds = pagedEntities.Items.Select(p => p.Id).ToList()`.
  - When `postIds.Count > 0`, fetch `hashtagsByPostId` in **1** call and (only if `currentUserId.HasValue`) `likedPostIds` in **1** call; skip both when `postIds.Count == 0`.
  - Exact SQL query count per request (O(1) regardless of `pageSize`):
    - **2** SQL queries (empty page)
    - **3** SQL queries (non-empty anonymous)
    - **4** SQL queries (non-empty authenticated)
- **`CommunityService.GetPostDetailBySlugAsync`:**
  - Reuse already-included `entity.CommunityPostTags.Select(pt => pt.Hashtag.TagName).ToList()` (drop redundant `GetHashtagsByPostIdAsync` call).
  - Call `await _repo.IncrementPostViewCountAsync(entity.Id)` instead of full-entity `UpdatePostAsync(entity)`; set `dto.ViewCount = (entity.ViewCount ?? 0) + 1`.
  - When `currentUserId.HasValue`, call `GetLikedPostIdsAsync(currentUserId.Value, new[] { entity.Id })` (read-only `.AsNoTracking()`) instead of tracked `GetInteractionAsync`.
- **`IEventRepository` / `EventRepository` / `EventService`:**
  - Add `Task<HashSet<Guid>> GetRegisteredEventIdsAsync(Guid userId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default)` with empty `eventIds` short-circuit and `.AsNoTracking()`.
  - Add `.AsNoTracking()` to `GetEventBySlugAsync`.
  - Update `EventService.GetEventsAsync` to call `GetRegisteredEventIdsAsync` once when `currentUserId.HasValue && result.Items.Count > 0`.
  - Exact SQL query count per request (O(1) regardless of `pageSize`): **2** (anonymous/empty), **3** (authenticated).

### 2.2 Transactional Hashtag Normalization, Validation & Deadlock-Free Atomic Upsert (`CreatePostAsync`)
- **`EcoService/Validators/CreatePostRequestValidator.cs`:**
  - Retain existing rules: `Title` (`NotEmpty`, `MaximumLength(200)`), `Content` (`NotEmpty`, `MaximumLength(20000)`), `Hashtags` (`Count <= 10`).
  - Add per-tag length validation matching `userservices.community_hashtags.tag_name` (`varchar(50)`): every non-whitespace normalized tag (`tag.Trim().TrimStart('#')`) must be `<= 50` characters. Reject oversized tags with `"Each hashtag cannot exceed 50 characters."`.
- **`CommunityService.CreatePostAsync`:**
  - Normalize `request.Hashtags`: for each non-null item, apply `.Trim().TrimStart('#').ToLowerInvariant()`, discard empty strings, deduplicate (`Distinct(StringComparer.Ordinal)`), and sort alphabetically (`OrderBy(t => t, StringComparer.Ordinal)`) to enforce deterministic lock order across concurrent transactions.
  - Guard `CommunityService.SearchHashtagsAsync` against null/whitespace `keyword`: `(keyword ?? string.Empty).Trim().TrimStart('#').ToLowerInvariant()`.
  - Persist post + upsert hashtags + insert `CommunityPostTag` rows atomically through a single repository method:
    `Task CreatePostWithHashtagsAsync(CommunityPost post, IReadOnlyList<string> normalizedTagNames, CancellationToken cancellationToken = default)`.
- **`CommunityRepository.CreatePostWithHashtagsAsync`:**
  - Wrap inside `await _context.Database.CreateExecutionStrategy().ExecuteAsync(...)` + `await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);`.
  - Step 1: Add `post` and call `SaveChangesAsync(cancellationToken)`.
  - Step 2 (if `normalizedTagNames.Count > 0`): Execute 1 parameterized PostgreSQL statement via `_context.Database.SqlQueryRaw<Guid>` with explicit `NpgsqlParameter` (`NpgsqlDbType.Array | NpgsqlDbType.Varchar` for `@tagNames` and `NpgsqlDbType.TimestampTz` for `@now` — intercepted by `DbCommandInterceptor` and participating in the active EF Core transaction):
    ```sql
    INSERT INTO userservices.community_hashtags (id, tag_name, usage_count, created_at)
    SELECT gen_random_uuid(), t.tag_name, 1, @now
    FROM unnest(@tagNames) AS t(tag_name)
    ON CONFLICT (tag_name)
    DO UPDATE SET usage_count = COALESCE(userservices.community_hashtags.usage_count, 0) + 1
    RETURNING id AS "Value"
    ```
    *Note:* Alphabetically sorted `normalizedTagNames` eliminates lock-order inversion deadlocks when concurrent posts share multiple hashtags; `ON CONFLICT (tag_name)` eliminates `23505` unique violation failures and lost `usage_count` increments.
  - Step 3: Build and insert `CommunityPostTag` rows via `AddRange` + `SaveChangesAsync(cancellationToken)`.
  - Step 4: `await transaction.CommitAsync(cancellationToken);`.

### 2.3 Soft-Delete Endpoint (`DELETE /api/community/posts/{id}`), AuthZ & Atomic `usage_count` Decrement
- **New Exception (`EcoBO/Exceptions/ForbiddenException.cs`):**
  - Inherits `AppException`, using `StatusCodes.Status403Forbidden`, `ErrorCodes.AUTH_FORBIDDEN`, and title `"Forbidden"`. `GlobalExceptionHandler` already maps any `AppException` to RFC 7807 `ProblemDetails`.
- **`EcoAPI/Controllers/CommunityController.cs`:**
  - Add `[Authorize]` `[HttpDelete("posts/{id}")]` `DeletePost(Guid id)`.
  - OpenAPI annotations:
    - `[ProducesResponseType(StatusCodes.Status204NoContent)]`
    - `[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]`
    - `[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]`
    - `[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]`
  - Validate `TryGetRequiredUserId(out var userId)` (else return `401 AUTH_UNAUTHORIZED`), read `bool isAdmin = User.IsInRole("Admin");`, call `await _service.DeletePostAsync(id, userId, isAdmin);`, and return `NoContent()` (`204`).
- **`ICommunityService` / `CommunityService.DeletePostAsync(Guid postId, Guid currentUserId, bool isAdmin)`:**
  1. `var authorId = await _repo.GetPostAuthorIdAsync(postId);` (`.AsNoTracking()`, filters `DeletedAt == null`).
  2. If `authorId is null` -> throw `NotFoundException(ErrorCodes.POST_NOT_FOUND, "Post not found.")` (`404`).
  3. If `!isAdmin && authorId.Value != currentUserId` -> throw `ForbiddenException(ErrorCodes.AUTH_FORBIDDEN, "You do not have permission to delete this post.")` (`403`).
  4. `var deleted = await _repo.SoftDeletePostWithHashtagDecrementAsync(postId, DateTime.UtcNow);`
  5. If `!deleted` -> throw `NotFoundException(ErrorCodes.POST_NOT_FOUND, "Post not found.")` (`404` — ensures concurrent duplicate delete never double-decrements `usage_count`).
- **`CommunityRepository.SoftDeletePostWithHashtagDecrementAsync(Guid postId, DateTime deletedAtUtc, CancellationToken cancellationToken = default)`:**
  - Wrap inside `CreateExecutionStrategy().ExecuteAsync(...)` + `BeginTransactionAsync(cancellationToken)`.
  - Step 1: Atomic conditional `ExecuteUpdateAsync`:
    ```csharp
    var rowsAffected = await _context.CommunityPosts
        .Where(p => p.Id == postId && p.DeletedAt == null)
        .ExecuteUpdateAsync(
            s => s.SetProperty(p => p.DeletedAt, deletedAtUtc)
                  .SetProperty(p => p.Status, "DELETED")
                  .SetProperty(p => p.UpdatedAt, deletedAtUtc),
            cancellationToken);
    if (rowsAffected == 0)
    {
        await transaction.RollbackAsync(cancellationToken);
        return false;
    }
    ```
  - Step 2: Query `.AsNoTracking()` distinct `HashtagId`s for `postId`, ordered by `HashtagId` for deterministic lock ordering.
  - Step 3: If `hashtagIds.Count > 0`, execute atomic floored decrement:
    ```csharp
    await _context.CommunityHashtags
        .Where(h => hashtagIds.Contains(h.Id))
        .ExecuteUpdateAsync(
            s => s.SetProperty(h => h.UsageCount, h => (h.UsageCount ?? 0) > 0 ? (h.UsageCount ?? 0) - 1 : 0),
            cancellationToken);
    ```
  - Step 4: `await transaction.CommitAsync(cancellationToken); return true;`.
- **API Contract Sync (`api-contract-sync` -> `eco-web-client` `FE-05`):**
  - Adds `DELETE /api/community/posts/{id}` (`204` / `401` / `403` / `404`) to `/openapi/v1.json`.
  - Reuses existing canonical `ErrorCodes` (`AUTH_UNAUTHORIZED`, `AUTH_FORBIDDEN`, `POST_NOT_FOUND`) — **zero** changes to the 28-code contract in `eco-web-client/src/shared/lib/apiError.js`.

### 2.4 Permanent 2-Tier Testing Architecture (`Testcontainers.PostgreSql` + `DbCommandInterceptor`)
- **Packages:**
  - Add `<PackageVersion Include="Testcontainers.PostgreSql" Version="4.17.0" />` to `Directory.Packages.props`.
  - Add `<PackageReference Include="Testcontainers.PostgreSql" />` to `tests/EcoAPI.Tests/EcoAPI.Tests.csproj`.
- **Tier 1 — Fast Unit & HTTP Contract Tests (no Docker required; runnable via `--filter "Category!=Integration"`):**
  - `tests/EcoAPI.Tests/CommunityServiceTests.cs`: counting `FakeCommunityRepository` proving O(1) batch calls for `pageSize = 0, 1, 20` (anonymous & authenticated), `GetPostDetailBySlugAsync` skips redundant hashtag query and increments `ViewCount`, `CreatePostAsync` normalizes/deduplicates/sorts hashtags, `DeletePostAsync` AuthZ matrix (`404`, `403` non-author, `204` author, `204` Admin, `404` concurrent loser), and `CreatePostRequestValidator` rejects tags > 50 chars.
  - `tests/EcoAPI.Tests/EventServiceTests.cs`: counting `FakeEventRepository` proving O(1) batch `GetRegisteredEventIdsAsync` for `pageSize = 0, 1, 20` (anonymous & authenticated).
  - `tests/EcoAPI.Tests/CommunityEndpointTests.cs`: `WebApplicationFactory` tests (with updated `StubCommunityService`) verifying `DELETE /api/community/posts/{id}` returns `401`/`403`/`404`/`204` + RFC 7807 `ProblemDetails`, and `/openapi/v1.json` exposes `DELETE /api/community/posts/{id}`.
- **Tier 2 — Real PostgreSQL Integration Tests (`[Trait("Category", "Integration")]`; runs in `dotnet test` & GitHub Actions `ubuntu-latest`):**
  - `tests/EcoAPI.Tests/Fixtures/PostgresTestContainerFixture.cs`: `IAsyncLifetime` + `[CollectionDefinition("PostgresIntegration")]` sharing a single `postgres:16-alpine` container across the collection for fast execution; zero secrets/Supabase contact.
    - **Critical Pitfall Guard:** Do **NOT** call `EcoDbContext.Database.EnsureCreatedAsync()`, because legacy `EcoDbContext` declares Supabase-only extensions (`pg_graphql`, `supabase_vault`) absent in `postgres:16-alpine`. Bootstrap the exact `identity` and `userservices` tables via an idempotent SQL script inside `PostgresTestContainerFixture` with comment:
      `// TODO(BE-06): replace bootstrap SQL with database/migrations/*.sql`
  - `tests/EcoAPI.Tests/Fixtures/SqlQueryCounterInterceptor.cs`: EF Core `DbCommandInterceptor` counting executed SQL commands per test scope (resettable, thread-local/instance-scoped).
  - `tests/EcoAPI.Tests/CommunityRepositoryIntegrationTests.cs` (`[Collection("PostgresIntegration")]`, `[Trait("Category", "Integration")]`):
    1. **Real SQL O(1) Proof (`CommunityService.GetPostsAsync`):** Seed 20 posts with tags & likes -> assert `sqlCount(pageSize = 20) == sqlCount(pageSize = 1)` (exact 3 SQL anonymous / 4 SQL authenticated; 2 SQL empty page).
    2. **Real SQL O(1) Proof (`EventService.GetEventsAsync`):** Seed 15 events & registrations -> assert `sqlCount(pageSize = 15) == sqlCount(pageSize = 1)` (exact 3 SQL authenticated).
    3. **Real `GetPostDetailBySlugAsync`:** Verifies hashtags populated from `.Include`, `ViewCount` incremented atomically in Postgres, and soft-deleted post throws `NotFoundException(POST_NOT_FOUND)`.
    4. **Real Concurrent Hashtag Upsert (`CreatePostAsync`):** Execute 2 parallel `CreatePostAsync` calls (`Task.WhenAll` on separate `EcoDbContext` instances) creating the SAME brand-new tags (`["#eco", "GREEN"]` and `["green", "#Eco"]`) -> zero `23505`, zero deadlock, both tags reach `usage_count == 2`, both posts linked cleanly.
    5. **Real Soft-Delete & Concurrent Double-Delete (`DeletePostAsync`):**
       - Single delete sets `deleted_at IS NOT NULL` and `status = 'DELETED'`, hides post from `GetPostsAsync` / `GetPostBySlugAsync` / `GetPostByIdAsync`, decrements tag `usage_count` (floored at `0`), and excludes `usage_count == 0` tags from `GetTrendingHashtagsAsync`.
       - Two parallel `DeletePostAsync` calls (`Task.WhenAll` on separate `EcoDbContext` instances) -> exactly 1 succeeds and 1 throws `NotFoundException(POST_NOT_FOUND)`, `usage_count` decremented **exactly once**.

---

## 3. Allowed Files (Strict Scope for `implementer` & `qa-guardian`)

### Production Code (`implementer`)
- `EcoBO/Exceptions/ForbiddenException.cs` *(new)*
- `EcoService/Validators/CreatePostRequestValidator.cs`
- `EcoRepository/Interfaces/ICommunityRepository.cs`
- `EcoRepository/Repositories/CommunityRepository.cs`
- `EcoService/Interfaces/ICommunityService.cs`
- `EcoService/Services/CommunityService.cs`
- `EcoAPI/Controllers/CommunityController.cs`
- `EcoRepository/Interfaces/IEventRepository.cs`
- `EcoRepository/Repositories/EventRepository.cs`
- `EcoService/Services/EventService.cs`

### Tests & Test Infrastructure (`qa-guardian`)
- `Directory.Packages.props` *(only add `Testcontainers.PostgreSql 4.17.0`)*
- `tests/EcoAPI.Tests/EcoAPI.Tests.csproj` *(only add `Testcontainers.PostgreSql` reference)*
- `tests/EcoAPI.Tests/Fixtures/EcoApiWebApplicationFactory.cs` *(update `StubCommunityService` for `DeletePostAsync`)*
- `tests/EcoAPI.Tests/Fixtures/PostgresTestContainerFixture.cs` *(new)*
- `tests/EcoAPI.Tests/Fixtures/SqlQueryCounterInterceptor.cs` *(new)*
- `tests/EcoAPI.Tests/CommunityServiceTests.cs` *(new)*
- `tests/EcoAPI.Tests/EventServiceTests.cs` *(new)*
- `tests/EcoAPI.Tests/CommunityEndpointTests.cs` *(new)*
- `tests/EcoAPI.Tests/CommunityRepositoryIntegrationTests.cs` *(new)*

---

## 4. Acceptance Criteria
- [ ] `CommunityService.GetPostsAsync` executes constant O(1) SQL queries verified on real PostgreSQL: 2 (empty), 3 (anonymous), 4 (authenticated) regardless of `pageSize`.
- [ ] `EventService.GetEventsAsync` executes constant O(1) SQL queries verified on real PostgreSQL: 2 (anonymous/empty), 3 (authenticated) regardless of `pageSize`.
- [ ] `CommunityService.GetPostDetailBySlugAsync` reuses included hashtags (zero duplicate query) and increments `ViewCount` atomically via `ExecuteUpdateAsync`.
- [ ] All read-only queries in `CommunityRepository` and `EventRepository.GetEventBySlugAsync` use `.AsNoTracking()` and filter `DeletedAt == null` on posts.
- [ ] `CreatePostAsync` normalizes, deduplicates, sorts hashtags, validates max 50 chars/tag, and upserts atomically via `INSERT ... SELECT FROM unnest(...) ON CONFLICT (tag_name) DO UPDATE` inside 1 transaction (parallel brand-new tag creation produces zero `23505` / deadlock and exact `usage_count`).
- [ ] `DELETE /api/community/posts/{id}` enforces `[Authorize]` + Author-or-Admin AuthZ (`401`/`403`/`404`/`204`), soft-deletes atomically, decrements `usage_count` floored at `0`, and parallel double-delete decrements exactly once.
- [ ] `/openapi/v1.json` documents `DELETE /api/community/posts/{id}` with zero changes to the 28 canonical `ErrorCodes` and zero new config keys in `EcoAPI/appsettings.json`.
- [ ] `dotnet build Eco.sln --nologo -c Release`, Tier 1 unit/contract tests, Tier 2 PostgreSQL Testcontainers integration tests, and `pr-reviewer` audit all PASS.

---

## 5. Verification Commands
```powershell
dotnet build Eco.sln --nologo -c Release
dotnet test Eco.sln --nologo -c Release --filter "Category!=Integration"
dotnet test Eco.sln --nologo -c Release
```

---

## 6. Execution Handoff Checklist
- [x] User reviewed and flipped `Status` to `APPROVED`
- [ ] Proceed directly in the current session loading this Spec + `Allowed Files` (use `/compact` only if context gets long, or open a new session only if workspace/SDK changed)
