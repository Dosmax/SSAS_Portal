// Pure action-RESOLUTION for the crosstab's contextual menu -- deliberately separate from
// features/common/ContextMenu.tsx (rendering only) per this task's own constraint. Given a
// ClickTarget (what the user right-clicked/opened the menu on) and the current analysis
// state, resolveContextMenu returns the exact list of {label, disabled, run} items to show.
// Every analysis-changing item's `run` dispatches one or more existing canonical
// AnalysisCommands (state/analysisState.ts) -- nothing here ever mutates state directly,
// generates DAX, or invents a second filter/sort mechanism. See docs/tasks/
// TASK-0019-crosstab-context-menu.md "Design decisions" for the reasoning behind every
// scoping choice below (blank-member filtering disabled, row-member filter scoped to its
// own deepest field, Compact-layout "hierarchy" batching, measure-header sort target, ...).

import type { AxisFieldDescriptor, AxisMember, CellValue, MeasureDescriptor, QueryResult } from "../../api/types"
import type { AnalysisCommand, AnalysisDefinition, AxisName, DrillState, SortableAxis } from "../../state/analysisState"
import type { RowLayout } from "./CrosstabGrid"
import { branchDescendants, collapseKeyFor, collapseKeysForLevel, directChildren, subtotalBoundary } from "./drillLevels"

export type ClickTarget =
  | { readonly kind: "member"; readonly axis: SortableAxis; readonly member: AxisMember; readonly fieldIndex: number | null }
  | { readonly kind: "fieldHeader"; readonly axis: SortableAxis; readonly fieldIndex: number | null }
  | { readonly kind: "measureCell"; readonly rowMember: AxisMember; readonly columnMember: AxisMember; readonly measure: MeasureDescriptor; readonly cell: CellValue }
  | { readonly kind: "measureHeader"; readonly measure: MeasureDescriptor }

export interface ContextMenuAction {
  readonly key: string
  readonly label: string
  readonly disabled: boolean
  // Exactly one of `commands` (dispatched together as ONE undo step) or `copy` (a
  // clipboard side effect that touches no analysis state) is ever set.
  readonly commands?: readonly AnalysisCommand[]
  readonly copy?: () => void
}

export interface ContextMenuActionSection {
  readonly key: string
  readonly actions: readonly ContextMenuAction[]
}

export interface ResolveContextMenuContext {
  readonly definition: AnalysisDefinition
  readonly result: QueryResult
  readonly rowLayout: RowLayout
  // The drill state the grid is ACTUALLY rendering. Passed in rather than read off
  // definition.drill so the menu can never disagree with what the user sees: CrosstabGrid
  // accepts `drill` as its own prop (defaulting to empty when a caller omits it), and a
  // resolver reading a different copy would offer "Collapse" on an already-collapsed row.
  // In the app both come from the same history.definition, but relying on that coincidence
  // would be a second source of truth.
  readonly drill: DrillState
}

const OPPOSITE_AXIS: Record<SortableAxis, SortableAxis> = { rows: "columns", columns: "rows" }

function fieldsOf(result: QueryResult, axis: SortableAxis): readonly AxisFieldDescriptor[] {
  return axis === "rows" ? result.rowFields : result.columnFields
}

function membersOf(result: QueryResult, axis: SortableAxis): readonly AxisMember[] {
  return axis === "rows" ? result.rowAxis : result.columnAxis
}

function axisLabel(axis: AxisName): string {
  switch (axis) {
    case "rows":
      return "Rows"
    case "columns":
      return "Columns"
    case "filters":
      return "Context Filters"
    case "measures":
      return "Measures"
  }
}

