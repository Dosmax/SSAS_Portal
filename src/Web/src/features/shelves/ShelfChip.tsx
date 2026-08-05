// One axis-shelf chip. Contract: docs/ux/INTERACTIONS.md "Axis shelves" - chips show
// caption, object icon/type, and a remove action; reorder, move, and replace all have
// keyboard equivalents (docs/ux/ACCESSIBILITY.md).

import type { AxisName, ExplorerObjectKind } from "../../state/analysisState"
import { ActionMenu, type ActionMenuItem } from "../common/ActionMenu"

export interface ShelfChipData {
  readonly objectId: string
  readonly caption: string
  readonly kind: ExplorerObjectKind | "unknown"
  readonly tableName: string | null
  // "Field: value" / "Field: N selected" per docs/ux/INTERACTIONS.md "Context filters".
  // Only set for chips on the filters axis; undefined/null elsewhere.
  readonly filterSummary?: string | null
  // Current sort direction when this chip is the active sort's `by`: a Rows/Columns field
  // chip's own label sort (see AxisShelves.labelSortIndicator) or a Measures chip's
  // sort-by-measure on either axis (see AxisShelves.measureSortIndicator). Renders as a
  // small arrow, per docs/ux/INTERACTIONS.md "Chips show ... sort state".
  readonly sortIndicator?: "asc" | "desc" | null
}

export interface ShelfChipProps {
  readonly axis: AxisName
  readonly item: ShelfChipData
  readonly index: number
  readonly count: number
  readonly moveTargets: readonly AxisName[]
  readonly isReplaceArmed: boolean
  readonly onRemove: () => void
  readonly onReorder: (delta: 1 | -1) => void
  readonly onMoveToAxis: (axis: AxisName) => void
  readonly onArmReplace: () => void
  readonly onCancelReplace: () => void
  readonly onDragStart: (event: React.DragEvent<HTMLDivElement>) => void
  // Only provided for chips on the filters axis; opens the member picker for this field.
  readonly onEditFilter?: () => void
  // Additional per-chip actions (sort/Top-Bottom-N shortcuts) inserted before "Replace
  // with..."/"Remove". Empty/undefined for chips with no extra actions.
  readonly extraMenuItems?: readonly ActionMenuItem[]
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

export function ShelfChip(props: ShelfChipProps) {
  const {
    axis,
    item,
    index,
    count,
    moveTargets,
    isReplaceArmed,
    onRemove,
    onReorder,
    onMoveToAxis,
    onArmReplace,
    onCancelReplace,
    onDragStart,
    onEditFilter,
  } = props

  const items: ActionMenuItem[] = [
    ...(onEditFilter ? [{ key: "edit-filter", label: "Edit filter…", onSelect: onEditFilter }] : []),
    ...moveTargets.map((target) => ({
      key: `move-${target}`,
      label: `Move to ${axisLabel(target)}`,
      onSelect: () => onMoveToAxis(target),
    })),
    ...(props.extraMenuItems ?? []),
    { key: "replace", label: isReplaceArmed ? "Cancel replace" : "Replace with…", onSelect: isReplaceArmed ? onCancelReplace : onArmReplace },
    { key: "remove", label: "Remove", onSelect: onRemove },
  ]

  const sortSuffix = item.sortIndicator ? `, sorted ${item.sortIndicator === "asc" ? "ascending" : "descending"}` : ""
  const accessibleName = `${item.caption}, ${item.kind}, position ${index + 1} of ${count} on ${axisLabel(axis)}${sortSuffix}${isReplaceArmed ? ", replace armed" : ""}`

  return (
    <div
      id={`shelf-chip-${axis}-${item.objectId}`}
      className={`shelf-chip${isReplaceArmed ? " shelf-chip--replace-armed" : ""}`}
      role="listitem"
      aria-label={accessibleName}
      draggable
      onDragStart={onDragStart}
      onKeyDown={(event) => {
        if (event.key === "Delete" || event.key === "Backspace") {
          event.preventDefault()
          onRemove()
        } else if (event.altKey && event.key === "ArrowLeft") {
          event.preventDefault()
          onReorder(-1)
        } else if (event.altKey && event.key === "ArrowRight") {
          event.preventDefault()
          onReorder(1)
        } else if (event.key === "Escape" && isReplaceArmed) {
          event.preventDefault()
          onCancelReplace()
        }
      }}
      tabIndex={0}
    >
      <span className="shelf-chip__caption">{item.caption}</span>
      {item.sortIndicator && (
        <span className="shelf-chip__sort-indicator" aria-hidden="true">
          {item.sortIndicator === "asc" ? "▲" : "▼"}
        </span>
      )}
      {item.filterSummary && <span className="shelf-chip__filter-summary">{item.filterSummary}</span>}
      <span className="shelf-chip__type">{item.kind}</span>
      <button type="button" className="shelf-chip__remove" aria-label={`Remove ${item.caption} from ${axisLabel(axis)}`} onClick={onRemove}>
        <span aria-hidden="true">×</span>
      </button>
      <ActionMenu label={`More actions for ${item.caption}`} items={items} />
    </div>
  )
}
