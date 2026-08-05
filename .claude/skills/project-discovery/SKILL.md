---
name: project-discovery
description: Inspect a repository and task with minimal context before any edit; use for unfamiliar, ambiguous, medium, or large work.
allowed-tools: Read Grep Glob Bash
---
# Project Discovery

> **Purpose:** Find the smallest reliable set of facts needed to plan a task.  
> **Read when:** Before changing unfamiliar code or when scope, commands, ownership, or risk is unclear.  
> **Related:** [../../../docs/INDEX.md](../../../docs/INDEX.md), [../../../docs/STATE.md](../../../docs/STATE.md), [../../../.vibe/context-budget.yaml](../../../.vibe/context-budget.yaml)  
> **Do not auto-load:** Reference DOCX, all screenshots, full history, and unrelated modules.


## Inputs

Task text or ID, repository root, and current Git state.

## Context minimum

Read the router, index, state, task file, nearest code/tests, and one mapped domain document. Search before opening more files.

## Steps

1. Inspect branch, status, staged/unstaged diff, and untracked files.
2. Resolve the task objective, acceptance criteria, and exclusions.
3. Locate implementation entry points, tests, contracts, and configuration.
4. Detect project commands from manifests/CI; do not infer missing commands.
5. Classify size and risk using `.vibe` policies.
6. Record unknowns, assumptions, and any required approval.
7. Stop when the implementation boundary is clear.

## Done when

The output names affected modules, acceptance criteria, risks, minimal files read, commands known, and blockers.

## Forbidden

Editing code, reading secrets, broad recursive reading without a hypothesis, or presenting guesses as repository facts.

## Output

```text
Objective:
Acceptance:
Risk / context budget:
Git state:
Affected modules:
Files read:
Known commands:
Unknowns / approvals:
Recommended next step:
```

## May update

The active task's Context, Risks, and Probable Files sections only.