// --- Filter-by-value helpers (Keep only / Exclude / Add to Context Filters) ------------
//
// A genuinely-blank real member value (non-rollup null, compactRows.ts's "fact 3") cannot
// be expressed as a FilterValue: FilterValue.key is a non-nullable string both client- and
// server-side, and DaxLiteralSerializer.Serialize (server) throws on a null rawValue -- see
// this task's "Design decisions" #4. Callers must check fieldValueFor's result before
// offering any filter-by-value action.
function fieldValueFor(
  result: QueryResult,
  axis: SortableAxis,
  member: AxisMember,
  fieldIndex: number,
): { readonly objectId: string; readonly dataType: string; readonly key: string; readonly caption: string } | null {
  const field = fieldsOf(result, axis)[fieldIndex]
  const value = member.values[fieldIndex]
  if (!field || value === null || value === undefined) return null
  return { objectId: field.objectId, dataType: field.dataType, key: value, caption: member.displayValues[fieldIndex] ?? value }
}

// Builds the AddAxisItem+ApplyFilter (or ApplyFilter-only, if the field is already on
// Context Filters) command sequence for one of the three filter-by-value actions, mirroring
// exactly what AppShell.tsx's handleInsertMember/handleInsertMembers already send for the
// Model Explorer's own "drag member to Context Filters" gesture -- no parallel mechanism.
function filterByValueCommands(
  definition: AnalysisDefinition,
  objectId: string,
  dataType: string,
  value: { readonly key: string; readonly caption: string },
  mode: "include" | "exclude",
  union: boolean,
): readonly AnalysisCommand[] {
  const existing = definition.filters.find((filter) => filter.objectId === objectId)
  const commands: AnalysisCommand[] = []
  if (!existing) commands.push({ type: "AddAxisItem", axis: "filters", objectId })

  const carryForward = union && existing && existing.mode === mode ? existing.values : []
  const alreadyPresent = carryForward.some((v) => v.key === value.key)
  const values = alreadyPresent ? carryForward : [...carryForward, { type: dataType, key: value.key, caption: value.caption }]

  commands.push({ type: "ApplyFilter", objectId, mode, values })
  return commands
}

// --- Whole-axis ("hierarchy") batch actions ---------------------------------------------
// Move/Add-to-Filters/Remove every field currently on one axis, as ONE dispatchCommands
// call (one undo step) -- offered from a member's own context menu (any layout) and from
// Compact layout's single combined field header, per design decision #6.

function moveHierarchyCommands(axis: SortableAxis, fields: readonly AxisFieldDescriptor[]): readonly AnalysisCommand[] {
  const toAxis = OPPOSITE_AXIS[axis]
  return fields.map((field) => ({ type: "MoveAxisItem", fromAxis: axis, toAxis, objectId: field.objectId }))
}

function addHierarchyToFiltersCommands(
  definition: AnalysisDefinition,
  fields: readonly AxisFieldDescriptor[],
): readonly AnalysisCommand[] {
  const alreadyFiltered = new Set(definition.filters.map((f) => f.objectId))
  return fields
    .filter((field) => !alreadyFiltered.has(field.objectId))
    .map((field) => ({ type: "AddAxisItem", axis: "filters", objectId: field.objectId }))
}

function removeHierarchyCommands(axis: SortableAxis, fields: readonly AxisFieldDescriptor[]): readonly AnalysisCommand[] {
  return fields.map((field) => ({ type: "RemoveAxisItem", axis, objectId: field.objectId }))
}

// --- Branch/level drill actions (all resolve to ONE SetDrillCollapse command) -----------

function collapsedKeysOf(drill: DrillState, axis: SortableAxis): readonly string[] {
  return axis === "rows" ? drill.collapsedRowKeys : drill.collapsedColumnKeys
}

function expandEntireBranch(members: readonly AxisMember[], collapsedKeys: readonly string[], target: AxisMember): readonly string[] {
  const remove = new Set([
    collapseKeyFor(target),
    ...branchDescendants(members, target)
      .filter((m) => m.isSubtotal && !m.isGrandTotal)
      .map(collapseKeyFor),
  ])
  return collapsedKeys.filter((key) => !remove.has(key))
}

function collapseEntireBranch(members: readonly AxisMember[], collapsedKeys: readonly string[], target: AxisMember): readonly string[] {
  const add = [
    collapseKeyFor(target),
    ...branchDescendants(members, target)
      .filter((m) => m.isSubtotal && !m.isGrandTotal)
      .map(collapseKeyFor),
  ]
  return [...new Set([...collapsedKeys, ...add])]
}

