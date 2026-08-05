---
description: Update only documentation affected by the current change
argument-hint: "[task-id or change summary]"
disable-model-invocation: true
---
# Document

> **Purpose:** Synchronize current state, tasks, decisions, and affected domain documentation.  
> **Read when:** After behavior or architecture changes.  
> **Related:** [../agents/documentation-agent.md](../agents/documentation-agent.md), [../skills/documentation-update/SKILL.md](../skills/documentation-update/SKILL.md), [../../docs/INDEX.md](../../docs/INDEX.md)  
> **Do not auto-load:** Historical documents that are unaffected by the change.


For `$ARGUMENTS`:

- update the active task result;
- update `STATE.md` only when current project state changed;
- add a short decision entry or ADR only for durable decisions;
- update affected contracts and acceptance mappings;
- update `INDEX.md` only for document map changes;
- run `python scripts/audit-vibe-kit.py`.

Do not rewrite unrelated documentation.
