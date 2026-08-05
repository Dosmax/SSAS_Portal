---
name: code-implementation
description: Implement a scoped change with small edits, project invariants, tests, and honest validation.
allowed-tools: Read Grep Glob Edit Write Bash
---
# Code Implementation

> **Purpose:** Make the smallest correct code change that satisfies approved acceptance criteria.  
> **Read when:** During feature, fix, or refactor implementation.  
> **Related:** [../../../docs/DEVELOPMENT.md](../../../docs/DEVELOPMENT.md), [../../../docs/STATE.md](../../../docs/STATE.md), [../../../.vibe/commands.yaml](../../../.vibe/commands.yaml)  
> **Do not auto-load:** Unrelated documentation, source DOCX, and task archive.


## Inputs

Approved plan, task acceptance criteria, risk level, affected files, and relevant contract.

## Context minimum

Nearest implementation files and tests, development conventions, and the single most relevant domain document.

## Steps

1. Protect pre-existing user changes and avoid whole-file rewrites.
2. Add behavior in the owning layer; do not duplicate SSAS/model business logic.
3. Preserve public contracts unless the task explicitly changes them.
4. Use typed models and centralized validation/serialization.
5. Add or update tests with the implementation.
6. Run targeted commands after each coherent edit.
7. Inspect the final diff for scope and generated noise.

## SSAS project checks

- Semantic IDs are authorized before DAX compilation.
- No raw DAX comes from browser/user text.
- Metadata/data share effective identity.
- Totals are server-evaluated.
- Cancellation and configured limits are propagated.
- Browser state separates analysis definition from results.

## Done when

Acceptance is met, tests exist, targeted validation is green or accurately blocked, and the diff is narrow.

## Forbidden

Disabling safety/type/test checks, secret access, production actions, dependency churn, or opportunistic refactors.

## Output

Implementation summary, changed files, tests, commands, limitations, and documentation impact.

## May update

Affected code/tests and active task result.