function expandOneLevelBelow(members: readonly AxisMember[], collapsedKeys: readonly string[], target: AxisMember): readonly string[] {
  const targetKey = collapseKeyFor(target)
  const childKeys = directChildren(members, target)
    .filter((m) => m.isSubtotal && !m.isGrandTotal)
    .map(collapseKeyFor)
  return [...new Set([...collapsedKeys.filter((key) => key !== targetKey), ...childKeys])]
}

// --- Per-target-kind action builders ------------------------------------------------------

function memberOwnFieldIndex(member: AxisMember): number | null {
  const boundary = subtotalBoundary(member)
  return boundary === 0 ? null : boundary - 1
}

function buildMemberActions(target: Extract<ClickTarget, { kind: "member" }>, ctx: ResolveContextMenuContext): ContextMenuActionSection[] {
  const { definition, result, drill } = ctx
  const { axis, member } = target
  const members = membersOf(result, axis)
  const fields = fieldsOf(result, axis)
  const collapsedKeys = collapsedKeysOf(drill, axis)
  const key = collapseKeyFor(member)
  const isCollapsed = collapsedKeys.includes(key)
  // Same eligibility CrosstabGrid.tsx already uses to decide whether to render its own
  // per-member +/- toggle: a real (non-grand-total) subtotal that actually has descendants
  // in this result.
  const canDrill = member.isSubtotal && !member.isGrandTotal

  const drillSection: ContextMenuActionSection = {
    key: "drill",
    actions: [
      { key: "expand", label: "Expand this member", disabled: !canDrill || !isCollapsed, commands: [{ type: "DrillUp", axis, key }] },
      { key: "collapse", label: "Collapse this member", disabled: !canDrill || isCollapsed, commands: [{ type: "DrillDown", axis, key }] },
      {
        key: "expand-one-level",
        label: "Expand one level below",
        disabled: !canDrill,
        commands: [{ type: "SetDrillCollapse", axis, keys: expandOneLevelBelow(members, collapsedKeys, member) }],
      },
      {
        key: "expand-branch",
        label: "Expand entire branch",
        disabled: !canDrill,
        commands: [{ type: "SetDrillCollapse", axis, keys: expandEntireBranch(members, collapsedKeys, member) }],
      },
      {
        key: "collapse-branch",
        label: "Collapse entire branch",
        disabled: !canDrill,
        commands: [{ type: "SetDrillCollapse", axis, keys: collapseEntireBranch(members, collapsedKeys, member) }],
      },
      {
        key: "expand-all-at-level",
        // Global (whole-axis) action, unlike the branch actions above: meaningful even
        // from a leaf member (fully expands the axis) or a subtotal (shows exactly this
        // member's own depth everywhere), so it is only gated on the axis actually being
        // multi-level, not on this one member having its own children.
        label: "Expand all at this level",
        disabled: fields.length < 2,
        commands: [{ type: "SetDrillCollapse", axis, keys: collapseKeysForLevel(members, fields.length, subtotalBoundary(member)) }],
      },
    ],
  }

  const fieldIndex = target.fieldIndex ?? memberOwnFieldIndex(member)
  const value = fieldIndex === null ? null : fieldValueFor(result, axis, member, fieldIndex)
  const filterField = fieldIndex === null ? null : fields[fieldIndex]

  const filterSection: ContextMenuActionSection = {
    key: "filter",
    actions: [
      {
        key: "keep-only",
        label: "Keep only this value",
        disabled: !value || !filterField,
        commands: value && filterField ? filterByValueCommands(definition, filterField.objectId, filterField.dataType, value, "include", false) : undefined,
      },
      {
        key: "exclude",
        label: "Exclude this value",
        disabled: !value || !filterField,
        commands: value && filterField ? filterByValueCommands(definition, filterField.objectId, filterField.dataType, value, "exclude", true) : undefined,
      },
      {
        key: "add-to-filters",
        label: "Add value to Context Filters",
        disabled: !value || !filterField,
        commands: value && filterField ? filterByValueCommands(definition, filterField.objectId, filterField.dataType, value, "include", true) : undefined,
      },
    ],
  }

  const otherAxis = OPPOSITE_AXIS[axis]
  const hierarchySection: ContextMenuActionSection = {
    key: "hierarchy",
    actions: [
      {
        key: "move-hierarchy",
        label: `Move hierarchy to ${axisLabel(otherAxis)}`,
        disabled: fields.length === 0,
        commands: moveHierarchyCommands(axis, fields),
      },
      {
        key: "add-hierarchy-to-filters",
        label: "Add hierarchy to Context Filters",
        disabled: fields.length === 0 || addHierarchyToFiltersCommands(definition, fields).length === 0,
        commands: addHierarchyToFiltersCommands(definition, fields),
      },
      {
        key: "remove-hierarchy",
        label: "Remove hierarchy",
        disabled: fields.length === 0,
        commands: removeHierarchyCommands(axis, fields),
      },
    ],
  }

  return [drillSection, filterSection, hierarchySection]
}

