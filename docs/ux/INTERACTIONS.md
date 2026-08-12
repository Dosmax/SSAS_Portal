# Workspace Interactions

> **Purpose:** Define Model Explorer, shelves, filters, crosstab, menus, settings, and command behavior.  
> **Read when:** Implementing or testing user interactions.  
> **Related:** [WORKSPACE.md](WORKSPACE.md), [ACCESSIBILITY.md](ACCESSIBILITY.md), [../architecture/ANALYSIS_STATE.md](../architecture/ANALYSIS_STATE.md)  
> **Do not auto-load:** Backend connection/execution internals.

## Model Explorer

- Hierarchy: connection/model → display folder/table → hierarchy/column/measure.
  Implementation (TASK-0017): Table > Hierarchy > Level tree is now displayed; each Level
  resolves to its underlying Column for member browsing and insertion (single-level insert
  only, no "multi-level insert with details" hierarchy-path yet). A Level inserts as a
  single field exactly like a Column, into Rows/Columns/Context Filters.
- Preserve captions, folders, descriptions, types, formats, and hierarchy relationships.
  Hierarchies and levels are now preserved (TASK-0017). Display folders, descriptions, and
  synonyms remain unimplemented.
- Search caption, description, table, folder, and available synonyms. A kind filter
  (All / Columns / Measures / Hierarchies) narrows the tree to one kind and composes with
  the search box rather than overriding it; tables left with nothing to show are dropped
  instead of rendered as empty nodes.
- Object kind is shown as a background tint behind the field name (teal for measures, amber
  for levels; columns, the default majority, stay plain), and each table carries a folder
  icon tinted teal when it contributes measures and amber when it is a pure dimension.
  Color is never the only carrier: every row's aria-label still names its kind.
- A column (not a measure) can expand to browse its member values, reusing the same
  bounded/lazy/paged POST /members/search path the Context Filters member picker uses
  (never an unbounded full enumeration). A Level can also expand to browse its member
  values via the same path, using the level's underlying column's object ID (TASK-0017).
  Only one column/level's member list is expanded/fetched at a time, to bound concurrent
  member-search load from tree browsing alone. Selecting a member (double-click, Enter, or
  dragging the member row onto the Context Filters shelf) adds the column/level to Context
  Filters (if not already present) with that value included, appending to any values
  already selected rather than replacing them. A member dropped on any other shelf
  (Rows/Columns/Measures) is an invalid drop, since a member only ever inserts as a filter
  value.
- Eligible objects support drag, double-click default insertion, context insertion, and information.
- Multi-selection: Ctrl/Cmd+click toggles a row, Shift+click selects the contiguous range
  from the anchor, and a plain click collapses back to one row. Keyboard equivalents are
  Space (toggle), Shift+Arrow (extend range), Escape (clear). Selection is homogeneous by
  family — semantic objects (column/measure/level) and member values are never selected
  together, because their drop rules differ; picking the other family starts a new
  selection. Rows that leave the tree (collapsed table, changed search) leave the
  selection with them. A selection action bar states the count and carries the
  pointer-free equivalent of dropping it on a shelf; dragging any selected row carries the
  whole selection. Whatever the gesture, the batch is ONE undoable step, and per-object
  validation still runs individually — anything rejected (duplicate field, wrong axis for
  the kind) is skipped and reported as a count, never failing the rest.
- Default: measure → Measures; column/level/hierarchy → Rows.
- OLS-hidden objects are absent, including hidden hierarchies/levels and levels under hidden
  tables (TASK-0017).

## Result limits

- A result that hit a configured limit (`MaxVisibleAxisItems`, `MaxRenderedCells`,
  `MaxSourceRows`) is never presented as if it were complete. Two layers say so: a
  persistent amber banner above the grid listing the server's own warnings, and a modal
  naming how many rows are shown plus how to narrow the result.
- The modal fires only on the transition from a complete result to a truncated one. With
  auto-run enabled every shelf change re-runs the query, so popping it on each
  still-truncated result would make the workspace unusable; the banner carries the
  persistent state. Narrowing to a complete result and widening again notifies afresh.
- The modal states that totals remain correct. They are evaluated by SSAS over the full
  result before truncation, so they are never the sum of the visible rows.

## Axis shelves

- Chips show caption, object icon/type, sort state, and remove action.
- Order is outermost to innermost.
- Move between Rows/Columns; reorder within shelf.
- Modifier or accessible “Replace with…” action replaces a selected chip.
- Same physical column cannot appear twice on one axis in MVP, including a Column and a
  Level that resolve to the same underlying column (TASK-0017).
- “Insert with details” (multi-level hierarchy insertion) is a forward-looking `InsertionMode`
  concept documented in `ANALYSIS_STATE.md` but not implemented; it remains dead code. A Level
  inserts as a single field exactly like a Column (TASK-0017).
- Invalid drops show reason and never silently mutate state.

## Context filters

- Chips summarize `Field: value` or `Field: N selected`.
- Single/multi-select; include/exclude; search/page/lazy load.
- “All” means no DAX filter.
- Selection persists while paging/searching and when axes swap.
- Cascading search is post-MVP unless an explicit inexpensive hierarchy supports it.

## Crosstab

- Sticky hierarchical row and column headers.
- Expand/collapse and context-menu drill.
- Typed raw value plus display value; blank/error/unavailable are distinct.
- Grand totals/subtotals are server results.
- Selection may target cell, row header, column header, or range for copy/context actions; no spreadsheet editing.
- Virtualize large results.
- Sorting, overall Top/Bottom N, visible-item limits, swap axes, totals, blank/zero suppression, and formatting are reversible commands.
- Row-header and measure/data columns are resizable via a drag handle on the header cell's right edge, or ArrowLeft/ArrowRight while the handle is focused (keyboard equivalent, ARIA `separator` pattern). Column widths are client-side rendering state only, reset per grid instance -- not part of AnalysisDefinition/the server contract, same as drill (expand/collapse) state.

## Menus

- **File:** New, Open, Save, Save As, Rename, Duplicate, Delete, Export.
- **Edit:** Undo, Redo, Delete/Remove, Hide/Exclude where supported, Search selected item, Information.
- **View:** Crosstab; deferred chart modes shown disabled only when useful; pane toggles; swap.
- **Settings:** suppression, visible items, data format, totals/subtotals, insertion default, Get Data Later.
- **Run:** Run (explicit button added TASK-0017, wired to `useAnalysisQuery.runNow()`, disabled when analysis is not queryable), Cancel, CSV/XLSX export; PDF deferred unless service exists.
- **Help:** Getting Started, shortcuts, model information, About.

Every menu command has a toolbar or contextual equivalent where frequent.
