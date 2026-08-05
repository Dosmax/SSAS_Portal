---
name: documentation-update
description: Update only affected indexed documentation, current state, tasks, decisions, and changelog without duplication.
allowed-tools: Read Grep Glob Edit Write Bash
---
# Documentation Update

> **Purpose:** Synchronize documentation with actual implemented behavior while keeping context small.  
> **Read when:** After behavior, architecture, command, or workflow changes.  
> **Related:** [../../../docs/INDEX.md](../../../docs/INDEX.md), [../../../docs/README.md](../../../docs/README.md), [../../../docs/tasks/README.md](../../../docs/tasks/README.md)  
> **Do not auto-load:** Source DOCX, screenshots, full changelog, and archive unless needed.


## Inputs

Final implementation summary, diff, review findings, validation evidence, and task state.

## Context minimum

Index, active task, and affected documents named by the implementation/review.

## Steps

1. Update active task result and validation.
2. Update `STATE.md` only for current facts.
3. Update affected contract/acceptance documents.
4. Add compact decision/ADR only for durable choices.
5. Add changelog entry only for meaningful user/operational change.
6. Update index only for map changes.
7. Archive completed task detail and keep current lists short.
8. Run documentation audit.

## Done when

Docs are accurate, linked, non-duplicative, and distinguish current, historical, and planned state.

## Forbidden

Mass rewrites, speculative completion, copying large source passages, or concealing failed checks.

## Output

Updated docs, state/decision/task transitions, audit result, and intentionally unchanged docs.

## May update

`docs/**`, `.vibe/**`, and agent/skill files affected by workflow changes.
