# Pull Request Summary Template

## Summary
- **What changed:** (2–3 crisp bullets)
- **Spec / ADR:** `docs/specs/<slug>.md` | `docs/adr/NNNN-...md`
- **Conventional Commit Title:** `<type>(<scope>): <imperative summary>`

## Verification Evidence
- **Build / Lint:** `<command>` — PASS
- **Tests:** `<command>` — `<passed>/<total>` PASS
- **PR Reviewer Audit:** Security `OK` | Concurrency/Ledger `OK` | Perf/N+1 `OK` | Spec Alignment `OK`

## API & Database Impact
- **OpenAPI / Client Sync:** `None` | `<eco-web-client / Unity sync details>`
- **SQL Migration:** `None` | `database/migrations/NNNN_<name>.sql`

## Risk & Rollback Plan
- **Blast Radius:** `<affected modules / routes>`
- **Rollback:** `git revert <commit>` (+ SQL rollback script if DB changed)

## Living Docs Synced
- [ ] `docs/ARCHITECTURE.md` / `docs/DATABASE_DESIGN.md` (or N/A)
- [ ] `docs/BUSINESS_LOGIC.md` (or N/A)
- [ ] `docs/TECH_DEBT.md` (or N/A)

## Lessons Learned / Skill Updates
- **Repeatable Defects Found:** `None` | `<brief note from pr-reviewer / qa-guardian>`
- **Proposed / Approved Skill Rule (`DO / DON'T`):** `None` | `<target skill path + 1-line rule summary>`
