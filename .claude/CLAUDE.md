# SSAS Web Analysis Studio Router

> **Purpose:** Route each request through the minimum safe discovery, implementation, validation, documentation, and Git workflow.  
> **Read when:** Automatically at Claude Code session start.  
> **Related:** [../docs/INDEX.md](../docs/INDEX.md), [../docs/STATE.md](../docs/STATE.md), [../.vibe/context-budget.yaml](../.vibe/context-budget.yaml), [../.vibe/risk-policy.yaml](../.vibe/risk-policy.yaml)  
> **Do not auto-load:** Reference DOCX, screenshots, archived tasks, changelog, or unrelated domain files.


Mission: build the original, accessible SSAS Tabular web analysis workspace defined by the project documents.

Startup:
1. Read `docs/INDEX.md`.
2. Read `docs/STATE.md`.
3. Classify risk and context budget.
4. Load only mapped documents and affected code.

Minimum workflow: inspect Git → understand → short plan → narrow edits → tests → configured validation → diff review → affected docs → commit only when requested or using `/full-cycle`.

Critical rules:
- Never accept arbitrary user DAX; compile from authorized semantic IDs.
- SSAS remains authoritative for RLS/OLS; never simulate security by trimming results.
- Never invent project commands. Empty commands are reported as pending.
- Never overwrite user changes, expose secrets, or run destructive/production actions without approval.
- Never push, create a PR, delete branches, force, amend, or reset history automatically.

Use the orchestrator for medium/large work. The orchestrator delegates implementation; it does not code except for trivial edits.
