---
description: Review the current diff for correctness, regressions, architecture, and security
argument-hint: "[task-id or review focus]"
disable-model-invocation: true
---
# Review

> **Purpose:** Perform a findings-first review of the current change.  
> **Read when:** After implementation and validation, before documentation finalization or commit.  
> **Related:** [../agents/code-reviewer.md](../agents/code-reviewer.md), [../skills/code-review/SKILL.md](../skills/code-review/SKILL.md), [../../docs/project/MVP_ACCEPTANCE.md](../../docs/project/MVP_ACCEPTANCE.md)  
> **Do not auto-load:** Unchanged modules and historical documents unless needed to resolve intent.


Review `$ARGUMENTS`.

Report findings ordered by severity with file and line references. Verify:
- requirement and acceptance coverage;
- bugs, regressions, error handling, concurrency, cancellation, and limits;
- SSAS security and DAX safety where applicable;
- test adequacy;
- unrelated edits or generated files.

If no findings exist, state residual risks and untested areas.
