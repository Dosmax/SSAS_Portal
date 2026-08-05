---
name: frontend-workspace
description: Implement the React workspace, model explorer, shelves, filters, crosstab, query lifecycle, and accessibility behavior.
paths:
  - "**/*.{ts,tsx}"
allowed-tools: Read Grep Glob Edit Write Bash
---
# Frontend Workspace

> **Purpose:** Apply the MVP workspace interaction contract to React/TypeScript changes.  
> **Read when:** Model Explorer, Rows/Columns/Filters/Measures, crosstab, properties, menus, state, or accessibility work.  
> **Related:** [../../../docs/architecture/FRONTEND.md](../../../docs/architecture/FRONTEND.md), [../../../docs/ux/WORKSPACE.md](../../../docs/ux/WORKSPACE.md), [../../../docs/ux/INTERACTIONS.md](../../../docs/ux/INTERACTIONS.md)  
> **Do not auto-load:** Backend internals and reference images unless visual behavior is being implemented.


## Inputs

Task, UX acceptance, existing component/state structure, and API contracts.

## Context minimum

Frontend architecture, the affected UX document, nearest components/hooks/tests, and accessibility rules.

## Steps

1. Keep canonical analysis state independent from result and transient UI state.
2. Represent user gestures as commands suitable for undo/redo.
3. Preserve the previous successful result during refresh and errors; reject stale responses by state revision.
4. Provide keyboard equivalents for drag/drop, menus, drill, reorder, and remove.
5. Virtualize metadata/member lists and the crosstab body where cardinality requires.
6. Use semantic object captions and accessible labels; never expose hidden metadata or connection secrets.
7. Test empty, loading, stale, error, keyboard, and large-result behavior.

## Done when

The interaction works by pointer and keyboard, state transitions are deterministic, and tests cover success/failure/stale behavior.

## Forbidden

Generic spreadsheet editing, client-generated DAX, silent invalid drops, clearing results during refresh, or pixel-for-pixel IBM cloning.

## Output

Components/state changed, interaction behavior, accessibility evidence, tests, and visual limitations.

## May update

Frontend code/tests and affected UX documentation when delegated.
