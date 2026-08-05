---
paths:
  - "docs/**/*.md"
  - ".claude/**/*.md"
  - "AGENTS.md"
  - "README.md"
---
# Documentation Rules

> **Purpose:** Keep documentation indexed, current, non-duplicative, and context-efficient.  
> **Read when:** Editing documentation, agents, skills, commands, or task files.  
> **Related:** [../../docs/INDEX.md](../../docs/INDEX.md), [../../docs/README.md](../../docs/README.md), [../../docs/tasks/README.md](../../docs/tasks/README.md)  
> **Do not auto-load:** Reference DOCX or task archive unless specifically needed.


- Every document states purpose, read conditions, related files, and exclusions.
- Put current facts in `STATE.md`, historical changes in `CHANGELOG.md`, and durable decisions in `DECISION_LOG.md` or an ADR.
- Update `INDEX.md` only when a document is added, removed, renamed, or its read trigger changes.
- Prefer links over repeated rules.
- Run `python scripts/audit-vibe-kit.py` after documentation changes.