function activeLabelSort(definition: AnalysisDefinition, axis: SortableAxis, objectId: string): "asc" | "desc" | null {
  const sort = definition.sorts.find((s) => s.target === axis && s.by === objectId)
  return sort ? sort.direction : null
}

function buildFieldHeaderActions(
  target: Extract<ClickTarget, { kind: "fieldHeader" }>,
  ctx: ResolveContextMenuContext,
): ContextMenuActionSection[] {
  const { definition, result } = ctx
  const { axis, fieldIndex } = target
  const fields = fieldsOf(result, axis)
  const members = membersOf(result, axis)
  const otherAxis = OPPOSITE_AXIS[axis]

  if (fieldIndex === null) {
    // Compact layout's single combined header: every field on this axis, batched.
    const sortByField = fields[0] ?? null
    const activeSort = sortByField ? activeLabelSort(definition, axis, sortByField.objectId) : null
    return [
      {
        key: "sort",
        actions: [
          {
            key: "sort-asc",
            label: "Sort ascending",
            disabled: !sortByField || activeSort === "asc",
            commands: sortByField ? [{ type: "ChangeSort", target: axis, by: sortByField.objectId, direction: "asc" }] : undefined,
          },
          {
            key: "sort-desc",
            label: "Sort descending",
            disabled: !sortByField || activeSort === "desc",
            commands: sortByField ? [{ type: "ChangeSort", target: axis, by: sortByField.objectId, direction: "desc" }] : undefined,
          },
          {
            key: "clear-sort",
            label: "Clear sort",
            disabled: !activeSort,
            commands: [{ type: "ClearSort", target: axis }],
          },
        ],
      },
      {
        key: "hierarchy",
        actions: [
          {
            key: "move-hierarchy",
            label: `Move hierarchy to ${axisLabel(otherAxis)}`,
            disabled: fields.length === 0,
            commands: moveHierarchyCommands(axis, fields),
          },
          {
            key: "add-hierarchy-to-filters",
            label: "Add hierarchy to Context Filters",
            disabled: fields.length === 0 || addHierarchyToFiltersCommands(definition, fields).length === 0,
            commands: addHierarchyToFiltersCommands(definition, fields),
          },
          {
            key: "remove-hierarchy",
            label: "Remove hierarchy",
            disabled: fields.length === 0,
            commands: removeHierarchyCommands(axis, fields),
          },
        ],
      },
    ]
  }

  const field = fields[fieldIndex]
  if (!field) return []
  const activeSort = activeLabelSort(definition, axis, field.objectId)
  const alreadyFiltered = definition.filters.some((f) => f.objectId === field.objectId)

  return [
    {
      key: "expand-collapse",
      actions: [
        {
          key: "expand-at-level",
          label: "Expand all at this level",
          disabled: fields.length < 2,
          commands: [{ type: "SetDrillCollapse", axis, keys: collapseKeysForLevel(members, fields.length, fieldIndex + 1) }],
        },
        {
          key: "collapse-at-level",
          label: "Collapse all at this level",
          disabled: fields.length < 2,
          commands: [{ type: "SetDrillCollapse", axis, keys: collapseKeysForLevel(members, fields.length, fieldIndex) }],
        },
      ],
    },
    {
      key: "sort",
      actions: [
        { key: "sort-asc", label: "Sort ascending", disabled: activeSort === "asc", commands: [{ type: "ChangeSort", target: axis, by: field.objectId, direction: "asc" }] },
        { key: "sort-desc", label: "Sort descending", disabled: activeSort === "desc", commands: [{ type: "ChangeSort", target: axis, by: field.objectId, direction: "desc" }] },
        { key: "clear-sort", label: "Clear sort", disabled: !activeSort, commands: [{ type: "ClearSort", target: axis }] },
      ],
    },
    {
      key: "placement",
      actions: [
        { key: "move", label: `Move to ${axisLabel(otherAxis)}`, disabled: false, commands: [{ type: "MoveAxisItem", fromAxis: axis, toAxis: otherAxis, objectId: field.objectId }] },
        { key: "add-to-filters", label: "Add to Context Filters", disabled: alreadyFiltered, commands: [{ type: "AddAxisItem", axis: "filters", objectId: field.objectId }] },
        { key: "remove", label: "Remove from analysis", disabled: false, commands: [{ type: "RemoveAxisItem", axis, objectId: field.objectId }] },
      ],
    },
  ]
}

