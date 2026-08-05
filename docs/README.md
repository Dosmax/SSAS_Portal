# Documentation System

> **Purpose:** Explain how documentation is organized, loaded, maintained, and archived.  
> **Read when:** Onboarding, documentation changes, or when a document cannot be located.  
> **Related:** [INDEX.md](INDEX.md), [STATE.md](STATE.md), [tasks/README.md](tasks/README.md), [DECISION_LOG.md](DECISION_LOG.md)  
> **Do not auto-load:** All domain documents and historical records.


## Information classes

- **Current:** `STATE.md`, `tasks/CURRENT.md`. Small and frequently updated.
- **Contract:** `project/`, `architecture/`, `ux/`, `testing/`, `operations/`. Read only by affected domain.
- **Policy:** `DEVELOPMENT.md`, `TESTING.md`, `SECURITY.md`, `GIT_WORKFLOW.md`.
- **Historical:** `CHANGELOG.md`, `DECISION_LOG.md`, `decisions/`, `tasks/archive/`.
- **Reference:** `reference/` and `assets/reference/`. Never part of normal startup context.

## Maintenance rules

1. Put a fact in one authoritative file and link to it elsewhere.
2. Keep `STATE.md` under roughly two screens.
3. Use numbered, compact entries in `DECISION_LOG.md`; create an ADR only when rationale and consequences need detail.
4. Move completed task detail to `tasks/archive/`; leave only a one-line index in `COMPLETED.md`.
5. Every new document must be added to `INDEX.md` with a read trigger.
6. Run `python scripts/audit-vibe-kit.py` after changes.
