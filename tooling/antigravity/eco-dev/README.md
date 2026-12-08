# `eco-dev` — Shared Antigravity Plugin for ECO Ecosystem

Git-tracked master bundle for ECO's shared Antigravity subagents and cross-repo skills:
- **Agents (`agents/`):** `architect`, `implementer`, `qa-guardian`, `pr-reviewer`
- **Skills (`skills/`):** `adr-writer`, `api-contract-sync`, `pr-changelog-sync`

## Syncing Updates to Local Antigravity Config
Whenever you update files inside `tooling/antigravity/eco-dev/` (e.g., via `pr-changelog-sync` Lessons Learned), mirror this folder to your global Antigravity plugins directory:

```powershell
Copy-Item -Path "tooling\antigravity\eco-dev\*" -Destination "$env:USERPROFILE\.gemini\config\plugins\eco-dev\" -Recurse -Force
```
