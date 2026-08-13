// Canonical semantic analysis state and command model.
// Contract: docs/architecture/ANALYSIS_STATE.md.
//
// Rules enforced here (see doc "Validation rules"):
// - Same object cannot appear twice on one axis in MVP.
// - Measures belong to the Measures shelf in MVP; every other eligible object belongs
//   to Rows/Columns/Filters.
// - Object IDs must belong to the selected model's current metadata snapshot (checked
//   by the caller via an ObjectAuthorization lookup; this module never talks to the
//   network).
// - Commands never touch query results; canonical state stores object IDs, not DAX or
//   result rows, and stays independent of transient UI/result state (docs/architecture/
//   FRONTEND.md "State slices").

export type AxisName = "rows" | "columns" | "filters" | "measures"

export const AXIS_NAMES: readonly AxisName[] = ["rows", "columns", "filters", "measures"]

export type InsertionMode = "without-details" | "with-details"

export interface AxisItem {
  readonly objectId: string
  readonly insertion: InsertionMode
}

export interface FilterValue {
  readonly type: string
  readonly key: string
  readonly caption: string
}

export interface FilterAxisItem {
  readonly objectId: string
  readonly mode: "include" | "exclude"
  readonly values: readonly FilterValue[]
}

// A row/column axis, per docs/architecture/ANALYSIS_STATE.md's sorts[] (sort.target /
// topBottom.target) -- also reused by drill state below.
export type SortableAxis = "rows" | "columns"

// Mirrors SsasStudio.Domain.Query.SortSpec (src/Domain/Query/AnalysisDefinition.cs).
// `by` MUST already be an object ID that appears elsewhere in this same
// AnalysisDefinition -- either a field already on `target`'s own axis (a label sort) or a
// measure already in `measures` (a measure sort). The server independently re-enforces
// this (AnalysisValidator.ResolveSorts never does a fresh authorized-metadata lookup for
// `by`); this module enforces the same rule client-side purely so the UI can never even
// construct an invalid command (docs/architecture/DAX_COMPILER.md "Sorting and
// Top/Bottom").
export interface SortSpec {
  readonly target: SortableAxis
  readonly by: string
  readonly direction: "asc" | "desc"
}

// Mirrors SsasStudio.Domain.Query.TopBottomSpec. MVP scope is a single, "overall"
// Top/Bottom N (docs/architecture/DAX_COMPILER.md "Sorting and Top/Bottom"): at most one
// active spec for the whole analysis, not per axis.
export interface TopBottomSpec {
  readonly target: SortableAxis
  readonly by: string
  readonly direction: "top" | "bottom"
  readonly count: number
}

// Expand/collapse ("drill") state for the crosstab's existing multi-field axis nesting.
// This is NOT part of the server's AnalysisDefinition/QueryPlan contracts: SSAS already
// returns full subtotal-level data whenever totals.subtotals is on (ROLLUPADDISSUBTOTAL,
// docs/architecture/DAX_COMPILER.md "Totals/subtotals"), so collapsing a parent member down
// to its own subtotal row is a client-only rendering decision over an already-authorized
// result -- it never changes the compiled DAX. It still lives here (not transient UI
// state) because docs/architecture/ANALYSIS_STATE.md lists DrillDown/DrillUp as canonical,
// undo/redo-tracked commands ("preserving context and undoability", AC-08). Each collapsed
// key is the joined leading-values prefix identifying one parent member (see
// features/crosstab/CrosstabGrid.tsx's collapseKeyFor/DRILL_KEY_SEPARATOR).
export interface DrillState {
  readonly collapsedRowKeys: readonly string[]
  readonly collapsedColumnKeys: readonly string[]
}

export interface AnalysisDefinition {
  readonly schemaVersion: 1
  readonly modelId: string | null
  readonly adapter: "ssas-tabular-dax"
  readonly rows: readonly AxisItem[]
  readonly columns: readonly AxisItem[]
  readonly measures: readonly AxisItem[]
  readonly filters: readonly FilterAxisItem[]
  readonly totals: { readonly rows: boolean; readonly columns: boolean; readonly subtotals: boolean }
  readonly suppression: {
    readonly blankRows: boolean
    readonly blankColumns: boolean
    readonly zeroRows: boolean
    readonly zeroColumns: boolean
  }
  // Additive (TASK-0013). At most one active sort per axis in this UI (the server's
  // AnalysisDefinition.Sorts contract itself supports an array up to QueryLimits.MaxSorts,
  // but the workspace only ever authors one sort per axis at a time via ChangeSort, which
  // replaces any prior sort for that target).
  readonly sorts: readonly SortSpec[]
  readonly topBottom: TopBottomSpec | null
  readonly drill: DrillState
}

