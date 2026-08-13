// Rows/Columns/Context Filters/Measures shelves. Contract: docs/ux/WORKSPACE.md "Axis
// shelves", docs/architecture/ANALYSIS_STATE.md commands.

import type { AnalysisCommand, AnalysisDefinition, AxisName, FilterAxisItem, SortableAxis } from "../../state/analysisState"
import type { ExplorerLeaf } from "../../state/metadataIndex"
import type { MemberValue } from "../../api/types"
import type { ActionMenuItem } from "../common/ActionMenu"
import { Shelf } from "./Shelf"
import type { ShelfChipData } from "./ShelfChip"

export interface ReplaceTarget {
  readonly axis: AxisName
  readonly objectId: string
}

export interface AxisShelvesProps {
  readonly definition: AnalysisDefinition
  readonly describe: (objectId: string) => ExplorerLeaf | undefined
  readonly dispatchCommand: (command: AnalysisCommand) => void
  readonly replaceTarget: ReplaceTarget | null
  readonly onArmReplace: (target: ReplaceTarget) => void
  readonly onCancelReplace: () => void
  readonly onInvalidDrop: (reason: string) => void
  // Opens the member picker for one Context Filters chip. Optional so existing callers/
  // tests that never exercise the member picker keep compiling unchanged.
  readonly onEditFilter?: (objectId: string) => void
  // Handles a member dragged from the Model Explorer onto Context Filters (the drag
  // equivalent of double-click/Enter on a member row). Optional for the same reason as
  // onEditFilter.
  readonly onAddMember?: (objectId: string, member: MemberValue, dataType: string) => void
  // Multi-selection drops (Model Explorer Ctrl/Shift+click). Each is applied as one
  // undoable gesture by the caller, not one per item.
  readonly onAddMany?: (axis: AxisName, objectIds: readonly string[]) => void
  readonly onAddHierarchy?: (axis: AxisName, hierarchy: { readonly caption: string; readonly objectIds: readonly string[] }) => void
  readonly onAddMembers?: (objectId: string, members: readonly MemberValue[], dataType: string) => void
}

// "Field: value" / "Field: N selected" per docs/ux/INTERACTIONS.md "Context filters".
// Returns null for an "All" (no values) filter, which chips render with no summary.
function filterSummaryFor(item: FilterAxisItem): string | null {
  if (item.values.length === 0) return null
  const prefix = item.mode === "exclude" ? "Not " : ""
  return item.values.length === 1 ? `${prefix}${item.values[0].caption}` : `${prefix}${item.values.length} selected`
}

function moveTargetsForAxis(axis: AxisName) {
  return (kind: ShelfChipData["kind"]): readonly AxisName[] => {
    if ((kind !== "column" && kind !== "level") || axis === "filters") return []
    return (["rows", "columns"] as const).filter((candidate) => candidate !== axis)
  }
}

// The active label sort on `axis` targeting `objectId` (a Rows/Columns field chip sorted
// by its own value), if any -- drives ShelfChip's sort-state indicator per
// docs/ux/INTERACTIONS.md "Chips show ... sort state".
function labelSortIndicator(
  definition: AnalysisDefinition,
  axis: SortableAxis,
  objectId: string,
): "asc" | "desc" | null {
  const sort = definition.sorts.find((s) => s.target === axis && s.by === objectId)
  return sort ? sort.direction : null
}

// The active sort direction when this Measures chip's own measure is the `by` target of
// any axis's current sort (a sort-by-measure set from the analysis settings panel, not a
// Rows/Columns field's own label sort) -- drives ShelfChip's sort-state indicator for a
// Measures shelf chip the same way labelSortIndicator drives it for a Rows/Columns field
// chip, per docs/ux/INTERACTIONS.md "Chips show ... sort state". Per "One active sort per
// axis in the UI" (docs/architecture/ANALYSIS_STATE.md design decisions), at most two
// sorts ever exist (one per axis); if both happen to target the same measure with
// different directions, the first match (rows before columns, per definition.sorts'
// construction order) wins -- a chip shows one glyph, not two.
function measureSortIndicator(definition: AnalysisDefinition, objectId: string): "asc" | "desc" | null {
  const sort = definition.sorts.find((s) => s.by === objectId)
  return sort ? sort.direction : null
}

// Quick sort actions for a Rows/Columns field chip: sort this axis by this field's own
// label, ascending or descending, or clear the axis's current sort if it targets this
// field. Sorting by a measure (any axis, any measure) is available from the analysis
// settings panel, which can see every measure and both axes at once.
function sortMenuItemsForAxisField(
  definition: AnalysisDefinition,
  axis: SortableAxis,
  objectId: string,
  dispatchCommand: (command: AnalysisCommand) => void,
): ActionMenuItem[] {
  const activeDirection = labelSortIndicator(definition, axis, objectId)
  return [
    {
      key: "sort-asc",
      label: "Sort ascending",
      disabled: activeDirection === "asc",
      onSelect: () => dispatchCommand({ type: "ChangeSort", target: axis, by: objectId, direction: "asc" }),
    },
    {
      key: "sort-desc",
      label: "Sort descending",
      disabled: activeDirection === "desc",
      onSelect: () => dispatchCommand({ type: "ChangeSort", target: axis, by: objectId, direction: "desc" }),
    },
    ...(activeDirection
      ? [{ key: "clear-sort", label: "Clear sort", onSelect: () => dispatchCommand({ type: "ClearSort", target: axis }) }]
      : []),
  ]
}

