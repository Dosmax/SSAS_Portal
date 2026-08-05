---
description: Run configured validation and report exact results
argument-hint: "[scope or task-id]"
disable-model-invocation: true
---
# Validate

> **Purpose:** Execute only verified project validation commands and report failures accurately.  
> **Read when:** After code changes or before review/commit.  
> **Related:** [../agents/test-engineer.md](../agents/test-engineer.md), [../skills/code-validation/SKILL.md](../skills/code-validation/SKILL.md), [../../.vibe/commands.yaml](../../.vibe/commands.yaml)  
> **Do not auto-load:** Product reference material unless a failed assertion requires it.


Use the `test-engineer` for `$ARGUMENTS`.

- Read `.vibe/commands.yaml`.
- Run relevant non-empty commands.
- Never invent a missing command.
- Distinguish passed, failed, skipped, unavailable, and not configured.
- Include command, working directory, duration if available, and concise error evidence.
- Do not edit code unless the user explicitly asks for fixes.