// Drill state is client-only rendering/collapse state, deliberately not part of the
// server's AnalysisDefinition contract (src/Domain/Query/AnalysisDefinition.cs has no
// Drill field) -- see QueryResult.cs's doc comment on why. A saved-then-reopened
// definition's JSON therefore never contains `drill`; exported so historyStore.ts's
// "load" action can backfill it, rather than trusting a fetched definition to already
// have every client-only field a freshly-created one does.
export const EMPTY_DRILL: DrillState = { collapsedRowKeys: [], collapsedColumnKeys: [] }

export function createEmptyDefinition(modelId: string | null): AnalysisDefinition {
  return {
    schemaVersion: 1,
    modelId,
    adapter: "ssas-tabular-dax",
    rows: [],
    columns: [],
    measures: [],
    filters: [],
    totals: { rows: true, columns: true, subtotals: true },
    suppression: { blankRows: true, blankColumns: true, zeroRows: false, zeroColumns: false },
    sorts: [],
    topBottom: null,
    drill: EMPTY_DRILL,
  }
}

// Object kinds the explorer can surface. Kept here (not just in the explorer module)
// because axis eligibility is a canonical-state rule, not a presentation detail.
// "level" is client-only taxonomy (TASK-0017): the server has no matching
// AnalysisObjectKind -- AnalysisValidator resolves a level::... object ID to its
// underlying column BEFORE authorization, so server-side it is indistinguishable from a
// column reference. This module treats "level" exactly like "column" for axis
// eligibility/default axis, but keeps it a distinct client-side kind so the explorer/shelf
// UI can still show the right icon/label.
export type ExplorerObjectKind = "column" | "measure" | "level"

export interface ObjectAuthorization {
  // Look up whether an object ID exists in the effective metadata snapshot. `physicalKey`
  // (TASK-0017) identifies the underlying physical field a "column"/"level" kind resolves
  // to (e.g. `${tableName}::${columnName}`) -- present so a Level and its underlying
  // Column, which now legitimately share the same objectId-authorization outcome under
  // different objectId strings, can be recognized as the same field for duplicate
  // detection. Absent for "measure" kind (no equivalent collision is possible there).
  readonly resolve: (objectId: string) => { readonly kind: ExplorerObjectKind; readonly physicalKey?: string } | undefined
}

export function defaultAxisFor(kind: ExplorerObjectKind): AxisName {
  return kind === "measure" ? "measures" : "rows"
}

function axisAllowsKind(axis: AxisName, kind: ExplorerObjectKind): boolean {
  if (axis === "measures") return kind === "measure"
  return kind === "column" || kind === "level"
}

// The physical identity of an already-placed axis/filter item, for duplicate detection
// that must see past objectId string differences (TASK-0017: a "column::..." ID and a
// "level::..." ID can resolve to the SAME physical field). Falls back to the objectId
// itself when authorization can't resolve it (e.g. a stale/unknown ID) or declines to
// report a physicalKey (measures), so behavior for every pre-existing case is unchanged.
function physicalKeyOf(authorization: ObjectAuthorization, objectId: string): string {
  return authorization.resolve(objectId)?.physicalKey ?? objectId
}

