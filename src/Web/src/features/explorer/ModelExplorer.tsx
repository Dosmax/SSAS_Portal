// Model Explorer: search and browse security-scoped semantic objects, insert by
// pointer (double-click, drag) or keyboard (Enter, per-object action menu). A column
// (never a measure) can also expand to browse its member values -- reusing the same
// bounded/lazy/paged POST /members/search path (via useMemberSearch) the Context Filters
// member picker uses, one column expanded at a time -- and selecting a member adds the
// column to Context Filters with that value appended.
// Contract: docs/ux/INTERACTIONS.md "Model Explorer", docs/ux/ACCESSIBILITY.md.

import { Fragment, useEffect, useMemo, useRef, useState } from "react"
import type { MemberValue } from "../../api/types"
import type { AxisName, ExplorerObjectKind } from "../../state/analysisState"
import { defaultAxisFor } from "../../state/analysisState"
import type { ExplorerHierarchyNode, ExplorerIndex, ExplorerLeaf, ExplorerTableNode } from "../../state/metadataIndex"
import { searchExplorerIndex } from "../../state/metadataIndex"
import { MEMBER_SEARCH_HARD_CAP, useMemberSearch } from "../../state/useMemberSearch"
import type { MetadataStatus } from "../../state/useModelMetadata"
import { ActionMenu } from "../common/ActionMenu"
import { useWindowedList } from "./useWindowedList"

export interface ReplaceTarget {
  readonly axis: AxisName
  readonly objectId: string
}

export interface ModelExplorerProps {
  readonly index: ExplorerIndex | null
  readonly status: MetadataStatus
  readonly errorMessage: string | null
  readonly onInsert: (axis: AxisName, objectId: string) => void
  readonly replaceTarget: ReplaceTarget | null
  readonly onReplace: (objectId: string) => void
  readonly onCancelReplace: () => void
  readonly onDescribe: (leaf: ExplorerLeaf) => void
  readonly onInsertMember: (objectId: string, member: MemberValue, dataType: string) => void
  // Multi-selection batch inserts. Optional: when a caller does not provide them, the
  // selection UI falls back to looping the single-item callbacks above, which stays
  // correct but costs one undo step per item.
  readonly onInsertMany?: (items: readonly { readonly axis: AxisName; readonly objectId: string }[]) => void
  readonly onInsertMembers?: (objectId: string, members: readonly MemberValue[], dataType: string) => void
  // A whole hierarchy inserted in one gesture (drag, or its row menu's Add to Rows/
  // Columns). Optional: without it the hierarchy row still drags, and the shelf falls back
  // to its plain batch insert, which loses only the deep-hierarchy handling.
  readonly onInsertHierarchy?: (
    axis: AxisName,
    hierarchy: { readonly caption: string; readonly objectIds: readonly string[] },
  ) => void
}

// Multi-selection (Ctrl/Cmd+click, Shift+click range, Space, Shift+Arrow) over the rows a
// user can actually insert. Selection is homogeneous by family: semantic objects
// (column/measure/level leaves) and member values have completely different drop
// semantics -- an object inserts onto any eligible shelf, a member only ever appends a
// value to Context Filters -- so selecting across the two would make a drop ambiguous.
// Picking a row of the other family starts a fresh selection instead of mixing.
type SelectionFamily = "object" | "member"

interface ExplorerSelection {
  readonly family: SelectionFamily
  readonly keys: ReadonlySet<string>
  // Where a Shift+click / Shift+Arrow range starts from. Null once the anchor row leaves
  // the tree (a collapsed table, a changed search).
  readonly anchorKey: string | null
}

const EMPTY_SELECTION: ExplorerSelection = { family: "object", keys: new Set(), anchorKey: null }

// A column leaf OR a level leaf (TASK-0017) pushes the "member-*" row kinds below, and
// only when it is the single currently-expanded leaf (ModelExplorer.expandedMember) -- see
// the module doc comment and docs/ux/INTERACTIONS.md "Model Explorer". A level leaf's
// member browsing is driven by its UNDERLYING COLUMN's own object ID
// (leaf.memberSearchObjectId), reusing the exact same POST /members/search path a column
// leaf uses -- ColumnAuthorization/MembersController have no concept of levels. Each
// variant renders at the same ROW_HEIGHT as every other row so useWindowedList's
// uniform-row-height virtualization stays correct. The member-search <input> row is
// deliberately NOT one of these kinds: a real <input> commonly renders taller than
// ROW_HEIGHT (browser UA padding/border), so it is rendered as static JSX right after the
// expanded leaf's own row, outside the windowed/virtualized `rows` array entirely --
// mirroring MemberPicker.tsx, which keeps its search input and status line outside its
// windowed member list too.
//
// Tree depth (aria-level): Table(1) > Column/Measure leaf or Hierarchy(2) > Level leaf(3)
// or column-leaf's own members(3) > level-leaf's own members(4).
type FlatRow =
  | { readonly kind: "table"; readonly table: ExplorerTableNode; readonly expanded: boolean }
  | { readonly kind: "leaf"; readonly leaf: ExplorerLeaf; readonly tableCaption: string }
  | { readonly kind: "hierarchy"; readonly hierarchy: ExplorerHierarchyNode; readonly tableCaption: string; readonly expanded: boolean }
  | { readonly kind: "level"; readonly leaf: ExplorerLeaf; readonly hierarchyCaption: string }
  | { readonly kind: "member-status"; readonly objectId: string; readonly text: string; readonly ariaLevel: 3 | 4 }
  | { readonly kind: "member"; readonly objectId: string; readonly leafCaption: string; readonly member: MemberValue; readonly ariaLevel: 3 | 4 }
  | { readonly kind: "member-load-more"; readonly objectId: string; readonly ariaLevel: 3 | 4 }
  | { readonly kind: "member-capped"; readonly objectId: string; readonly ariaLevel: 3 | 4 }