export function AxisShelves(props: AxisShelvesProps) {
  const {
    definition,
    describe,
    dispatchCommand,
    replaceTarget,
    onArmReplace,
    onCancelReplace,
    onInvalidDrop,
    onEditFilter,
    onAddMember,
    onAddMany,
    onAddHierarchy,
    onAddMembers,
  } = props

  const toChipData = (objectId: string): ShelfChipData => {
    const leaf = describe(objectId)
    return leaf
      ? { objectId, caption: leaf.caption, kind: leaf.kind, tableName: leaf.tableName }
      : { objectId, caption: objectId, kind: "unknown", tableName: null }
  }

  const toSortableChipData = (axis: SortableAxis) => (objectId: string): ShelfChipData => ({
    ...toChipData(objectId),
    sortIndicator: labelSortIndicator(definition, axis, objectId),
  })

  const shelves: readonly { axis: AxisName; title: string; instructions: string; items: readonly ShelfChipData[] }[] = [
    { axis: "rows", title: "Rows", instructions: "Drag a column here, or use Add to Rows from Model Explorer.", items: definition.rows.map((i) => toSortableChipData("rows")(i.objectId)) },
    { axis: "columns", title: "Columns", instructions: "Drag a column here, or use Add to Columns from Model Explorer.", items: definition.columns.map((i) => toSortableChipData("columns")(i.objectId)) },
    {
      axis: "filters",
      title: "Context Filters",
      instructions: "Drag a column here to filter, or use Add to Context Filters.",
      items: definition.filters.map((i) => ({ ...toChipData(i.objectId), filterSummary: filterSummaryFor(i) })),
    },
    {
      axis: "measures",
      title: "Measures",
      instructions: "Drag a measure here, or use Add to Measures from Model Explorer.",
      items: definition.measures.map((i) => ({
        ...toChipData(i.objectId),
        sortIndicator: measureSortIndicator(definition, i.objectId),
      })),
    },
  ]

  const extraMenuItemsFor = (axis: AxisName) =>
    axis === "rows" || axis === "columns"
      ? (item: ShelfChipData) => sortMenuItemsForAxisField(definition, axis, item.objectId, dispatchCommand)
      : undefined

  return (
    <div className="axis-shelves" aria-label="Axis shelves">
      {shelves.map((shelf) => (
        <Shelf
          key={shelf.axis}
          axis={shelf.axis}
          title={shelf.title}
          instructions={shelf.instructions}
          items={shelf.items}
          moveTargetsFor={moveTargetsForAxis(shelf.axis)}
          replaceArmedObjectId={replaceTarget && replaceTarget.axis === shelf.axis ? replaceTarget.objectId : null}
          onAdd={(objectId) => dispatchCommand({ type: "AddAxisItem", axis: shelf.axis, objectId })}
          onMove={(objectId, fromAxis) => dispatchCommand({ type: "MoveAxisItem", fromAxis, toAxis: shelf.axis, objectId })}
          onRemove={(objectId) => dispatchCommand({ type: "RemoveAxisItem", axis: shelf.axis, objectId })}
          onReorder={(objectId, delta) => {
            const currentIndex = shelf.items.findIndex((item) => item.objectId === objectId)
            if (currentIndex === -1) return
            dispatchCommand({ type: "ReorderAxisItem", axis: shelf.axis, objectId, toIndex: currentIndex + delta })
          }}
          onMoveToAxis={(objectId, toAxis) => dispatchCommand({ type: "MoveAxisItem", fromAxis: shelf.axis, toAxis, objectId })}
          onArmReplace={(objectId) => onArmReplace({ axis: shelf.axis, objectId })}
          onCancelReplace={onCancelReplace}
          onInvalidDrop={onInvalidDrop}
          onEditFilter={shelf.axis === "filters" ? onEditFilter : undefined}
          onAddMember={shelf.axis === "filters" ? onAddMember : undefined}
          onAddMany={onAddMany ? (objectIds) => onAddMany(shelf.axis, objectIds) : undefined}
          onAddHierarchy={onAddHierarchy ? (hierarchy) => onAddHierarchy(shelf.axis, hierarchy) : undefined}
          onAddMembers={shelf.axis === "filters" ? onAddMembers : undefined}
          extraMenuItemsFor={extraMenuItemsFor(shelf.axis)}
        />
      ))}
    </div>
  )
}
