---
description: Plan and implement a scoped change with tests
argument-hint: "[task-id or request]"
disable-model-invocation: true
---
# Develop

> **Purpose:** Implement a scoped task without automatically committing.  
> **Read when:** Feature, bug fix, refactor, or documentation work that is ready for implementation.  
> **Related:** [../agents/orchestrator.md](../agents/orchestrator.md), [../agents/developer.md](../agents/developer.md), [../skills/code-implementation/SKILL.md](../skills/code-implementation/SKILL.md)  
> **Do not auto-load:** Unrelated domains, reference DOCX, and archived tasks.


For `$ARGUMENTS`:

1. Have the orchestrator classify risk and select minimal context.
2. Create or update the task plan.
3. Delegate implementation to the developer.
4. Add or update tests.
5. Run targeted validation from `.vibe/commands.yaml`.
6. Review the diff and report documentation impact.

Do not commit, push, or perform destructive actions.