const ROW_HEIGHT = 32

function eligibleAxesFor(kind: ExplorerObjectKind): readonly AxisName[] {
  return kind === "measure" ? ["measures"] : ["rows", "columns", "filters"]
}

// Where a WHOLE hierarchy can go. Narrower than eligibleAxesFor("level") on purpose: an
// individual level is an ordinary field and can also filter, but a hierarchy is an ordered
// drill path, which only means something as axis nesting.
const HIERARCHY_AXES: readonly AxisName[] = ["rows", "columns"]

// Outermost level first -- the axis nesting order IS the hierarchy's own level order, so
// this must never be sorted or deduplicated here.
function hierarchyDragPayload(hierarchy: ExplorerHierarchyNode): {
  readonly caption: string
  readonly objectIds: readonly string[]
} {
  return { caption: hierarchy.caption, objectIds: hierarchy.levels.map((level) => level.objectId) }
}

// Narrows the tree to one kind of object. Complements the free-text search above it:
// search answers "where is the field called X", this answers "show me only the measures".
type KindFilter = "all" | "columns" | "measures" | "hierarchies"

const KIND_FILTERS: readonly { readonly value: KindFilter; readonly label: string }[] = [
  { value: "all", label: "All" },
  { value: "columns", label: "Columns" },
  { value: "measures", label: "Measures" },
  { value: "hierarchies", label: "Hierarchies" },
]

// Inline SVG so the icon carries no external asset and inherits color from its class
// (.claude/rules/design-system.md: no external assets, tokens-only color). aria-hidden
// throughout: every row already has a text caption and an aria-label naming its kind, so
// the icon is decoration, never the only carrier of meaning.
function FolderIcon({ className }: { readonly className: string }) {
  return (
    <svg className={className} viewBox="0 0 16 16" width="14" height="14" aria-hidden="true" focusable="false">
      <path
        d="M1.5 3.5A1.5 1.5 0 0 1 3 2h3.2c.5 0 .97.25 1.25.66l.6.84H13a1.5 1.5 0 0 1 1.5 1.5v7A1.5 1.5 0 0 1 13 13.5H3A1.5 1.5 0 0 1 1.5 12z"
        fill="currentColor"
        opacity="0.22"
      />
      <path
        d="M1.5 3.5A1.5 1.5 0 0 1 3 2h3.2c.5 0 .97.25 1.25.66l.6.84H13a1.5 1.5 0 0 1 1.5 1.5v7A1.5 1.5 0 0 1 13 13.5H3A1.5 1.5 0 0 1 1.5 12z"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.2"
      />
    </svg>
  )
}

