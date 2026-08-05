# Workspace Layout

> **Purpose:** Define screen regions, desktop behavior, empty/loading/error states, and visual ownership.  
> **Read when:** Building or reviewing the workspace shell.  
> **Related:** [INTERACTIONS.md](INTERACTIONS.md), [ACCESSIBILITY.md](ACCESSIBILITY.md), [../architecture/FRONTEND.md](../architecture/FRONTEND.md)  
> **Do not auto-load:** Backend details and full screenshot archive unless visual work needs it.

## Desktop-first shell

Minimum authoring target: approximately 1280×720. At narrower widths, Model Explorer and Properties become overlay drawers; the crosstab stays primary. Phones are view-only post-MVP territory, not an authoring target.

| Region | Purpose |
|---|---|
| Product bar | Product identity, selected model, analysis title, dirty indicator, user menu |
| Menu bar | File, Edit, View, Settings, Run, Help |
| Command toolbar | Save, undo/redo, run/cancel, swap, suppression, sort/totals, export, panes |
| Model Explorer | Search and browse semantic objects |
| Axis shelves | Rows, Columns, Context Filters, Measures |
| Crosstab viewport | Main hierarchical result surface |
| Properties pane | Context settings for workspace/axis/filter/measure/cell |
| Status bar | Query state, elapsed time, counts, model, cache, correlation ID |

Use original organization branding. The legacy yellow/gray chrome is not retained.

## Empty state

1. After model selection show metadata and empty shelves.
2. Grid instruction: “Add at least one measure and one row or column field.”
3. When valid state first exists, auto-run (debounced ~300ms after each change) unless the toolbar's "Auto-run" checkbox is unchecked, in which case only the explicit Run Query button executes the query. The checkbox is client-side UI state only, not part of AnalysisDefinition.

## Loading and refresh

- Keep the last successful grid visible.
- Add a restrained refreshing overlay and live announcement.
- Run/cancel status is visible in toolbar/status bar.
- Long-running warning may suggest adding a filter.

## Error/stale state

- Retain the previous result and mark it stale.
- Show an actionable message and correlation ID.
- Do not expose hidden model names, raw DAX, secret connection information, or sensitive filters to unauthorized users.

## Pane behavior

The shelves panel (Rows/Columns/Context Filters/Measures) and the Properties pane each have an independent Hide/Show toggle, freeing their space to the crosstab grid when hidden. Model Explorer, resizable/collapsible panes generally, and persisting pane visibility/sizes as a user preference remain future work; none of this is part of the saved analytical definition.

Only the crosstab grid's own body scrolls (docs/architecture/FRONTEND.md "Crosstab" sticky headers); the product bar, toolbar, shelves, and Properties pane stay fixed regardless of row/column count.
