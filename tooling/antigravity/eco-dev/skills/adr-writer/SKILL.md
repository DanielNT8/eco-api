---
name: adr-writer
description: >-
  Use when the user asks to decide, compare, or record a significant architectural choice
  (module boundaries, DB schema/engine, auth/cookie strategy, cloud hosting, AI stack, or major framework/SDK upgrade).
---

# Architecture Decision Record (ADR) Writer

Record durable architectural decisions so future sessions never re-litigate settled choices.

## Workflow
1. **Check Existing ADRs:** Inspect `docs/adr/` in the target workspace to get the next sequential `NNNN` ID and avoid duplicating settled topics.
2. **Load Template Conditionally:** Read [references/adr-template.md](./references/adr-template.md) before drafting a new ADR.
3. **Draft Concisely (< 160 lines):** Capture Context, Decision Drivers, Considered Options (honest pros/cons), Chosen Decision (including explicit non-goals), and Consequences.
4. **Set Proposed Status:** Always save new or rewritten ADRs with `Status: Proposed` until the user explicitly reviews and accepts them.
5. **Cross-Link:** Save to `docs/adr/NNNN-kebab-case-title.md` and link from `docs/ARCHITECTURE.md`.
