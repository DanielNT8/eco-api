---
name: pr-changelog-sync
description: >-
  Use after implementation, QA tests, and PR review pass, or when the user asks to draft a PR summary,
  verify Conventional Commits, or sync ARCHITECTURE.md, BUSINESS_LOGIC.md, DATABASE_DESIGN.md, and TECH_DEBT.md.
---

# PR & Living Documentation Sync

Keep pull requests audit-ready and prevent documentation rot after every merged slice.

## Workflow
1. **Collect Evidence:** Gather changed files, approved spec (`docs/specs/<slug>.md`), build/lint/test results, and `pr-reviewer` audit outcome.
2. **Verify Commit Hygiene:** Ensure English Conventional Commits (`feat|fix|refactor|test|docs|chore|perf(scope): summary`).
3. **Sync Living Docs (Only Affected Files):**
   - Module/hosting/stack topology changed -> update `docs/ARCHITECTURE.md`.
   - Domain rules/user flows changed -> update `docs/BUSINESS_LOGIC.md`.
   - Schema/migrations/RLS/indexes changed -> update `docs/DATABASE_DESIGN.md`.
   - Debt resolved or newly discovered -> update `docs/TECH_DEBT.md`.
4. **Format PR Output:** Read [references/pr-template.md](./references/pr-template.md) and draft the PR summary with Risk & Rollback Plan.
5. **Lessons Learned (Skill Evolution Loop):**
   - Review findings from `pr-reviewer` and `qa-guardian`. If a defect or anti-pattern has high recurrence risk, propose adding 1 concise `DO / DON'T` rule to `references/coding-standards.md` of `dotnet-safe-refactor` (backend) or `react-safe-refactor` (frontend); if the rule applies across both repos, propose adding it to the matching global skill inside `eco-dev` (`EcoWebPage/tooling/antigravity/eco-dev/skills/` and sync to `~/.gemini/config/plugins/eco-dev/skills/`).
   - **Approval Gate:** Apply skill edits ONLY after explicit user approval, and list every approved skill update in the `Lessons Learned / Skill Updates` section of the PR summary.
