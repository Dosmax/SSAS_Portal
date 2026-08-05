---
name: code-review
description: Perform a focused findings-first review against requirements, architecture, security invariants, and tests.
allowed-tools: Read Grep Glob Bash
---
# Code Review

> **Purpose:** Find material defects and regressions in the current change.  
> **Read when:** After implementation and validation.  
> **Related:** [../../../docs/DEVELOPMENT.md](../../../docs/DEVELOPMENT.md), [../../../docs/project/MVP_ACCEPTANCE.md](../../../docs/project/MVP_ACCEPTANCE.md), [../../../docs/architecture/SYSTEM_OVERVIEW.md](../../../docs/architecture/SYSTEM_OVERVIEW.md)  
> **Do not auto-load:** Unchanged repository and historical docs.


## Inputs

Task, diff, validation report, and relevant contracts.

## Context minimum

Diff first; then affected files/tests and only documents needed to confirm intent.

## Steps

1. Confirm scope and acceptance.
2. Trace happy path and failure/edge paths.
3. Check state ownership, API compatibility, cancellation, concurrency, limits, and error handling.
4. Apply SSAS/DAX/security invariants when relevant.
5. Assess test strength and missing cases.
6. Report findings by severity with location and correction direction.
7. List residual risk if no blockers exist.

## Done when

All findings are evidence-based, actionable, and scoped to the change.

## Forbidden

Editing, style noise, unrelated refactor demands, or unsupported requirements.

## Output

Findings first, then assumptions, test gaps, and residual risk.

## May update

None.
