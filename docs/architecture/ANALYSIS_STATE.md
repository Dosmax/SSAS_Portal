# Analysis State and Command Model

> **Purpose:** Define the versioned semantic state shared by browser, API, persistence, undo/redo, and adapters.  
> **Read when:** Workspace-state, persistence, command, filter, drill, sort, or migration changes.  
> **Related:** [API_CONTRACTS.md](API_CONTRACTS.md), [FRONTEND.md](FRONTEND.md), [DAX_COMPILER.md](DAX_COMPILER.md)  
> **Do not auto-load:** Rendered result details and historical task state.

## Canonical principles

- Store semantic object IDs and behavior, not DAX or result rows.
- Version the schema.
- Keep engine-neutral concepts independent of Tabular/MDX syntax.
- Use stable typed values with explicit data type/culture semantics.
- Separate canonical state from transient selection, panes, dialogs, requests, and results.

## Illustrative definition

```json
{
  "schemaVersion": 1,
  "modelId": "compensation-tabular",
  "adapter": "ssas-tabular-dax",
  "rows": [
    { "objectId": "level::dim-responsibility::by-region::region-level", "insertion": "without-details" }
  ],
  "columns": [
    { "objectId": "column::dim-period::fiscal-period", "insertion": "without-details" }
  ],
  "measures": [
    { "objectId": "measure::sales::actual" },
    { "objectId": "measure::sales::budget" }
  ],
  "filters": [
    {
      "objectId": "column::dim-period::fiscal-year",
      "mode": "include",
      "values": [{ "type": "string", "key": "2025/26", "caption": "2025/26" }]
    }
  ],
  "sorts": [
    { "target": "rows", "by": "measure::sales::actual", "direction": "desc" }
  ],
  "topBottom": null,
  "totals": { "rows": true, "columns": true, "subtotals": true },
  "suppression": { "blankRows": true, "blankColumns": true, "zeroRows": false, "zeroColumns": false },
  "visibleLimit": { "rows": 50, "columns": 50 },
  "formatOverrides": {}
}
```

## Object ID schemes

SSAS Tabular objects are referenced via typed, 3- or 4-segment IDs:

- **Column:** `column::TableName::ColumnName` (3 segments). Resolves to a physical column in the model.
- **Measure:** `measure::TableName::MeasureName` (3 segments). Resolves to a model-defined aggregation/expression.
- **Level:** `level::TableName::HierarchyName::LevelName` (4 segments). Resolves to its underlying Column (TASK-0017). A Tabular hierarchy level always has exactly one underlying column; after resolution in `AnalysisValidator.BuildAuthorizedObjects`, downstream code treats a Level as a Column (`AnalysisObjectKind.Column`), with no separate enum value or special handling in the DAX compiler.

All IDs are scoped to the selected model and checked against the caller's effective authorized metadata snapshot (via SSAS security rowsets filtered by the connecting identity).

## Commands

Every semantic gesture is an explicit command with enough data to invert:

`AddAxisItem`, `MoveAxisItem`, `ReorderAxisItem`, `ReplaceAxisItem`, `RemoveAxisItem`, `ApplyFilter`, `ClearFilter`, `ChangeSort`, `ClearSort`, `SetTopBottom`, `ClearTopBottom`, `DrillDown`, `DrillUp`, `SetDrillCollapse`, `ToggleTotals`, `ToggleSuppression`, `ChangeFormat`, `SwapAxes`, `ResetWorkspace`.

Undo/redo stores commands or before/after semantic snapshots; query results are excluded. MVP target: at least 20 actions.

`SetDrillCollapse` replaces one axis's entire collapsed-key set in a single command. It
backs the level-wise controls above the crosstab (Collapse all / one level out / one level
in / Expand all), which would otherwise dispatch one `DrillDown` per member of the target
level -- hundreds of commands, and hundreds of history entries, for a deep hierarchy. Its
keys are authored from the current result by `features/crosstab/drillLevels.ts`, exactly
like the per-member keys `DrillDown` carries, so it introduces no new kind of value into
the state. It shares `DrillDown`/`DrillUp`'s client-only nature described next.

`DrillDown`/`DrillUp` (TASK-0013) are the one exception to "shared by browser, API,
persistence, undo/redo": collapsing a parent member down to its own subtotal row is a
purely client-side rendering decision over an already-authorized result set (SSAS already
returns full subtotal-level data whenever `totals.subtotals` is on), so this state never
changes the compiled DAX and is not part of the server's `AnalysisDefinition`/`QueryPlan`
contracts. It still lives in the same canonical, undo/redo-tracked definition object
(`drill: { collapsedRowKeys, collapsedColumnKeys }`) rather than transient UI state,
because it must be reversible and must survive undo/redo like any other axis gesture.

Opening a saved analysis (TASK-0014, `GET /analyses/{id}`) is NOT one of the commands
above: it replaces the whole present definition via a separate `historyStore.ts` `load`
action, with a fresh, empty undo/redo history, since loading a previously saved analysis
is not itself an undoable user gesture over the previous workspace state -- it starts a
new one. See `docs/tasks/TASK-0014-save-open-rename-duplicate-delete-with-etag.md`
"Design decisions".

## Validation rules

- Same physical column cannot appear twice on one axis in MVP. Duplicate detection
  compares resolved `(TableName, MemberName)` tuples, not raw object IDs (TASK-0017):
  a `column::Table::Column` and a `level::Table::Hierarchy::Level` that resolve to the
  same underlying column are both detected as duplicates, preventing a silent collapse
  of two `QueryPlanColumn` entries onto one reader-name ordinal.
- Measures belong to Measures shelf in MVP.
- Object IDs must belong to the selected model and effective metadata snapshot.
- Removing a hierarchy level removes dependent drill state. Toggling `totals.subtotals`
  clears both axes' drill state, and toggling `totals.rows`/`totals.columns` clears that
  axis's own drill state, since a collapsed key's “expand” affordance depends on the
  subtotal row/column it was collapsed from still being present in the query result.
- “All” filter is absence of a filter, not enumeration of all members.
- Unknown schema versions fail safely or migrate explicitly.
