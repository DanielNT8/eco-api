# Spec: <Short Feature or Refactor Title>

- **Slug:** `<kebab-case-slug>`
- **Status:** `DRAFT` <!-- Change to APPROVED only after explicit user approval -->
- **Owner / Author:** `architect`
- **Target Repo:** `EcoWebPage` (`eco-api`, `.NET 10 LTS`)
- **Related ADR / Debt ID:** `ADR-0001` / `BE-XX`
- **Escalated Model Tier:** `flash` *(default for CRUD/UI/lint/routine refactors)* | `inherit` / `pro` *(REQUIRED if ANY applies: (a) money/wallet/ledger/payments/auth/token/security; (b) cross-module/cross-repo/API-contract/DB-schema; (c) concurrency/transactions/idempotency; (d) ambiguous spec/design decisions; (e) > ~5 files; (f) `flash` failed once. Frontmatter cannot pin Neon/Carbon/Opus—select it in the chat menu and pass `Model: "inherit"`)*

## 1. Objective & Non-Goals
- **Objective:** Clear, testable outcome in 2–3 sentences.
- **Out of Scope (Non-Goals):** Explicitly list what `implementer` must NOT touch.

## 2. Design, DB & Contract Changes
- **Module / Schema Impact:** `<module>` (`database/migrations/NNNN_<name>.sql` if DB changes; confirm zero cross-schema FKs and RLS `deny-all`).
- **OpenAPI / Client Impact:** Routes (`/api/v1/...`), DTOs, `ProblemDetails` `errorCode` (100% English), flag if `eco-web-client` or Unity needs `api-contract-sync`.
- **Security, Concurrency & Cloud Run Notes:** AuthZ, idempotency, rate limits, no background loops assuming always-on CPU.

## 3. Allowed Files (Strict Scope for `implementer` & `qa-guardian`)
### Production Code (`implementer`)
- `path/to/file1.cs`

### Tests (`qa-guardian`)
- `tests/...`

## 4. Acceptance Criteria
- [ ] Criterion 1 (observable, verifiable)
- [ ] Criterion 2
- [ ] Build, `NetArchTest`, and tests pass with zero warnings/errors

## 5. Verification Commands
```powershell
dotnet build Eco.sln --nologo
dotnet test Eco.sln --nologo
```

## 6. Execution Handoff Checklist
- [ ] User reviewed and flipped `Status` to `APPROVED`
- [ ] Proceed directly in the current session loading this Spec + `Allowed Files` (use `/compact` only if context gets long, or open a new session only if workspace/SDK changed)
