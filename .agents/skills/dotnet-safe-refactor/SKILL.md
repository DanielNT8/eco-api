---
name: dotnet-safe-refactor
description: >-
  Use when refactoring .NET backend code in EcoWebPage/eco-api, upgrading to .NET 10 LTS,
  fixing EF Core/Npgsql/PayOS/Auth/N+1 bugs, writing DB-First SQL migrations, or extracting Modular Monolith modules.
---

# Safe Backend Refactor (`EcoWebPage` -> `eco-api` `.NET 10 LTS`)

Follow this behavior-preserving sequence for all backend changes:

## Workflow
1. **Verify Spec Gate:** Confirm an `APPROVED` spec exists in `docs/specs/<slug>.md` with explicit `Allowed Files` and rollback criteria.
2. **Load Conditional References:**
   - Read [references/coding-standards.md](./references/coding-standards.md) whenever writing or editing C#, SQL migrations, or API endpoints.
   - Read [references/refactor-checklist.md](./references/refactor-checklist.md) whenever extracting modules, changing DB schemas, or upgrading `.NET 10` / NuGet packages.
3. **Characterize First:** Invoke `qa-guardian` to lock current HTTP routes, status codes, and response shapes before modifying business code.
4. **Apply Atomic Strangler Steps:** Separate structural/package moves from behavioral/bug fixes. Never mix schema changes with unrelated feature edits.
5. **Verify & Audit:** Run `dotnet build EcoWebPage.sln --nologo` and `dotnet test` after every step; escalate `implementer`/`qa-guardian` to `inherit`/`pro` for Payment Ledger, Auth, Concurrency, or DbContext isolation slices.
