---
description: Inspect the repository and define task scope without changing code
argument-hint: "[task-id or request]"
disable-model-invocation: true
---
# Discover

> **Purpose:** Produce a small, evidence-based discovery note and risk classification.  
> **Read when:** Before unfamiliar, medium, large, or ambiguous work.  
> **Related:** [../agents/orchestrator.md](../agents/orchestrator.md), [../skills/project-discovery/SKILL.md](../skills/project-discovery/SKILL.md), [../../docs/INDEX.md](../../docs/INDEX.md)  
> **Do not auto-load:** Unrelated architecture, task archive, or source DOCX.


Use the `orchestrator` with the `project-discovery` skill for: `$ARGUMENTS`.

Required output:
- task interpretation and assumptions;
- risk level and context budget;
- Git status and existing user changes;
- affected modules and contracts;
- files read;
- unknowns and blockers;
- recommended next command.

Do not edit application code or commit.
