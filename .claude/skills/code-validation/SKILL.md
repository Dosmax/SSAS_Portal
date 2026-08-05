---
name: code-validation
description: Run verified lint, format, type, test, build, security, dependency, and documentation commands with exact status.
allowed-tools: Read Grep Glob Bash
---
# Code Validation

> **Purpose:** Execute configured checks reproducibly and report exact evidence.  
> **Read when:** After edits and before review or commit.  
> **Related:** [../../../.vibe/commands.yaml](../../../.vibe/commands.yaml), [../../../docs/TESTING.md](../../../docs/TESTING.md), [../../../scripts/run-validation.py](../../../scripts/run-validation.py)  
> **Do not auto-load:** Product reference and unrelated source files.


## Inputs

Changed-file list, task risk, and `.vibe/commands.yaml`.

## Context minimum

Command config and testing policy. Open failing code/tests only to classify a failure.

## Steps

1. Determine required checks from risk and changed files.
2. Run only non-empty verified commands, preferably through `scripts/run-validation.py`.
3. Use targeted checks first; run full required checks before commit.
4. Capture exit code and concise output.
5. Classify each check: passed, failed, skipped, unavailable, or not configured.
6. Do not modify code unless a fix request is explicit.

## Done when

Every required commit gate has an auditable status.

## Forbidden

Invented commands/results, hiding warnings, changing code to bypass checks, or treating environment failure as product success.

## Output

A table with check, command, result, evidence, and required follow-up.

## May update

Validation section of active task and `.vibe/commands.yaml` only after command verification.