// The Clipboard API rejects for reasons the grid cannot control -- a denied permission, a
// non-secure context, a browser that exposes the object but refuses the write. Swallowing
// the rejection is deliberate: copying is a convenience, and an unhandled rejection from a
// menu click would surface as a console error on a grid that is otherwise working. The
// synchronous throw path (no `clipboard` object at all) is covered by the optional call.
function copyToClipboard(text: string): void {
  try {
    const result = navigator.clipboard?.writeText(text)
    if (result && typeof result.catch === "function") result.catch(() => undefined)
  } catch {
    // Ignored for the same reason as the rejection above.
  }
}

function buildMeasureCellActions(
  target: Extract<ClickTarget, { kind: "measureCell" }>,
  ctx: ResolveContextMenuContext,
): ContextMenuActionSection[] {
  const { definition, result } = ctx
  const { rowMember, measure, cell } = target
  const hasRows = result.rowFields.length > 0
  const activeMeasureSort = definition.sorts.find((s) => s.by === measure.objectId)

  const copySection: ContextMenuActionSection = {
    key: "copy",
    actions: [
      { key: "copy-formatted", label: "Copy formatted value", disabled: false, copy: () => copyToClipboard(cell.display) },
      { key: "copy-raw", label: "Copy raw value", disabled: false, copy: () => copyToClipboard(cell.raw === null || cell.raw === undefined ? "" : String(cell.raw)) },
    ],
  }

  const sortSection: ContextMenuActionSection = {
    key: "sort",
    actions: [
      {
        key: "sort-rows-asc",
        label: "Sort rows ascending by this measure",
        disabled: !hasRows,
        commands: hasRows ? [{ type: "ChangeSort", target: "rows", by: measure.objectId, direction: "asc" }] : undefined,
      },
      {
        key: "sort-rows-desc",
        label: "Sort rows descending by this measure",
        disabled: !hasRows,
        commands: hasRows ? [{ type: "ChangeSort", target: "rows", by: measure.objectId, direction: "desc" }] : undefined,
      },
      {
        key: "clear-measure-sort",
        label: "Clear measure sort",
        disabled: !activeMeasureSort,
        commands: activeMeasureSort ? [{ type: "ClearSort", target: activeMeasureSort.target }] : undefined,
      },
    ],
  }

  // Own deepest/most-specific field only -- see design decision #5 (a full multi-field
  // "exclude this exact row combination" cannot be expressed by the per-column
  // FilterAxisItem contract without a parallel exclusion mechanism).
  const rowFieldIndex = memberOwnFieldIndex(rowMember)
  const value = rowFieldIndex === null ? null : fieldValueFor(result, "rows", rowMember, rowFieldIndex)
  const filterField = rowFieldIndex === null ? null : result.rowFields[rowFieldIndex]

  const filterSection: ContextMenuActionSection = {
    key: "filter",
    actions: [
      {
        key: "keep-only-row",
        label: "Keep only this row member",
        disabled: !value || !filterField,
        commands: value && filterField ? filterByValueCommands(definition, filterField.objectId, filterField.dataType, value, "include", false) : undefined,
      },
      {
        key: "exclude-row",
        label: "Exclude this row member",
        disabled: !value || !filterField,
        commands: value && filterField ? filterByValueCommands(definition, filterField.objectId, filterField.dataType, value, "exclude", true) : undefined,
      },
    ],
  }

  return [copySection, sortSection, filterSection]
}