// Every semantic gesture is an explicit, invertible-by-construction command
// (docs/architecture/ANALYSIS_STATE.md "Commands"). Axis authoring (TASK-0002/0003),
// context filters with member values (TASK-0004), and sort/Top-Bottom-N/totals/
// suppression/swap/drill (TASK-0013) are implemented.
export type AnalysisCommand =
  | { readonly type: "AddAxisItem"; readonly axis: AxisName; readonly objectId: string; readonly index?: number }
  | { readonly type: "RemoveAxisItem"; readonly axis: AxisName; readonly objectId: string }
  | {
      readonly type: "MoveAxisItem"
      readonly fromAxis: AxisName
      readonly toAxis: AxisName
      readonly objectId: string
      readonly index?: number
    }
  | { readonly type: "ReorderAxisItem"; readonly axis: AxisName; readonly objectId: string; readonly toIndex: number }
  | {
      readonly type: "ReplaceAxisItem"
      readonly axis: AxisName
      readonly objectId: string
      readonly withObjectId: string
    }
  | {
      readonly type: "ApplyFilter"
      readonly objectId: string
      readonly mode: "include" | "exclude"
      readonly values: readonly FilterValue[]
    }
  | { readonly type: "ClearFilter"; readonly objectId: string }
  | { readonly type: "ResetWorkspace" }
  // Sets (replacing any prior sort for the same target) the single active sort for one
  // axis. `by` must already be a field on `target` or a measure already on Measures.
  | {
      readonly type: "ChangeSort"
      readonly target: SortableAxis
      readonly by: string
      readonly direction: "asc" | "desc"
    }
  | { readonly type: "ClearSort"; readonly target: SortableAxis }
  | {
      readonly type: "SetTopBottom"
      readonly target: SortableAxis
      readonly by: string
      readonly direction: "top" | "bottom"
      readonly count: number
    }
  | { readonly type: "ClearTopBottom" }
  | { readonly type: "ToggleTotals"; readonly field: "rows" | "columns" | "subtotals" }
  | {
      readonly type: "ToggleSuppression"
      readonly field: "blankRows" | "blankColumns" | "zeroRows" | "zeroColumns"
    }
  // Swaps Rows <-> Columns, remapping any sort/Top-Bottom-N target and drill collapse
  // state so they keep referring to the same underlying fields' new axis.
  | { readonly type: "SwapAxes" }
  | { readonly type: "DrillDown"; readonly axis: SortableAxis; readonly key: string }
  | { readonly type: "DrillUp"; readonly axis: SortableAxis; readonly key: string }
  // Replaces one axis's whole collapsed-key set in a single undoable step. Backs the
  // level-wise "show N levels" controls (Collapse all / one level in / one level out /
  // Expand all), which would otherwise have to dispatch one DrillDown per member of the
  // target level -- hundreds of commands for a deep hierarchy. `keys` is authored by the
  // caller from the CURRENT result (features/crosstab/drillLevels.ts), exactly like the
  // per-member keys DrillDown carries, so this adds no new kind of value to the state.
  | { readonly type: "SetDrillCollapse"; readonly axis: SortableAxis; readonly keys: readonly string[] }

export interface CommandFailure {
  readonly ok: false
  readonly reason: string
}

export interface CommandSuccess {
  readonly ok: true
  readonly definition: AnalysisDefinition
}

export type CommandResult = CommandSuccess | CommandFailure

function axisItems(definition: AnalysisDefinition, axis: AxisName): readonly AxisItem[] {
  return axis === "rows"
    ? definition.rows
    : axis === "columns"
      ? definition.columns
      : axis === "measures"
        ? definition.measures
        : []
}

function withAxisItems(
  definition: AnalysisDefinition,
  axis: AxisName,
  items: readonly AxisItem[],
): AnalysisDefinition {
  return {
    ...definition,
    rows: axis === "rows" ? items : definition.rows,
    columns: axis === "columns" ? items : definition.columns,
    measures: axis === "measures" ? items : definition.measures,
  }
}

function withFilterItems(definition: AnalysisDefinition, items: readonly FilterAxisItem[]): AnalysisDefinition {
  return { ...definition, filters: items }
}

function insertAt<T>(items: readonly T[], item: T, index: number | undefined): T[] {
  const clamped = index === undefined ? items.length : Math.max(0, Math.min(index, items.length))
  const next = items.slice()
  next.splice(clamped, 0, item)
  return next
}

function findObjectIdIndex(axis: AxisName, definition: AnalysisDefinition, objectId: string): number {
  if (axis === "filters") {
    return definition.filters.findIndex((item) => item.objectId === objectId)
  }
  return axisItems(definition, axis).findIndex((item) => item.objectId === objectId)
}

