// One axis shelf (Rows/Columns/Context Filters/Measures). Accepts pointer drag-and-drop
// from the explorer and other shelves, and exposes the same actions via ShelfChip's
// keyboard-accessible menu (docs/ux/INTERACTIONS.md "Axis shelves").

import type { AxisName } from "../../state/analysisState"
import type { MemberValue } from "../../api/types"
import type { ActionMenuItem } from "../common/ActionMenu"
import { ShelfChip, type ShelfChipData } from "./ShelfChip"

export interface ExplorerDragPayload {
  readonly objectId: string
  readonly kind: string
}

// A dragged member row from the Model Explorer (docs/ux/INTERACTIONS.md "Selecting a
// member adds the column/level to Context Filters"). Drag is the pointer equivalent of
// that same double-click/Enter action, so it only lands on the filters axis.
export interface ExplorerMemberDragPayload {
  readonly objectId: string
  readonly member: MemberValue
  readonly dataType: string
}

// Multi-selection drags (Model Explorer Ctrl/Shift+click). Written ALONGSIDE the
// single-item payloads above, never instead of them, so a drop handler that only knows
// the single format still receives the row actually under the pointer.
export interface ExplorerBatchDragPayload {
  readonly objectId: string
  readonly kind: string
}

export interface ExplorerMemberBatchDragPayload {
  readonly objectId: string
  readonly members: readonly MemberValue[]
  readonly dataType: string
}

export interface ShelfDragPayload {
  readonly objectId: string
  readonly fromAxis: AxisName
}

export interface ShelfProps {
  readonly axis: AxisName
  readonly title: string
  readonly instructions: string
  readonly items: readonly ShelfChipData[]
  readonly moveTargetsFor: (kind: ShelfChipData["kind"]) => readonly AxisName[]
  readonly replaceArmedObjectId: string | null
  readonly onAdd: (objectId: string) => void
  readonly onMove: (objectId: string, fromAxis: AxisName) => void
  readonly onRemove: (objectId: string) => void
  readonly onReorder: (objectId: string, delta: 1 | -1) => void
  readonly onMoveToAxis: (objectId: string, toAxis: AxisName) => void
  readonly onArmReplace: (objectId: string) => void
  readonly onCancelReplace: () => void
  readonly onInvalidDrop: (reason: string) => void
  // Batch equivalents of onAdd/onAddMember for a multi-selection drag. Optional: without
  // them a batch drop degrades to adding just the row under the pointer, never nothing.
  readonly onAddMany?: (objectIds: readonly string[]) => void
  readonly onAddMembers?: (objectId: string, members: readonly MemberValue[], dataType: string) => void
  // Only meaningful for the filters axis; Shelf passes it straight through per chip.
  readonly onEditFilter?: (objectId: string) => void
  // Handles a dragged member (docs/ux/INTERACTIONS.md "Selecting a member adds the
  // column/level to Context Filters"). Only wired for the filters axis; a member dropped
  // on any other axis is an invalid drop.
  readonly onAddMember?: (objectId: string, member: MemberValue, dataType: string) => void
  // Per-chip extra actions (sort/Top-Bottom-N shortcuts); undefined for shelves with none.
  readonly extraMenuItemsFor?: (item: ShelfChipData) => readonly ActionMenuItem[]
}

const EXPLORER_MIME = "application/x-ssas-object"
const SHELF_MIME = "application/x-ssas-shelf-item"
const MEMBER_MIME = "application/x-ssas-member"
const EXPLORER_BATCH_MIME = "application/x-ssas-object-batch"
const MEMBER_BATCH_MIME = "application/x-ssas-member-batch"