function buildMeasureHeaderActions(
  target: Extract<ClickTarget, { kind: "measureHeader" }>,
  ctx: ResolveContextMenuContext,
): ContextMenuActionSection[] {
  const { definition, result } = ctx
  const { measure } = target
  // Classic "sort rows by this column" pivot gesture; falls back to columns only when the
  // analysis has no row fields at all (design decision #7).
  const sortTarget: SortableAxis = result.rowFields.length > 0 ? "rows" : "columns"
  const canSort = result.rowFields.length > 0 || result.columnFields.length > 0
  const activeSort = definition.sorts.find((s) => s.by === measure.objectId)

  const measureIndex = definition.measures.findIndex((m) => m.objectId === measure.objectId)
  const canMoveLeft = measureIndex > 0
  const canMoveRight = measureIndex !== -1 && measureIndex < definition.measures.length - 1

  return [
    {
      key: "sort",
      actions: [
        {
          key: "sort-asc",
          label: "Sort ascending",
          disabled: !canSort,
          commands: canSort ? [{ type: "ChangeSort", target: sortTarget, by: measure.objectId, direction: "asc" }] : undefined,
        },
        {
          key: "sort-desc",
          label: "Sort descending",
          disabled: !canSort,
          commands: canSort ? [{ type: "ChangeSort", target: sortTarget, by: measure.objectId, direction: "desc" }] : undefined,
        },
        {
          key: "clear-sort",
          label: "Clear sort",
          disabled: !activeSort,
          commands: activeSort ? [{ type: "ClearSort", target: activeSort.target }] : undefined,
        },
      ],
    },
    {
      key: "placement",
      actions: [
        {
          key: "move-left",
          label: "Move measure left",
          disabled: !canMoveLeft,
          commands: canMoveLeft ? [{ type: "ReorderAxisItem", axis: "measures", objectId: measure.objectId, toIndex: measureIndex - 1 }] : undefined,
        },
        {
          key: "move-right",
          label: "Move measure right",
          disabled: !canMoveRight,
          commands: canMoveRight ? [{ type: "ReorderAxisItem", axis: "measures", objectId: measure.objectId, toIndex: measureIndex + 1 }] : undefined,
        },
        { key: "remove", label: "Remove measure", disabled: measureIndex === -1, commands: [{ type: "RemoveAxisItem", axis: "measures", objectId: measure.objectId }] },
      ],
    },
  ]
}

export function resolveContextMenu(target: ClickTarget, ctx: ResolveContextMenuContext): readonly ContextMenuActionSection[] {
  switch (target.kind) {
    case "member":
      return buildMemberActions(target, ctx)
    case "fieldHeader":
      return buildFieldHeaderActions(target, ctx)
    case "measureCell":
      return buildMeasureCellActions(target, ctx)
    case "measureHeader":
      return buildMeasureHeaderActions(target, ctx)
    default: {
      const exhaustiveCheck: never = target
      return exhaustiveCheck
    }
  }
}