// Same-shelf duplicate check by PHYSICAL field, not raw objectId (TASK-0017): a Level and
// its underlying Column resolve to the same physicalKey, so adding one after the other to
// the same shelf must be rejected exactly like adding the same objectId twice already was
// -- client-side mirror of AnalysisValidator.ResolveAxis's seenPhysical check.
function findPhysicalDuplicateIndex(
  axis: AxisName,
  definition: AnalysisDefinition,
  objectId: string,
  authorization: ObjectAuthorization,
): number {
  const key = physicalKeyOf(authorization, objectId)
  if (axis === "filters") {
    return definition.filters.findIndex((item) => physicalKeyOf(authorization, item.objectId) === key)
  }
  return axisItems(definition, axis).findIndex((item) => physicalKeyOf(authorization, item.objectId) === key)
}

// Drops any sort/Top-Bottom-N that no longer refers to something actually on the
// analysis (a label sort's field removed from its target axis, a measure sort/Top-Bottom-N
// whose measure left Measures, or a Top-Bottom-N whose target axis became empty), and
// clears drill collapse state whenever the row/column field composition changed (a
// collapsed member's positional value-prefix key is meaningless once the fields
// generating it change) -- mirrors docs/architecture/ANALYSIS_STATE.md "Removing a
// hierarchy level removes dependent drill state", extended defensively to any
// row/column-axis edit, not just removal, and mirrors AnalysisValidator.ResolveSorts/
// ResolveTopBottom's "must already be referenced elsewhere" rule so the client can never
// hold (or submit) a sort/Top-Bottom-N the server would reject.
//
// Drill collapse state also depends on `totals.subtotals`/`totals.rows`/`totals.columns`:
// a collapsed key's "expand" affordance requires the subtotal row/column it was collapsed
// from to still be present in the query result (CrosstabGrid only renders the toggle on a
// member with member.isSubtotal). Turning subtotals (or an axis's own grand total) off
// stops SsasQueryResultTransformer from returning those subtotal-flagged entries, which
// would otherwise leave stale collapse keys silently hiding ordinary detail rows/columns
// with no way to undo it. Rather than trying to predict exactly which collapse keys would
// become orphaned, conservatively clear an axis's own collapse keys whenever any
// totals/subtotals setting affecting that axis changes: `subtotals` is shared by both axes
// (clears both), `rows`/`columns` each only affect their own axis's grand-total row/column.
function finalizeDefinition(previous: AnalysisDefinition, next: AnalysisDefinition): AnalysisDefinition {
  const rowIds = new Set(next.rows.map((i) => i.objectId))
  const columnIds = new Set(next.columns.map((i) => i.objectId))
  const measureIds = new Set(next.measures.map((i) => i.objectId))

  const axisIds = (axis: SortableAxis) => (axis === "rows" ? rowIds : columnIds)

  const sorts = next.sorts.filter(
    (sort) => axisIds(sort.target).has(sort.by) || measureIds.has(sort.by),
  )

  const topBottom =
    next.topBottom &&
    measureIds.has(next.topBottom.by) &&
    axisIds(next.topBottom.target).size > 0
      ? next.topBottom
      : null

  // SwapAxes deliberately reuses the very same array references (rows: previous.columns,
  // columns: previous.rows) so a coordinated axis swap can be distinguished here from any
  // other rows/columns edit: swapping preserves per-axis field order and only exchanges
  // which axis holds it, so the SwapAxes case's own drill remap (collapsedRowKeys <->
  // collapsedColumnKeys) stays valid and must not be cleared. Any other rows/columns
  // reference change (add/remove/reorder/replace/move) invalidates collapse keys, whose
  // meaning depends on that axis's own field order.
  const isAxisSwap = previous.rows === next.columns && previous.columns === next.rows
  const rowsOrColumnsChanged = previous.rows !== next.rows || previous.columns !== next.columns

  const subtotalsChanged = previous.totals.subtotals !== next.totals.subtotals
  const rowTotalsChanged = subtotalsChanged || previous.totals.rows !== next.totals.rows
  const columnTotalsChanged = subtotalsChanged || previous.totals.columns !== next.totals.columns

  const drill =
    rowsOrColumnsChanged && !isAxisSwap
      ? EMPTY_DRILL
      : {
          collapsedRowKeys: rowTotalsChanged ? [] : next.drill.collapsedRowKeys,
          collapsedColumnKeys: columnTotalsChanged ? [] : next.drill.collapsedColumnKeys,
        }

  return { ...next, sorts, topBottom, drill }
}