export function Shelf(props: ShelfProps) {
  const {
    axis,
    title,
    instructions,
    items,
    moveTargetsFor,
    replaceArmedObjectId,
    onAdd,
    onMove,
    onRemove,
    onReorder,
    onMoveToAxis,
    onArmReplace,
    onCancelReplace,
    onInvalidDrop,
    onEditFilter,
    onAddMember,
    onAddMany,
    onAddMembers,
    extraMenuItemsFor,
  } = props

  const handleDrop = (event: React.DragEvent<HTMLDivElement>) => {
    event.preventDefault()
    const shelfPayload = event.dataTransfer.getData(SHELF_MIME)
    if (shelfPayload) {
      try {
        const parsed = JSON.parse(shelfPayload) as ShelfDragPayload
        onMove(parsed.objectId, parsed.fromAxis)
      } catch {
        onInvalidDrop("Could not read the dropped item.")
      }
      return
    }
    // Member drags, single or batch. The axis check happens BEFORE choosing which payload
    // to read, because the rule is identical for both ("values only ever land on Context
    // Filters") -- gating the batch branch on the batch handler instead would let a
    // multi-value drag onto Rows/Columns/Measures fall through every branch and be
    // silently ignored, where a single-value drag correctly reports why it was refused.
    const memberBatchPayload = event.dataTransfer.getData(MEMBER_BATCH_MIME)
    const memberPayload = event.dataTransfer.getData(MEMBER_MIME)
    if (memberBatchPayload || memberPayload) {
      if (axis !== "filters") {
        onInvalidDrop("Values can only be dropped on Context Filters.")
        return
      }
      try {
        // A multi-selection drag writes BOTH payloads; the batch is the one that reflects
        // what the user actually selected, so it wins whenever a handler exists for it.
        if (memberBatchPayload && onAddMembers) {
          const parsed = JSON.parse(memberBatchPayload) as ExplorerMemberBatchDragPayload
          onAddMembers(parsed.objectId, parsed.members, parsed.dataType)
        } else if (memberPayload && onAddMember) {
          const parsed = JSON.parse(memberPayload) as ExplorerMemberDragPayload
          onAddMember(parsed.objectId, parsed.member, parsed.dataType)
        } else {
          onInvalidDrop("Values can only be dropped on Context Filters.")
        }
      } catch {
        onInvalidDrop("Could not read the dropped item.")
      }
      return
    }
    const explorerBatchPayload = onAddMany ? event.dataTransfer.getData(EXPLORER_BATCH_MIME) : ""
    if (explorerBatchPayload) {
      try {
        const parsed = JSON.parse(explorerBatchPayload) as readonly ExplorerBatchDragPayload[]
        onAddMany!(parsed.map((item) => item.objectId))
      } catch {
        onInvalidDrop("Could not read the dropped items.")
      }
      return
    }
    const explorerPayload = event.dataTransfer.getData(EXPLORER_MIME)
    if (explorerPayload) {
      try {
        const parsed = JSON.parse(explorerPayload) as ExplorerDragPayload
        onAdd(parsed.objectId)
      } catch {
        onInvalidDrop("Could not read the dropped item.")
      }
    }
  }

  return (
    <div
      className={`shelf shelf--${axis}${items.length > 0 ? " shelf--active" : ""}`}
      onDragOver={(event) => event.preventDefault()}
      onDrop={handleDrop}
      aria-labelledby={`shelf-${axis}-heading`}
    >
      <h3 id={`shelf-${axis}-heading`}>
        {title}
        {items.length > 0 && (
          // aria-hidden keeps the heading's accessible name exactly the shelf title; the
          // chips themselves already convey the count to assistive tech via the list role.
          <span className="shelf__count" aria-hidden="true">
            {items.length}
          </span>
        )}
      </h3>
      {items.length === 0 ? (
        <p className="shelf__empty">{instructions}</p>
      ) : (
        <div role="list" className="shelf__items" aria-label={title}>
          {items.map((item, index) => (
            <ShelfChip
              key={item.objectId}
              axis={axis}
              item={item}
              index={index}
              count={items.length}
              moveTargets={moveTargetsFor(item.kind)}
              isReplaceArmed={replaceArmedObjectId === item.objectId}
              onRemove={() => onRemove(item.objectId)}
              onReorder={(delta) => onReorder(item.objectId, delta)}
              onMoveToAxis={(toAxis) => onMoveToAxis(item.objectId, toAxis)}
              onArmReplace={() => onArmReplace(item.objectId)}
              onCancelReplace={onCancelReplace}
              onEditFilter={onEditFilter ? () => onEditFilter(item.objectId) : undefined}
              extraMenuItems={extraMenuItemsFor?.(item)}
              onDragStart={(event) => {
                event.dataTransfer.effectAllowed = "move"
                const payload: ShelfDragPayload = { objectId: item.objectId, fromAxis: axis }
                event.dataTransfer.setData(SHELF_MIME, JSON.stringify(payload))
              }}
            />
          ))}
        </div>
      )}
    </div>
  )
}
