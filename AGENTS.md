# Agent Router

> **Purpose:** Provide tool-independent startup instructions for any coding agent.  
> **Read when:** At the start of every agent session when the tool does not natively use `.claude/CLAUDE.md`.  
> **Related:** [docs/INDEX.md](docs/INDEX.md), [docs/STATE.md](docs/STATE.md), [.vibe/context-budget.yaml](.vibe/context-budget.yaml), [.vibe/risk-policy.yaml](.vibe/risk-policy.yaml)  
> **Do not auto-load:** All domain documents, the source DOCX, archived tasks, and changelog history.


1. Read `docs/INDEX.md` and `docs/STATE.md`.
2. Classify the task using `.vibe/risk-policy.yaml`.
3. Respect `.vibe/context-budget.yaml`.
4. Load only documents mapped to the affected domain.
5. Inspect existing code and Git state before editing.
6. Plan briefly; implement narrowly; add or update tests.
7. Run configured commands from `.vibe/commands.yaml`.
8. Review the diff for correctness, security, scope, and accidental files.
9. Update only affected documentation and current task state.
10. Commit only after mandatory validations pass and only when the user requested a commit or invoked the full-cycle workflow.

Critical prohibitions and Git rules live in `docs/SECURITY.md` and `docs/GIT_WORKFLOW.md`. Do not duplicate or override them here.