// Apply one canonical command. Pure: never mutates the input definition. Returns a
// failure with a human-readable reason instead of throwing, so callers can show
// "invalid drop" feedback without ever silently mutating state (docs/ux/INTERACTIONS.md
// "Axis shelves").
export function applyAnalysisCommand(
  definition: AnalysisDefinition,
  command: AnalysisCommand,
  authorization: ObjectAuthorization,
): CommandResult {
  const result = applyCommandInner(definition, command, authorization)
  if (!result.ok) {
    return result
  }
  return { ok: true, definition: finalizeDefinition(definition, result.definition) }
}

function applyCommandInner(
  definition: AnalysisDefinition,
  command: AnalysisCommand,
  authorization: ObjectAuthorization,
): CommandResult {
  switch (command.type) {
    case "ResetWorkspace":
      return { ok: true, definition: createEmptyDefinition(definition.modelId) }

    case "AddAxisItem": {
      const object = authorization.resolve(command.objectId)
      if (!object) {
        return { ok: false, reason: "Unknown object for this model." }
      }
      if (!axisAllowsKind(command.axis, object.kind)) {
        return {
          ok: false,
          reason:
            object.kind === "measure"
              ? "Measures can only be added to the Measures shelf."
              : "Only measures can be added to the Measures shelf.",
        }
      }
      if (findPhysicalDuplicateIndex(command.axis, definition, command.objectId, authorization) !== -1) {
        return { ok: false, reason: "This item (or an equivalent field) is already on this shelf." }
      }
      if (command.axis === "filters") {
        const item: FilterAxisItem = { objectId: command.objectId, mode: "include", values: [] }
        return {
          ok: true,
          definition: withFilterItems(definition, insertAt(definition.filters, item, command.index)),
        }
      }
      const item: AxisItem = { objectId: command.objectId, insertion: "without-details" }
      return {
        ok: true,
        definition: withAxisItems(
          definition,
          command.axis,
          insertAt(axisItems(definition, command.axis), item, command.index),
        ),
      }
    }

    case "RemoveAxisItem": {
      const index = findObjectIdIndex(command.axis, definition, command.objectId)
      if (index === -1) {
        return { ok: false, reason: "This item is not on this shelf." }
      }
      if (command.axis === "filters") {
        const next = definition.filters.slice()
        next.splice(index, 1)
        return { ok: true, definition: withFilterItems(definition, next) }
      }
      const items = axisItems(definition, command.axis).slice()
      items.splice(index, 1)
      return { ok: true, definition: withAxisItems(definition, command.axis, items) }
    }

    case "MoveAxisItem": {
      if (command.fromAxis === command.toAxis) {
        return { ok: false, reason: "Source and destination shelf are the same." }
      }
      if (command.fromAxis === "filters" || command.toAxis === "filters") {
        return { ok: false, reason: "Filter items cannot be moved to or from Context Filters yet." }
      }
      const object = authorization.resolve(command.objectId)
      if (!object) {
        return { ok: false, reason: "Unknown object for this model." }
      }
      if (!axisAllowsKind(command.toAxis, object.kind)) {
        return {
          ok: false,
          reason:
            object.kind === "measure"
              ? "Measures can only be moved to the Measures shelf."
              : "Only measures can be moved to the Measures shelf.",
        }
      }
      const sourceIndex = findObjectIdIndex(command.fromAxis, definition, command.objectId)
      if (sourceIndex === -1) {
        return { ok: false, reason: "This item is not on the source shelf." }
      }
      if (findPhysicalDuplicateIndex(command.toAxis, definition, command.objectId, authorization) !== -1) {
        return { ok: false, reason: "This item (or an equivalent field) is already on the destination shelf." }
      }
      const source = axisItems(definition, command.fromAxis).slice()
      const removed = source.splice(sourceIndex, 1)
      const moved = removed[0]
      const destination = insertAt(axisItems(definition, command.toAxis), moved, command.index)
      const afterRemoval = withAxisItems(definition, command.fromAxis, source)
      return { ok: true, definition: withAxisItems(afterRemoval, command.toAxis, destination) }
    }

    case "ReorderAxisItem": {
      if (command.axis === "filters") {
        const index = findObjectIdIndex("filters", definition, command.objectId)
        if (index === -1) return { ok: false, reason: "This item is not on this shelf." }
        const items = definition.filters.slice()
        const removed = items.splice(index, 1)
        items.splice(Math.max(0, Math.min(command.toIndex, items.length)), 0, removed[0])
        return { ok: true, definition: withFilterItems(definition, items) }
      }
      const index = findObjectIdIndex(command.axis, definition, command.objectId)
      if (index === -1) return { ok: false, reason: "This item is not on this shelf." }
      const items = axisItems(definition, command.axis).slice()
      const removed = items.splice(index, 1)
      items.splice(Math.max(0, Math.min(command.toIndex, items.length)), 0, removed[0])
      return { ok: true, definition: withAxisItems(definition, command.axis, items) }
    }

    case "ReplaceAxisItem": {
      const object = authorization.resolve(command.withObjectId)
      if (!object) {
        return { ok: false, reason: "Unknown replacement object for this model." }
      }
      if (!axisAllowsKind(command.axis, object.kind)) {
        return { ok: false, reason: "Replacement object is not eligible for this shelf." }
      }
      const index = findObjectIdIndex(command.axis, definition, command.objectId)
      if (index === -1) {
        return { ok: false, reason: "The item to replace is not on this shelf." }
      }
      // Physical-key based (TASK-0017), excluding the chip being replaced itself: a
      // replacement resolving to the SAME physical field as some OTHER chip already on
      // this shelf is rejected, matching the AddAxisItem/MoveAxisItem physical-key guard.
      const withKey = physicalKeyOf(authorization, command.withObjectId)
      const duplicateElsewhere =
        command.axis === "filters"
          ? definition.filters.some((item, i) => i !== index && physicalKeyOf(authorization, item.objectId) === withKey)
          : axisItems(definition, command.axis).some((item, i) => i !== index && physicalKeyOf(authorization, item.objectId) === withKey)
      if (duplicateElsewhere) {
        return { ok: false, reason: "Replacement item (or an equivalent field) is already on this shelf." }
      }
      if (command.axis === "filters") {
        const items = definition.filters.slice()
        items[index] = { objectId: command.withObjectId, mode: "include", values: [] }
        return { ok: true, definition: withFilterItems(definition, items) }
      }
      const items = axisItems(definition, command.axis).slice()
      items[index] = { objectId: command.withObjectId, insertion: "without-details" }
      return { ok: true, definition: withAxisItems(definition, command.axis, items) }
    }

    case "ApplyFilter": {
      const index = findObjectIdIndex("filters", definition, command.objectId)
      if (index === -1) {
        return { ok: false, reason: "This item is not on the Context Filters shelf." }
      }
      const items = definition.filters.slice()
      items[index] = { objectId: command.objectId, mode: command.mode, values: command.values }
      return { ok: true, definition: withFilterItems(definition, items) }
    }

    case "ClearFilter": {
      const index = findObjectIdIndex("filters", definition, command.objectId)
      if (index === -1) {
        return { ok: false, reason: "This item is not on the Context Filters shelf." }
      }
      const items = definition.filters.slice()
      items[index] = { ...items[index], values: [] }
      return { ok: true, definition: withFilterItems(definition, items) }
    }

    case "ChangeSort": {
      const targetFields = command.target === "rows" ? definition.rows : definition.columns
      const isLabelField = targetFields.some((f) => f.objectId === command.by)
      const isMeasure = definition.measures.some((m) => m.objectId === command.by)
      if (!isLabelField && !isMeasure) {
        return {
          ok: false,
          reason: "Sort 'by' must already be a field on this axis or a measure already on Measures.",
        }
      }
      if (!isLabelField && isMeasure && targetFields.length === 0) {
        return { ok: false, reason: `Cannot sort the ${command.target} axis by a measure when it has no fields.` }
      }
      const nextSorts = definition.sorts.filter((sort) => sort.target !== command.target)
      nextSorts.push({ target: command.target, by: command.by, direction: command.direction })
      return { ok: true, definition: { ...definition, sorts: nextSorts } }
    }

    case "ClearSort": {
      const nextSorts = definition.sorts.filter((sort) => sort.target !== command.target)
      if (nextSorts.length === definition.sorts.length) {
        return { ok: false, reason: `There is no active sort on the ${command.target} axis.` }
      }
      return { ok: true, definition: { ...definition, sorts: nextSorts } }
    }

    case "SetTopBottom": {
      const targetFields = command.target === "rows" ? definition.rows : definition.columns
      if (targetFields.length === 0) {
        return {
          ok: false,
          reason: `Cannot apply Top/Bottom N to the ${command.target} axis when it has no fields.`,
        }
      }
      const isMeasure = definition.measures.some((m) => m.objectId === command.by)
      if (!isMeasure) {
        return { ok: false, reason: "Top/Bottom N 'by' must already be a measure already on Measures." }
      }
      if (!Number.isInteger(command.count) || command.count < 1) {
        return { ok: false, reason: "Top/Bottom N count must be a positive whole number." }
      }
      return {
        ok: true,
        definition: {
          ...definition,
          topBottom: { target: command.target, by: command.by, direction: command.direction, count: command.count },
        },
      }
    }

    case "ClearTopBottom": {
      if (!definition.topBottom) {
        return { ok: false, reason: "There is no active Top/Bottom N." }
      }
      return { ok: true, definition: { ...definition, topBottom: null } }
    }

    case "ToggleTotals": {
      return {
        ok: true,
        definition: {
          ...definition,
          totals: { ...definition.totals, [command.field]: !definition.totals[command.field] },
        },
      }
    }

    case "ToggleSuppression": {
      return {
        ok: true,
        definition: {
          ...definition,
          suppression: { ...definition.suppression, [command.field]: !definition.suppression[command.field] },
        },
      }
    }

    case "SwapAxes": {
      const remapAxis = (axis: SortableAxis): SortableAxis => (axis === "rows" ? "columns" : "rows")
      return {
        ok: true,
        definition: {
          ...definition,
          rows: definition.columns,
          columns: definition.rows,
          sorts: definition.sorts.map((sort) => ({ ...sort, target: remapAxis(sort.target) })),
          topBottom: definition.topBottom
            ? { ...definition.topBottom, target: remapAxis(definition.topBottom.target) }
            : null,
          drill: {
            collapsedRowKeys: definition.drill.collapsedColumnKeys,
            collapsedColumnKeys: definition.drill.collapsedRowKeys,
          },
        },
      }
    }

    case "DrillDown": {
      const field = command.axis === "rows" ? "collapsedRowKeys" : "collapsedColumnKeys"
      if (definition.drill[field].includes(command.key)) {
        return { ok: false, reason: "This group is already collapsed." }
      }
      return {
        ok: true,
        definition: { ...definition, drill: { ...definition.drill, [field]: [...definition.drill[field], command.key] } },
      }
    }

    case "DrillUp": {
      const field = command.axis === "rows" ? "collapsedRowKeys" : "collapsedColumnKeys"
      if (!definition.drill[field].includes(command.key)) {
        return { ok: false, reason: "This group is not collapsed." }
      }
      return {
        ok: true,
        definition: {
          ...definition,
          drill: { ...definition.drill, [field]: definition.drill[field].filter((key) => key !== command.key) },
        },
      }
    }

    case "SetDrillCollapse": {
      const field = command.axis === "rows" ? "collapsedRowKeys" : "collapsedColumnKeys"
      const current = definition.drill[field]
      // Deduplicated so a caller cannot grow the key list without bound by re-submitting,
      // and order-normalized so the "already at this level" check below is a real
      // set comparison rather than an array-order one.
      const next = [...new Set(command.keys)].sort()
      const unchanged = current.length === next.length && [...current].sort().every((key, i) => key === next[i])
      if (unchanged) {
        return { ok: false, reason: "The axis is already showing these levels." }
      }
      return {
        ok: true,
        definition: { ...definition, drill: { ...definition.drill, [field]: next } },
      }
    }

    default: {
      const exhaustiveCheck: never = command
      return exhaustiveCheck
    }
  }
}
