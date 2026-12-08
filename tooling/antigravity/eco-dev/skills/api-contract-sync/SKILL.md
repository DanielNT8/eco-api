---
name: api-contract-sync
description: >-
  Use whenever an API endpoint, request/response DTO, HTTP status code, ProblemDetails error code,
  cookie/auth flow, or pagination envelope changes across eco-api, eco-web-client, or Unity (eco-game-client).
---

# Cross-Repo API Contract Sync (`eco-api` <-> `eco-web-client` & `eco-game-client`)

Keep `.NET 10` Built-in OpenAPI + `Scalar.AspNetCore` as the Single Source of Truth across Web and Unity clients.

## Workflow
1. **Audit Contract Delta:** Identify added/changed/removed routes (`/api/v1/...`), DTO fields, HTTP status codes, and `ProblemDetails` error codes (`AUTH_*`, `PAYMENT_*`, `GAME_*`).
2. **Preserve Client Compatibility:** Never break live Unity Game endpoints in-place; prefer additive DTO fields or versioned routes (`/api/v2/...`).
3. **Verify Auth & Transport Split:**
   - **Web (`eco-web-client`):** Calls `/api/*` via Cloudflare Pages Functions proxy (`HttpOnly; Secure; SameSite=Lax` refresh cookie, SSE `no-transform`).
   - **Unity (`eco-game-client`) & PayOS Webhook:** Call Google Cloud Run directly (explicit token payload for Unity; HMAC signature for PayOS).
4. **Sync Typed Clients:** Read [references/contract-checklist.md](./references/contract-checklist.md), regenerate `openapi-typescript` schema in `eco-web-client`, and update FE English-code -> localized UI error mapping.
5. **Verify End-to-End:** Confirm `eco-api` builds + OpenAPI JSON validates, and `eco-web-client` typecheck/lint/build pass.
