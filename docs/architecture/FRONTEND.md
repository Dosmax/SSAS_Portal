# Frontend Architecture

> **Purpose:** Define React components, state ownership, request lifecycle, virtualization, and UI engineering constraints.  
> **Read when:** Frontend implementation or review.  
> **Related:** [../ux/WORKSPACE.md](../ux/WORKSPACE.md), [../ux/INTERACTIONS.md](../ux/INTERACTIONS.md), [ANALYSIS_STATE.md](ANALYSIS_STATE.md)  
> **Do not auto-load:** Backend internals and deployment.

## Component tree

```text
AppShell
├─ ProductBar / MenuBar / CommandToolbar
├─ ModelExplorerPane
├─ Workspace
│  ├─ AxisShelves
│  │  ├─ RowsShelf
│  │  ├─ ColumnsShelf
│  │  ├─ ContextFiltersShelf
│  │  └─ MeasuresShelf
│  ├─ CrosstabViewport
│  └─ QueryOverlay / EmptyState / ErrorBanner
├─ PropertiesPane
├─ StatusBar
└─ Dialogs
   ├─ MemberPicker
   ├─ SaveAnalysis
   ├─ Export
   └─ QueryDetails
```

## State slices

- `analysisDefinition`: canonical versioned semantic state.
- `commandHistory`: undo/redo, minimum 20 actions.
- `query`: submitted revision, active request, last successful result, stale flag, status, error.
- `metadata`: authorized model tree and cache state.
- `memberPicker`: transient search/page/selection.
- `persistence`: saved analysis ID/title/ETag/dirty state.
- `ui`: panes, selection, dialogs, focus restoration, user preferences.

Do not mix remote results into undo/redo state.

## Query lifecycle

1. Semantic command increments `stateRevision`.
2. Auto-run debounces roughly 250–500 ms after the final gesture; explicit Run is immediate.
3. Cancel prior request when feasible and submit new revision.
4. Keep last successful crosstab with a refreshing overlay.
5. Accept only matching revision.
6. On error retain stale result and show actionable message plus correlation ID.

## Crosstab

A flat editable grid is insufficient. Use synchronized virtualized regions for row headers, column headers, and cells; support hierarchical indentation/merged headers, total flags, measures, sticky headers, and typed/display values.

## Accessibility

All drag actions have menu/button/keyboard alternatives. Restore focus after dialogs. Use live announcements for query status/results. See [../ux/ACCESSIBILITY.md](../ux/ACCESSIBILITY.md).
