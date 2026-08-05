# Testing and Validation Policy

> **Purpose:** Define test layers, required evidence, command configuration, and commit gates.  
> **Read when:** Planning tests, validating changes, or deciding commit readiness.  
> **Related:** [testing/TEST_MATRIX.md](testing/TEST_MATRIX.md), [testing/SECURITY_TESTS.md](testing/SECURITY_TESTS.md), [../.vibe/commands.yaml](../.vibe/commands.yaml)  
> **Do not auto-load:** Product history and unrelated architecture.


## Command authority

`.vibe/commands.yaml` is the only canonical command list for agents. Empty values mean **not configured**. Detect suggestions with `scripts/detect-project-commands.py`, then verify before copying them.

## Test layers

| Layer | Primary purpose |
|---|---|
| Domain/unit | Analysis validation, command/undo, typed filters, quoting, serialization, totals flags, suppression |
| DAX golden | Deterministic output for axes, filters, measures, totals, sort, Top N, blanks, special characters |
| SSAS integration | Execute against controlled Tabular models and compare typed values/formats/totals |
| Security integration | RLS/OLS differences and cache isolation across identities |
| API integration | Problem Details, cancellation, ETag, limits, ownership, export authorization |
| Frontend component | Shelves, keyboard insertion, state revisions, stale result, formatting |
| End-to-end | Login → model → build → filter → drill → save → reopen → export |
| Accessibility | Automated axe plus manual keyboard/screen-reader checks |
| Performance/resilience | Cardinality, transformation memory, timeout, cancellation, outages |

## Risk-based minimums

- **Low:** targeted test or documentation audit plus diff review.
- **Medium:** unit/component tests, lint, type check, build, affected integration tests.
- **High:** medium checks plus security, negative, integration, dependency, and resilience checks.

## Required commit gate

Commands named under `required_for_commit` must pass when configured. A missing command is not a pass. A failing required command blocks commit unless the user explicitly authorizes a documented exception.

## Reporting

For each command report: exact command, working directory, exit status, duration if available, concise evidence, and one of `passed`, `failed`, `skipped`, `unavailable`, or `not configured`.