// Only rows that represent something insertable take part in selection: leaf/level
// (semantic objects) and member (filter values). Tables and hierarchies are containers
// whose click already toggles expansion, and the member status/load-more rows are not
// insertable at all.
function selectionFamilyOf(row: FlatRow): SelectionFamily | null {
  if (row.kind === "leaf" || row.kind === "level") return "object"
  if (row.kind === "member") return "member"
  return null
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

function rowKey(row: FlatRow): string {
  switch (row.kind) {
    case "table":
      return row.table.id
    case "leaf":
      return row.leaf.objectId
    case "hierarchy":
      return row.hierarchy.id
    case "level":
      return row.leaf.objectId
    case "member-status":
      return `${row.objectId}::member-status`
    case "member":
      return `${row.objectId}::member::${row.member.key}`
    case "member-load-more":
      return `${row.objectId}::member-load-more`
    case "member-capped":
      return `${row.objectId}::member-capped`
  }
}

export function ModelExplorer(props: ModelExplorerProps) {
  const {
    index,
    status,
    errorMessage,
    onInsert,
    replaceTarget,
    onReplace,
    onCancelReplace,
    onDescribe,
    onInsertMember,
    onInsertMany,
    onInsertMembers,
    onInsertHierarchy,
  } = props
  const [query, setQuery] = useState("")
  const [kindFilter, setKindFilter] = useState<KindFilter>("all")
  const [expanded, setExpanded] = useState<ReadonlySet<string>>(new Set())
  const [expandedHierarchies, setExpandedHierarchies] = useState<ReadonlySet<string>>(new Set())
  // Single expanded-member-browsing target: deliberately not a Set. useMemberSearch is
  // built for exactly one live target at a time (mirroring MemberPicker.tsx's one hook
  // instance per open dialog); expanding leaf B collapses leaf A. See module doc comment
  // and docs/ux/INTERACTIONS.md "Model Explorer". `leafObjectId` is the row that's
  // visually expanded (a column's own ID, or a level's own ID); `searchObjectId` is what
  // actually drives useMemberSearch -- the SAME value for a column leaf, but the
  // UNDERLYING COLUMN's own ID for a level leaf (TASK-0017), so two different leaves can
  // legitimately share one searchObjectId without becoming ambiguous about which leaf is
  // expanded.
  const [expandedMember, setExpandedMember] = useState<{ leafObjectId: string; searchObjectId: string } | null>(null)
  const [memberSearchText, setMemberSearchText] = useState("")
  const [selection, setSelection] = useState<ExplorerSelection>(EMPTY_SELECTION)
  const rowRefs = useRef<Record<string, HTMLElement | null>>({})

  const memberSearch = useMemberSearch(index?.modelId ?? null, expandedMember?.searchObjectId ?? null)

  // useMemberSearch resets its status/members via a passive effect that only commits one
  // render AFTER its target objectId changes (its reset runs in a useEffect, not
  // synchronously with the state update that retargets it). So for exactly one render right
  // after switching the expanded leaf, memberSearch.members/status/dataType still belong
  // to the PREVIOUS leaf. Track, synchronously in the render body (not an effect), which
  // search target the currently-held memberSearch state was last confirmed current for, by
  // comparing against the previous render's target before overwriting it.
  // See docs/ux/INTERACTIONS.md "Model Explorer" and the member-browsing review fix log.
  const lastMemberDataSearchIdRef = useRef<string | null>(null)
  const isMemberDataCurrent = lastMemberDataSearchIdRef.current === (expandedMember?.searchObjectId ?? null)
  lastMemberDataSearchIdRef.current = expandedMember?.searchObjectId ?? null

  useEffect(() => {
    setMemberSearchText("")
  }, [expandedMember?.leafObjectId])

  const filtered = useMemo(() => (index ? searchExplorerIndex(index, query) : null), [index, query])

  const rows: FlatRow[] = useMemo(() => {
    if (!filtered) return []
    const result: FlatRow[] = []
    // While memberSearch's state doesn't yet correspond to the expanded leaf's own search
    // target (see isMemberDataCurrent above), treat it as "loading" rather than showing
    // the previous leaf's stale members under the newly-expanded leaf.
    const status = isMemberDataCurrent ? memberSearch.status : "loading"
    const members = isMemberDataCurrent ? memberSearch.members : []
    const hasMore = isMemberDataCurrent && memberSearch.hasMore
    const capped = isMemberDataCurrent && memberSearch.capped

    const pushMemberRows = (leaf: ExplorerLeaf, ariaLevel: 3 | 4) => {
      if (leaf.objectId !== expandedMember?.leafObjectId) return
      // Member rows carry the SEARCH target's object ID (the underlying column's own ID
      // for a level leaf, per TASK-0017 -- same value as leaf.objectId for a column leaf),
      // since that is both what useMemberSearch actually queried and what a resulting
      // ApplyFilter/onInsertMember should key its filter to -- never a level:: ID, which
      // ColumnAuthorization/MembersController have no concept of.
      const objectId = expandedMember.searchObjectId
      if (status === "loading") {
        result.push({ kind: "member-status", objectId, text: "Loading values…", ariaLevel })
      } else if (status === "error") {
        result.push({ kind: "member-status", objectId, text: "Could not load values.", ariaLevel })
      } else if (status === "ready" && members.length === 0) {
        result.push({ kind: "member-status", objectId, text: "No matching values.", ariaLevel })
      }
      for (const member of members) {
        result.push({ kind: "member", objectId, leafCaption: leaf.caption, member, ariaLevel })
      }
      if (hasMore) {
        result.push({ kind: "member-load-more", objectId, ariaLevel })
      } else if (capped) {
        result.push({ kind: "member-capped", objectId, ariaLevel })
      }
    }

    // The kind filter narrows what each table contributes; a table left with nothing is
    // dropped entirely rather than rendered as an empty expandable node.
    const showColumns = kindFilter === "all" || kindFilter === "columns"
    const showMeasures = kindFilter === "all" || kindFilter === "measures"
    const showHierarchies = kindFilter === "all" || kindFilter === "hierarchies"

    for (const table of filtered.tables) {
      const columns = showColumns ? table.columns : []
      const measures = showMeasures ? table.measures : []
      const hierarchies = showHierarchies ? table.hierarchies : []
      if (columns.length === 0 && measures.length === 0 && hierarchies.length === 0) continue

      const isExpanded = expanded.has(table.id) || query.trim().length > 0 || kindFilter !== "all"
      result.push({ kind: "table", table, expanded: isExpanded })
      if (isExpanded) {
        for (const leaf of columns) {
          result.push({ kind: "leaf", leaf, tableCaption: table.caption })
          if (leaf.kind === "column") pushMemberRows(leaf, 3)
        }
        for (const leaf of measures) result.push({ kind: "leaf", leaf, tableCaption: table.caption })
        for (const hierarchy of hierarchies) {
          const isHierarchyExpanded = expandedHierarchies.has(hierarchy.id) || query.trim().length > 0
          result.push({ kind: "hierarchy", hierarchy, tableCaption: table.caption, expanded: isHierarchyExpanded })
          if (isHierarchyExpanded) {
            for (const leaf of hierarchy.levels) {
              result.push({ kind: "level", leaf, hierarchyCaption: hierarchy.caption })
              pushMemberRows(leaf, 4)
            }
          }
        }
      }
    }
    return result
  }, [
    filtered,
    expanded,
    expandedHierarchies,
    query,
    kindFilter,
    expandedMember,
    isMemberDataCurrent,
    memberSearch.status,
    memberSearch.members,
    memberSearch.hasMore,
    memberSearch.capped,
  ])

  const { containerRef, onScroll, visibleItems, topPadding, bottomPadding } = useWindowedList(rows, {
    itemHeight: ROW_HEIGHT,
    threshold: 60,
  })

  // Rows eligible for selection, in visual order -- the coordinate space Shift+click and
  // Shift+Arrow ranges are computed over.
  const selectableRows = useMemo(
    () => rows.filter((row) => selectionFamilyOf(row) !== null).map((row) => ({ row, key: rowKey(row) })),
    [rows],
  )

  // Collapsing a table, switching the expanded member column, or changing the search all
  // remove rows from the tree. Selected keys that are no longer visible are dropped, so a
  // later "Add 5 selected" can never insert something the user can no longer see.
  useEffect(() => {
    setSelection((current) => {
      if (current.keys.size === 0) return current
      const visible = new Set(selectableRows.map((entry) => entry.key))
      const kept = [...current.keys].filter((key) => visible.has(key))
      if (kept.length === current.keys.size) return current
      if (kept.length === 0) return EMPTY_SELECTION
      return {
        family: current.family,
        keys: new Set(kept),
        anchorKey: current.anchorKey && visible.has(current.anchorKey) ? current.anchorKey : null,
      }
    })
  }, [selectableRows])

  const selectedRows = useMemo(
    () => selectableRows.filter((entry) => selection.keys.has(entry.key)).map((entry) => entry.row),
    [selectableRows, selection.keys],
  )

  const clearSelection = () => setSelection(EMPTY_SELECTION)

  const selectOnly = (key: string, family: SelectionFamily) =>
    setSelection({ family, keys: new Set([key]), anchorKey: key })

  const toggleInSelection = (key: string, family: SelectionFamily) => {
    setSelection((current) => {
      if (current.family !== family || current.keys.size === 0) {
        return { family, keys: new Set([key]), anchorKey: key }
      }
      const keys = new Set(current.keys)
      if (keys.has(key)) keys.delete(key)
      else keys.add(key)
      if (keys.size === 0) return EMPTY_SELECTION
      return { family, keys, anchorKey: key }
    })
  }

  // Selects every selectable row of the same family between the anchor and `key`. Falls
  // back to a plain single selection when there is no usable anchor.
  const selectRangeTo = (key: string, family: SelectionFamily) => {
    setSelection((current) => {
      const anchorKey = current.family === family ? current.anchorKey : null
      if (!anchorKey) return { family, keys: new Set([key]), anchorKey: key }
      const sameFamily = selectableRows.filter((entry) => selectionFamilyOf(entry.row) === family)
      const from = sameFamily.findIndex((entry) => entry.key === anchorKey)
      const to = sameFamily.findIndex((entry) => entry.key === key)
      if (from === -1 || to === -1) return { family, keys: new Set([key]), anchorKey: key }
      const [start, end] = from <= to ? [from, to] : [to, from]
      return {
        family,
        keys: new Set(sameFamily.slice(start, end + 1).map((entry) => entry.key)),
        // The anchor deliberately stays put, so shrinking/growing a range with repeated
        // Shift+clicks pivots around the row the user first picked.
        anchorKey,
      }
    })
  }

  // A click on a selectable row. Ctrl/Cmd toggles, Shift extends from the anchor, a plain
  // click replaces the selection. Clicks that land on a nested control (the member
  // expand/collapse chevron, the per-row actions menu) are ignored here so those keep
  // their own behavior.
  const handleRowClick = (event: React.MouseEvent, key: string, family: SelectionFamily) => {
    if (event.target instanceof Element && event.target.closest("button")) return
    if (event.ctrlKey || event.metaKey) toggleInSelection(key, family)
    else if (event.shiftKey) selectRangeTo(key, family)
    else selectOnly(key, family)
  }

  const toObjectPayload = (row: FlatRow) =>
    row.kind === "leaf" || row.kind === "level" ? { objectId: row.leaf.objectId, kind: row.leaf.kind } : null

  const toMemberPayload = (row: FlatRow) =>
    row.kind === "member" ? { objectId: row.objectId, member: row.member } : null

  // Axes every selected object may go to. A selection mixing measures with columns/levels
  // has no common axis (measures only ever go to Measures), so the explicit "Add to ..."
  // actions disappear and only the default-shelf action remains -- which routes each item
  // to its own default (measures to Measures, everything else to Rows).
  const selectedObjectKinds = useMemo(
    () => new Set(selectedRows.map((row) => toObjectPayload(row)?.kind).filter((kind): kind is ExplorerObjectKind => !!kind)),
    [selectedRows],
  )

  const commonAxes: readonly AxisName[] =
    selection.family !== "object" || selectedObjectKinds.size === 0
      ? []
      : (["rows", "columns", "filters", "measures"] as const).filter((axis) =>
          [...selectedObjectKinds].every((kind) => eligibleAxesFor(kind).includes(axis)),
        )

  const insertSelectedObjects = (axis: AxisName | "default") => {
    const items = selectedRows
      .map((row) => toObjectPayload(row))
      .filter((payload): payload is { objectId: string; kind: ExplorerObjectKind } => payload !== null)
      .map((payload) => ({ axis: axis === "default" ? defaultAxisFor(payload.kind) : axis, objectId: payload.objectId }))
    if (items.length === 0) return
    if (onInsertMany) onInsertMany(items)
    else for (const item of items) onInsert(item.axis, item.objectId)
    clearSelection()
  }

  const insertSelectedMembers = () => {
    const payloads = selectedRows
      .map((row) => toMemberPayload(row))
      .filter((payload): payload is { objectId: string; member: MemberValue } => payload !== null)
    if (payloads.length === 0) return
    const objectId = payloads[0].objectId
    const members = payloads.map((payload) => payload.member)
    const dataType = memberSearch.dataType ?? "string"
    if (onInsertMembers) onInsertMembers(objectId, members, dataType)
    else for (const member of members) onInsertMember(objectId, member, dataType)
    clearSelection()
  }

  // Writes the drag payload for a selectable row. Dragging a row that is not part of the
  // current selection first makes it the selection (standard file-manager behavior), so
  // what gets dropped always matches what the user sees highlighted. A multi-row drag adds
  // a batch payload ALONGSIDE the existing single-item one, so a drop target that only
  // understands the single format still receives the dragged row.
  const setDragPayload = (event: React.DragEvent, key: string, row: FlatRow) => {
    const family = selectionFamilyOf(row)
    if (!family) return
    event.dataTransfer.effectAllowed = "copy"

    const isInSelection = selection.family === family && selection.keys.has(key)
    if (!isInSelection) selectOnly(key, family)
    const dragged = isInSelection ? selectedRows : [row]

    if (family === "object") {
      const single = toObjectPayload(row)
      if (single) event.dataTransfer.setData("application/x-ssas-object", JSON.stringify(single))
      if (dragged.length > 1) {
        const batch = dragged.map((entry) => toObjectPayload(entry)).filter((payload) => payload !== null)
        event.dataTransfer.setData("application/x-ssas-object-batch", JSON.stringify(batch))
      }
      return
    }

    const dataType = memberSearch.dataType ?? "string"
    const single = toMemberPayload(row)
    if (single) {
      event.dataTransfer.setData("application/x-ssas-member", JSON.stringify({ ...single, dataType }))
    }
    if (dragged.length > 1) {
      const payloads = dragged.map((entry) => toMemberPayload(entry)).filter((payload) => payload !== null)
      event.dataTransfer.setData(
        "application/x-ssas-member-batch",
        JSON.stringify({ objectId: payloads[0]?.objectId ?? single?.objectId, members: payloads.map((p) => p!.member), dataType }),
      )
    }
  }

  // A hierarchy drag carries ONLY its own payload -- deliberately not the object/batch
  // payloads a leaf drag writes. Those mean "insert these fields"; a shelf that accepted
  // both would have no way to tell a hierarchy drop from an ordinary multi-field drop, and
  // would lose the axis restriction and the deep-hierarchy handling that go with it.
  const setHierarchyDragPayload = (event: React.DragEvent, hierarchy: ExplorerHierarchyNode) => {
    event.dataTransfer.effectAllowed = "copy"
    event.dataTransfer.setData("application/x-ssas-hierarchy", JSON.stringify(hierarchyDragPayload(hierarchy)))
  }

  const insertHierarchy = (axis: AxisName, hierarchy: ExplorerHierarchyNode) => {
    const payload = hierarchyDragPayload(hierarchy)
    if (onInsertHierarchy) onInsertHierarchy(axis, payload)
    else if (onInsertMany) onInsertMany(payload.objectIds.map((objectId) => ({ axis, objectId })))
    else for (const objectId of payload.objectIds) onInsert(axis, objectId)
  }

  const toggleTable = (tableId: string) => {
    setExpanded((current) => {
      const next = new Set(current)
      if (next.has(tableId)) next.delete(tableId)
      else next.add(tableId)
      return next
    })
  }

  const toggleHierarchy = (hierarchyId: string) => {
    setExpandedHierarchies((current) => {
      const next = new Set(current)
      if (next.has(hierarchyId)) next.delete(hierarchyId)
      else next.add(hierarchyId)
      return next
    })
  }

  // Toggles member browsing for a column OR level leaf (TASK-0017). A level leaf's search
  // target is its underlying column's own object ID (leaf.memberSearchObjectId), never the
  // level's own ID -- ColumnAuthorization/MembersController have no concept of levels.
  const toggleMemberLeaf = (leaf: ExplorerLeaf) => {
    const searchObjectId = leaf.kind === "level" ? (leaf.memberSearchObjectId ?? leaf.objectId) : leaf.objectId
    setExpandedMember((current) =>
      current?.leafObjectId === leaf.objectId ? null : { leafObjectId: leaf.objectId, searchObjectId },
    )
  }

  const focusRow = (key: string) => rowRefs.current[key]?.focus()

  // member-status and member-capped rows are plain, non-interactive <div role="treeitem">s
  // with no tabIndex and no registered rowRefs entry -- .focus() on one silently no-ops.
  // Skip over them entirely when moving focus, rather than landing on (and getting stuck
  // on) an unreachable target.
  const isFocusableRow = (row: FlatRow) => row.kind !== "member-status" && row.kind !== "member-capped"

  // `extend` is the Shift+Arrow keyboard equivalent of a Shift+click range: focus moves as
  // usual and the selection grows/shrinks to cover everything between the anchor and the
  // newly focused row. When nothing is selected yet, the row focus is leaving becomes the
  // anchor, so the very first Shift+Arrow selects both rows rather than just the new one.
  const moveFocus = (fromKey: string, delta: number, options?: { readonly extend?: boolean }) => {
    const currentIndex = rows.findIndex((row) => rowKey(row) === fromKey)
    if (currentIndex === -1) return
    let nextIndex = currentIndex + delta
    while (nextIndex >= 0 && nextIndex < rows.length && !isFocusableRow(rows[nextIndex])) {
      nextIndex += delta
    }
    if (nextIndex < 0 || nextIndex >= rows.length) return
    const nextRow = rows[nextIndex]
    const nextKey = rowKey(nextRow)
    focusRow(nextKey)
    if (!options?.extend) return
    const family = selectionFamilyOf(nextRow)
    if (!family) return
    if (selection.keys.size === 0 && selectionFamilyOf(rows[currentIndex]) === family) {
      selectOnly(fromKey, family)
    }
    selectRangeTo(nextKey, family)
  }

  // Enter on a row that is part of a multi-selection acts on the WHOLE selection -- the
  // keyboard equivalent of dragging the selection onto a shelf. Otherwise it keeps its
  // original single-row behavior (including replace mode).
  const activateLeaf = (leaf: ExplorerLeaf, key: string) => {
    if (replaceTarget && eligibleAxesFor(leaf.kind).includes(replaceTarget.axis)) {
      onReplace(leaf.objectId)
      return
    }
    if (selection.family === "object" && selection.keys.size > 1 && selection.keys.has(key)) {
      insertSelectedObjects("default")
      return
    }
    onInsert(defaultAxisFor(leaf.kind), leaf.objectId)
  }

  const activateMember = (objectId: string, member: MemberValue, key: string) => {
    if (selection.family === "member" && selection.keys.size > 1 && selection.keys.has(key)) {
      insertSelectedMembers()
      return
    }
    onInsertMember(objectId, member, memberSearch.dataType ?? "string")
  }

  const isLeafMembersExpanded = (leaf: ExplorerLeaf) => expandedMember?.leafObjectId === leaf.objectId

  // Shared member-search <input> row for both a column leaf (ariaLevel 3) and a level leaf
  // (ariaLevel 4) -- see the FlatRow doc comment for why this stays outside the windowed
  // `rows` array.
  const memberSearchInputRow = (leaf: ExplorerLeaf, ariaLevel: 3 | 4) => (
    <div role="treeitem" aria-level={ariaLevel} className="model-explorer__row model-explorer__row--member-search">
      <input
        type="text"
        value={memberSearchText}
        aria-label={`Search ${leaf.caption} values`}
        placeholder={`Search ${leaf.caption}…`}
        onChange={(event) => {
          setMemberSearchText(event.target.value)
          memberSearch.search(event.target.value)
        }}
        onKeyDown={(event) => {
          if (event.key === "ArrowDown") {
            event.preventDefault()
            moveFocus(leaf.objectId, 1)
          } else if (event.key === "ArrowUp") {
            event.preventDefault()
            focusRow(leaf.objectId)
          } else if (event.key === "Escape") {
            event.preventDefault()
            const ownObjectId = leaf.objectId
            setExpandedMember(null)
            focusRow(ownObjectId)
          }
        }}
      />
    </div>
  )

  return (
    <section aria-labelledby="explorer-heading" className="model-explorer">
      <h2 id="explorer-heading">Model Explorer</h2>
      <div className="model-explorer__search">
        <label htmlFor="explorer-search">Search</label>
        <input
          id="explorer-search"
          type="search"
          value={query}
          placeholder="Search tables, columns, measures"
          onChange={(event) => setQuery(event.target.value)}
        />
      </div>

      {/* Kind filter. A radiogroup rather than four toggle buttons: the options are
          mutually exclusive, so this gives arrow-key navigation and a single tab stop for
          free, instead of four separate ones. */}
      <div className="model-explorer__kind-filter" role="radiogroup" aria-label="Filter by object kind">
        {KIND_FILTERS.map((option) => (
          <button
            key={option.value}
            type="button"
            role="radio"
            aria-checked={kindFilter === option.value}
            className={
              "model-explorer__kind-chip" +
              (kindFilter === option.value ? " model-explorer__kind-chip--active" : "")
            }
            onClick={() => setKindFilter(option.value)}
          >
            {option.label}
          </button>
        ))}
      </div>

      {replaceTarget && (
        <div role="status" className="model-explorer__replace-banner">
          <span>
            Replace mode: choose a replacement for {axisLabel(replaceTarget.axis)}, or press Escape.
          </span>
          <button
            type="button"
            onClick={onCancelReplace}
            onKeyDown={(event) => {
              if (event.key === "Escape") onCancelReplace()
            }}
          >
            Cancel replace
          </button>
        </div>
      )}

      {/* Selection action bar: the keyboard/pointer-agnostic equivalent of dragging the
          selection onto a shelf, and the only affordance that states how many rows are
          selected. role="status" so the count is announced as it changes.

          Deliberately only from TWO rows up. Showing it for a single selected row broke
          double-click insertion outright: the first click of the double-click selected the
          row, the bar appeared ABOVE the tree, every row shifted down by the bar's height,
          and the second click landed on a different element -- so the browser never
          completed a dblclick and nothing was ever inserted. A single row also needs no
          bar: double-click and Enter already act on it. */}
      {selection.keys.size >= 2 && (
        <div className="model-explorer__selection-bar">
          <span role="status" className="model-explorer__selection-count">
            {selection.keys.size} selected
          </span>
          {selection.family === "member" ? (
            <button type="button" onClick={insertSelectedMembers}>
              Add to Context Filters
            </button>
          ) : (
            <>
              <button type="button" onClick={() => insertSelectedObjects("default")}>
                Add
              </button>
              {commonAxes.length > 0 && (
                <ActionMenu
                  label={`Add ${selection.keys.size} selected objects to a specific shelf`}
                  items={commonAxes.map((axis) => ({
                    key: axis,
                    label: `Add to ${axisLabel(axis)}`,
                    onSelect: () => insertSelectedObjects(axis),
                  }))}
                />
              )}
            </>
          )}
          <button type="button" className="button--ghost" onClick={clearSelection}>
            Clear
          </button>
        </div>
      )}

      {status === "loading" && <p>Loading metadata…</p>}
      {status === "error" && <p role="alert">Could not load metadata. {errorMessage}</p>}
      {status !== "loading" && status !== "error" && rows.length === 0 && (
        <p>{query ? "No matching objects." : "No visible objects for this model."}</p>
      )}

      {rows.length > 0 && (
        <div
          ref={containerRef}
          onScroll={onScroll}
          className="model-explorer__tree-viewport"
          role="tree"
          aria-label="Model objects"
          aria-multiselectable="true"
        >
          <div style={{ height: topPadding }} aria-hidden="true" />
          {visibleItems.map(({ item: row }) => {
            const key = rowKey(row)
            if (row.kind === "table") {
              return (
                <div
                  key={key}
                  role="treeitem"
                  aria-expanded={row.expanded}
                  aria-level={1}
                  tabIndex={0}
                  ref={(node) => {
                    rowRefs.current[key] = node
                  }}
                  className="model-explorer__row model-explorer__row--table"
                  onClick={() => toggleTable(row.table.id)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter" || event.key === " ") {
                      event.preventDefault()
                      toggleTable(row.table.id)
                    } else if (event.key === "ArrowDown") {
                      event.preventDefault()
                      moveFocus(key, 1)
                    } else if (event.key === "ArrowUp") {
                      event.preventDefault()
                      moveFocus(key, -1)
                    } else if (event.key === "ArrowRight" && !row.expanded) {
                      event.preventDefault()
                      toggleTable(row.table.id)
                    } else if (event.key === "ArrowLeft" && row.expanded) {
                      event.preventDefault()
                      toggleTable(row.table.id)
                    }
                  }}
                >
                  <span aria-hidden="true">{row.expanded ? "▾" : "▸"}</span>
                  {/* Folder tint tells the two kinds of table apart at a glance: teal for
                      a table that contributes measures, amber for a pure dimension. The
                      row's caption and aria-label are unchanged, so this is decoration. */}
                  <FolderIcon
                    className={
                      "model-explorer__folder" +
                      (row.table.measures.length > 0
                        ? " model-explorer__folder--measures"
                        : " model-explorer__folder--dimension")
                    }
                  />
                  <span className="model-explorer__leaf-caption">{row.table.caption}</span>
                </div>
              )
            }

            if (row.kind === "hierarchy") {
              const levelCount = row.hierarchy.levels.length
              return (
                <div
                  key={key}
                  role="treeitem"
                  aria-expanded={row.expanded}
                  aria-level={2}
                  tabIndex={0}
                  ref={(node) => {
                    rowRefs.current[key] = node
                  }}
                  draggable
                  onDragStart={(event) => setHierarchyDragPayload(event, row.hierarchy)}
                  className="model-explorer__row model-explorer__row--hierarchy"
                  aria-label={`${row.hierarchy.caption}, hierarchy, ${levelCount} level${levelCount === 1 ? "" : "s"}, ${row.tableCaption}`}
                  onClick={() => toggleHierarchy(row.hierarchy.id)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter" || event.key === " ") {
                      event.preventDefault()
                      toggleHierarchy(row.hierarchy.id)
                    } else if (event.key === "ArrowDown") {
                      event.preventDefault()
                      moveFocus(key, 1)
                    } else if (event.key === "ArrowUp") {
                      event.preventDefault()
                      moveFocus(key, -1)
                    } else if (event.key === "ArrowRight" && !row.expanded) {
                      event.preventDefault()
                      toggleHierarchy(row.hierarchy.id)
                    } else if (event.key === "ArrowLeft" && row.expanded) {
                      event.preventDefault()
                      toggleHierarchy(row.hierarchy.id)
                    }
                  }}
                >
                  <span aria-hidden="true">{row.expanded ? "▾" : "▸"}</span>
                  <span className="model-explorer__leaf-caption">{row.hierarchy.caption}</span>
                  <span className="model-explorer__hierarchy-count" aria-hidden="true">
                    {levelCount}
                  </span>
                  {/* Keyboard/pointer parity for the row's own drag: the same "insert the
                      whole hierarchy" action, reachable without a pointer. The wrapper
                      stops the click from also reaching the row, whose click toggles
                      expansion. */}
                  <span onClick={(event) => event.stopPropagation()}>
                    <ActionMenu
                      label={`Actions for ${row.hierarchy.caption} hierarchy`}
                      items={HIERARCHY_AXES.map((axis) => ({
                        key: axis,
                        label: `Add all ${levelCount} levels to ${axisLabel(axis)}`,
                        onSelect: () => insertHierarchy(axis, row.hierarchy),
                      }))}
                    />
                  </span>
                </div>
              )
            }

            if (row.kind === "level") {
              const { leaf, hierarchyCaption } = row
              const isMembersExpanded = isLeafMembersExpanded(leaf)
              const accessibleName = `${leaf.caption}, level, ${hierarchyCaption}`
              return (
                <Fragment key={key}>
                  <div
                    role="treeitem"
                    aria-level={3}
                    aria-expanded={isMembersExpanded}
                    aria-selected={selection.keys.has(key)}
                    tabIndex={0}
                    ref={(node) => {
                      rowRefs.current[key] = node
                    }}
                    draggable
                    onDragStart={(event) => setDragPayload(event, key, row)}
                    className={
                      "model-explorer__row model-explorer__row--leaf model-explorer__row--level" +
                      (selection.keys.has(key) ? " model-explorer__row--selected" : "")
                    }
                    aria-label={accessibleName}
                    onClick={(event) => handleRowClick(event, key, "object")}
                    onDoubleClick={() => activateLeaf(leaf, key)}
                    onKeyDown={(event) => {
                      if (event.key === "Enter") {
                        event.preventDefault()
                        activateLeaf(leaf, key)
                      } else if (event.key === " ") {
                        event.preventDefault()
                        toggleInSelection(key, "object")
                      } else if (event.key === "Escape" && selection.keys.size > 0) {
                        event.preventDefault()
                        clearSelection()
                      } else if (event.key === "ArrowDown") {
                        event.preventDefault()
                        moveFocus(key, 1, { extend: event.shiftKey })
                      } else if (event.key === "ArrowUp") {
                        event.preventDefault()
                        moveFocus(key, -1, { extend: event.shiftKey })
                      } else if (event.key === "ArrowRight" && !isMembersExpanded) {
                        event.preventDefault()
                        toggleMemberLeaf(leaf)
                      } else if (event.key === "ArrowLeft" && isMembersExpanded) {
                        event.preventDefault()
                        toggleMemberLeaf(leaf)
                      }
                    }}
                  >
                    <button
                      type="button"
                      className="model-explorer__member-toggle"
                      aria-label={`${isMembersExpanded ? "Collapse" : "Expand"} ${leaf.caption} values`}
                      onClick={(event) => {
                        event.stopPropagation()
                        toggleMemberLeaf(leaf)
                      }}
                      onDoubleClick={(event) => event.stopPropagation()}
                    >
                      <span aria-hidden="true">{isMembersExpanded ? "▾" : "▸"}</span>
                    </button>
                    <span className={`model-explorer__leaf-caption model-explorer__leaf-caption--${leaf.kind}`}>
                      {leaf.caption}
                    </span>
                    <ActionMenu
                      label={`Actions for ${leaf.caption}`}
                      items={[
                        ...eligibleAxesFor(leaf.kind).map((axis) => ({
                          key: axis,
                          label: `Add to ${axisLabel(axis)}`,
                          onSelect: () => onInsert(axis, leaf.objectId),
                        })),
                        { key: "info", label: "Information", onSelect: () => onDescribe(leaf) },
                      ]}
                    />
                  </div>
                  {isMembersExpanded && memberSearchInputRow(leaf, 4)}
                </Fragment>
              )
            }

            if (row.kind === "leaf") {
              const { leaf, tableCaption } = row
              const isColumn = leaf.kind === "column"
              const isMembersExpanded = isColumn && isLeafMembersExpanded(leaf)
              const accessibleName = `${leaf.caption}, ${leaf.kind}, ${tableCaption}`
              return (
                <Fragment key={key}>
                  <div
                    role="treeitem"
                    aria-level={2}
                    aria-expanded={isColumn ? isMembersExpanded : undefined}
                    aria-selected={selection.keys.has(key)}
                    tabIndex={0}
                    ref={(node) => {
                      rowRefs.current[key] = node
                    }}
                    draggable
                    onDragStart={(event) => setDragPayload(event, key, row)}
                    className={
                      "model-explorer__row model-explorer__row--leaf" +
                      (selection.keys.has(key) ? " model-explorer__row--selected" : "")
                    }
                    aria-label={accessibleName}
                    onClick={(event) => handleRowClick(event, key, "object")}
                    onDoubleClick={() => activateLeaf(leaf, key)}
                    onKeyDown={(event) => {
                      if (event.key === "Enter") {
                        event.preventDefault()
                        activateLeaf(leaf, key)
                      } else if (event.key === " ") {
                        event.preventDefault()
                        toggleInSelection(key, "object")
                      } else if (event.key === "Escape" && selection.keys.size > 0) {
                        event.preventDefault()
                        clearSelection()
                      } else if (event.key === "ArrowDown") {
                        event.preventDefault()
                        moveFocus(key, 1, { extend: event.shiftKey })
                      } else if (event.key === "ArrowUp") {
                        event.preventDefault()
                        moveFocus(key, -1, { extend: event.shiftKey })
                      } else if (isColumn && event.key === "ArrowRight" && !isMembersExpanded) {
                        event.preventDefault()
                        toggleMemberLeaf(leaf)
                      } else if (isColumn && event.key === "ArrowLeft" && isMembersExpanded) {
                        event.preventDefault()
                        toggleMemberLeaf(leaf)
                      }
                    }}
                  >
                    {isColumn && (
                      <button
                        type="button"
                        className="model-explorer__member-toggle"
                        aria-label={`${isMembersExpanded ? "Collapse" : "Expand"} ${leaf.caption} values`}
                        onClick={(event) => {
                          event.stopPropagation()
                          toggleMemberLeaf(leaf)
                        }}
                        onDoubleClick={(event) => event.stopPropagation()}
                      >
                        <span aria-hidden="true">{isMembersExpanded ? "▾" : "▸"}</span>
                      </button>
                    )}
                    <span className={`model-explorer__leaf-caption model-explorer__leaf-caption--${leaf.kind}`}>
                      {leaf.caption}
                    </span>
                    <ActionMenu
                      label={`Actions for ${leaf.caption}`}
                      items={[
                        ...eligibleAxesFor(leaf.kind).map((axis) => ({
                          key: axis,
                          label: `Add to ${axisLabel(axis)}`,
                          onSelect: () => onInsert(axis, leaf.objectId),
                        })),
                        { key: "info", label: "Information", onSelect: () => onDescribe(leaf) },
                      ]}
                    />
                  </div>
                  {isMembersExpanded && memberSearchInputRow(leaf, 3)}
                </Fragment>
              )
            }

            if (row.kind === "member-status") {
              return (
                <div key={key} role="treeitem" aria-level={row.ariaLevel} className="model-explorer__row model-explorer__row--status">
                  {row.text}
                </div>
              )
            }

            if (row.kind === "member") {
              return (
                <div
                  key={key}
                  role="treeitem"
                  aria-level={row.ariaLevel}
                  aria-selected={selection.keys.has(key)}
                  tabIndex={0}
                  ref={(node) => {
                    rowRefs.current[key] = node
                  }}
                  draggable
                  onDragStart={(event) => setDragPayload(event, key, row)}
                  className={
                    "model-explorer__row model-explorer__row--member" +
                    (selection.keys.has(key) ? " model-explorer__row--selected" : "")
                  }
                  aria-label={`${row.member.caption}, member of ${row.leafCaption}`}
                  onClick={(event) => handleRowClick(event, key, "member")}
                  onDoubleClick={() => activateMember(row.objectId, row.member, key)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter") {
                      event.preventDefault()
                      activateMember(row.objectId, row.member, key)
                    } else if (event.key === " ") {
                      event.preventDefault()
                      toggleInSelection(key, "member")
                    } else if (event.key === "Escape" && selection.keys.size > 0) {
                      event.preventDefault()
                      clearSelection()
                    } else if (event.key === "ArrowDown") {
                      event.preventDefault()
                      moveFocus(key, 1, { extend: event.shiftKey })
                    } else if (event.key === "ArrowUp") {
                      event.preventDefault()
                      moveFocus(key, -1, { extend: event.shiftKey })
                    }
                  }}
                >
                  {row.member.caption}
                </div>
              )
            }

            if (row.kind === "member-load-more") {
              return (
                <div key={key} role="treeitem" aria-level={row.ariaLevel} className="model-explorer__row model-explorer__row--load-more">
                  <button
                    type="button"
                    ref={(node) => {
                      rowRefs.current[key] = node
                    }}
                    onClick={() => memberSearch.loadMore()}
                    disabled={memberSearch.status === "loading"}
                    onKeyDown={(event) => {
                      if (event.key === "ArrowDown") {
                        event.preventDefault()
                        moveFocus(key, 1)
                      } else if (event.key === "ArrowUp") {
                        event.preventDefault()
                        moveFocus(key, -1)
                      }
                    }}
                  >
                    Load more
                  </button>
                </div>
              )
            }

            // row.kind === "member-capped"
            return (
              <div key={key} role="treeitem" aria-level={row.ariaLevel} className="model-explorer__row model-explorer__row--status">
                Showing first {MEMBER_SEARCH_HARD_CAP} matching values — refine your search to see more.
              </div>
            )
          })}
          <div style={{ height: bottomPadding }} aria-hidden="true" />
        </div>
      )}
    </section>
  )
}
