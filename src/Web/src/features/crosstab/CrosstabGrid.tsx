// Virtualized hierarchical crosstab grid. Contract: docs/architecture/FRONTEND.md
// "Crosstab" ("synchronized virtualized regions for row headers, column headers, and
// cells; hierarchical indentation/merged headers, total flags, measures, sticky headers,
// typed/display values") and ADR-012/013 (no new virtualization dependency; extend the
// existing custom useWindowedList hook instead).
//
// Layout: one real <table> with position: sticky header rows (top) and a sticky
// leftmost row-header region (left), so the header block and the first row-header field
// stay pinned while the body scrolls in both directions. Row virtualization reuses
// useWindowedList top/bottom-padding-row technique (the same technique
// ModelExplorer.tsx already uses for its tree), rendered as spacer <tr> elements so it
// composes with a real <table>/<tbody>.
//
// Scoped simplification (documented, not silently dropped): column headers render one
// row per column field (so a multi-field column axis is still visually hierarchical/
// stacked), but repeated parent values are not colSpan-merged across leaf columns. True
// merged nested column headers are deferred; row headers do not need this because each
// row field already gets its own indented header column.
//
// Drill (expand/collapse, TASK-0013, AC-08): collapsing a subtotal row/column hides its
// deeper detail members while keeping the subtotal itself visible, using only data SSAS
// already returned when totals.subtotals is on (ROLLUPADDISSUBTOTAL) -- a purely
// client-side rendering decision over an already-authorized result. See
// state/analysisState.ts DrillState doc comment for why this is not part of the server
// contract. A member position in its own axis is identified by the count of its own
// leading not-rolled-up fields (its "boundary"), derived from AxisMember.rolledUpFields
// (never from value nullness -- a genuinely-null detail value is not a rollup, see
// SsasStudio.Domain.Query.AxisMember's doc comment); collapsing a subtotal at boundary N
// hides every member whose own boundary is greater than N and whose first N values match.

import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "react"
import type { AxisMember, CellValue, QueryResult } from "../../api/types"
import type { AnalysisCommand, AnalysisDefinition, DrillState, SortableAxis } from "../../state/analysisState"
import { useWindowedList } from "../explorer/useWindowedList"
import {
  collapseKeyFor,
  hasCollapsibleLevels,
  isHiddenByCollapse,
  subtotalBoundary,
} from "./drillLevels"
import { buildCompactRows } from "./compactRows"
import { ContextMenu } from "../common/ContextMenu"
import { resolveContextMenu, type ClickTarget } from "./crosstabContextMenu"
import "./crosstab.css"

const ROW_HEIGHT = 32
// UI review finding: these defaults truncated nearly every realistic caption in the
// Adventure Works sample model ("Internet Total Sales" -> "Internet Total S...",
// "Product Category Name" -> "Product Category ...") before the user ever touched a
// resize handle, making similarly-prefixed columns indistinguishable at a glance. Both
// still just defaults -- ColumnResizeHandle lets the user resize either narrower or wider.
const ROW_HEADER_COLUMN_WIDTH = 190
// Compact form's single tree column: wide enough for a deep indent plus a real caption.
const COMPACT_ROW_HEADER_COLUMN_WIDTH = 340
// Indent step per hierarchy level, and the width reserved for the expand/collapse control
// so a leaf's caption still lines up under a sibling parent's caption.
const COMPACT_INDENT_STEP = 16
const COMPACT_TOGGLE_WIDTH = 18
// Root cause of the horizontal-scroll column-overlap bug: with the default
// `table-layout: auto`, a <th>/<td>'s width/min-width/max-width are only HINTS to the
// browser's column-sizing algorithm, not hard constraints -- when the table's own
// `min-width: 100%` (crosstab.css) forces extra width beyond the sum of column content,
// the browser is free to redistribute that extra space across columns however it likes,
// which can render a column narrower or wider than the JS-tracked width this file's own
// `left` sticky-offset math assumes. The two silently drift apart, and a sticky column's
// `left` ends up pointing at the wrong on-screen position -- overlap/compression that
// only shows up once there's enough columns to actually need horizontal scroll. Every
// data/measure column (not just row-header ones) now needs its own deterministic width
// up front, via <colgroup>, for `table-layout: fixed` (below) to make column widths
// authoritative and immune to this class of drift. 170 (raised from 140, UI review
// finding above) fits a typical measure caption without truncation.
const MEASURE_COLUMN_DEFAULT_WIDTH = 170
const MIN_COLUMN_WIDTH = 60
const RESIZE_KEYBOARD_STEP = 16

// A pointer-drag or ArrowLeft/ArrowRight-on-focus column-resize handle, placed at the
// right edge of a header cell. Column widths are purely client-side rendering state (not
// part of AnalysisDefinition/the server contract), same reasoning as DrillState -- see
// this file's own header comment and state/analysisState.ts's DrillState doc comment.
// The ARIA "separator" resize-handle pattern (APG "Resizable Split View") gives the drag
// gesture its keyboard equivalent, per .claude/rules/frontend.md "Every drag action
// requires a keyboard-accessible equivalent."
function ColumnResizeHandle(props: { readonly currentWidth?: number; readonly onResize: (nextWidth: number) => void; readonly label: string }) {
  const { currentWidth, onResize, label } = props
  const handleRef = useRef<HTMLSpanElement | null>(null)

  // Measures the handle's own parent cell rather than trusting a caller-tracked width
  // number, so the very first resize of an auto-sized (never-yet-resized) data/measure
  // column starts from its true rendered width instead of jumping to an arbitrary
  // fallback.
  const measureParentWidth = (handle: HTMLElement) => handle.parentElement?.getBoundingClientRect().width ?? MIN_COLUMN_WIDTH

  // aria-valuenow must always be present on a focusable separator (WAI-ARIA required-attr
  // rule); an auto-sized (never-resized) column has no `currentWidth` state yet, so fall
  // back to measuring the real rendered width once mounted.
  const [measuredWidth, setMeasuredWidth] = useState(0)
  useLayoutEffect(() => {
    if (currentWidth === undefined && handleRef.current) setMeasuredWidth(measureParentWidth(handleRef.current))
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [currentWidth])

  const handlePointerDown = (event: React.PointerEvent<HTMLSpanElement>) => {
    event.preventDefault()
    event.stopPropagation()
    const startX = event.clientX
    const startWidth = measureParentWidth(event.currentTarget)
    const handleMove = (moveEvent: PointerEvent) => {
      onResize(Math.max(MIN_COLUMN_WIDTH, startWidth + (moveEvent.clientX - startX)))
    }
    const handleUp = () => {
      window.removeEventListener("pointermove", handleMove)
      window.removeEventListener("pointerup", handleUp)
    }
    window.addEventListener("pointermove", handleMove)
    window.addEventListener("pointerup", handleUp)
  }

  const handleKeyDown = (event: React.KeyboardEvent<HTMLSpanElement>) => {
    const current = measureParentWidth(event.currentTarget)
    if (event.key === "ArrowLeft") {
      event.preventDefault()
      onResize(Math.max(MIN_COLUMN_WIDTH, current - RESIZE_KEYBOARD_STEP))
    } else if (event.key === "ArrowRight") {
      event.preventDefault()
      onResize(current + RESIZE_KEYBOARD_STEP)
    }
  }

  return (
    <span
      ref={handleRef}
      className="crosstab-grid__resize-handle"
      role="separator"
      aria-orientation="vertical"
      aria-label={`Resize ${label} column`}
      aria-valuenow={Math.round(currentWidth ?? measuredWidth)}
      aria-valuemin={MIN_COLUMN_WIDTH}
      tabIndex={0}
      onPointerDown={handlePointerDown}
      onKeyDown={handleKeyDown}
      onClick={(event) => event.stopPropagation()}
      onDoubleClick={(event) => event.stopPropagation()}
    />
  )
}

export type RowLayout = "compact" | "tabular"

export interface CrosstabGridProps {
  readonly result: QueryResult
  readonly drill?: DrillState
  readonly onDrillDown?: (axis: SortableAxis, key: string) => void
  readonly onDrillUp?: (axis: SortableAxis, key: string) => void
  // "compact" (default) renders a nested row axis as a single tree column, the way a
  // spreadsheet pivot table's Compact Form does. "tabular" keeps one grid column per row
  // field. Purely presentational: both render the same members, the same server totals,
  // and share the same drill state.
  readonly rowLayout?: RowLayout
  // Canonical state + batched dispatch for the contextual grid menu (TASK-0019,
  // features/crosstab/crosstabContextMenu.ts). Optional so existing callers/tests that
  // never exercise the context menu keep compiling unchanged -- when either is absent, no
  // context-menu trigger/handler is attached to any cell at all, exactly like before this
  // task existed.
  readonly definition?: AnalysisDefinition
  readonly dispatchCommands?: (commands: readonly AnalysisCommand[]) => void
}

const EMPTY_DRILL: DrillState = { collapsedRowKeys: [], collapsedColumnKeys: [] }

// Keyboard/touch path to the same menu a right-click opens (TASK-0019). Always present in
// the DOM and the tab order -- revealed visually on hover/focus via crosstab.css, never
// display:none -- so a keyboard user tabbing through headers/cells reaches it, and a touch
// user has a real tap target (neither can trigger a native browser contextmenu event).
// Shift+F10 and the ContextMenu key are handled here, on the trigger itself, rather than on
// the whole cell: the grid deliberately adds no cell-level arrow-key navigation (see this
// task's own "Design decisions" #9), so the trigger button is the one new keyboard stop
// per eligible cell/header, not two.
function ContextMenuTrigger(props: {
  readonly label: string
  readonly onOpen: (invoker: HTMLElement, position: { x: number; y: number }) => void
}) {
  const { label, onOpen } = props
  return (
    <button
      type="button"
      className="crosstab-grid__context-trigger"
      aria-label={label}
      aria-haspopup="menu"
      onMouseDown={(event) => event.stopPropagation()}
      onClick={(event) => {
        event.stopPropagation()
        const rect = event.currentTarget.getBoundingClientRect()
        onOpen(event.currentTarget, { x: rect.left, y: rect.bottom })
      }}
      onKeyDown={(event) => {
        if (event.key === "ContextMenu" || (event.shiftKey && event.key === "F10")) {
          event.preventDefault()
          event.stopPropagation()
          const rect = event.currentTarget.getBoundingClientRect()
          onOpen(event.currentTarget, { x: rect.left, y: rect.bottom })
        }
      }}
    >
      <span aria-hidden="true">&#8942;</span>
    </button>
  )
}

// A rolled-up field always shows the "Total"/"Grand Total" placeholder label. A field that
// is NOT rolled up shows its own display value verbatim, even when that value is a
// genuinely-null/blank dimension member -- it must never be mislabeled as a total. Uses
// member.rolledUpFields (the explicit, positional per-field signal from the server), never
// value nullness, per SsasStudio.Domain.Query.AxisMember's doc comment.
function rowHeaderLabel(member: AxisMember, fieldIndex: number): string {
  if (member.rolledUpFields[fieldIndex]) {
    return member.isGrandTotal ? "Grand Total" : "Total"
  }
  return member.displayValues[fieldIndex] ?? ""
}

// The single compact column's heading. When every row field is a level of the SAME
// hierarchy -- the case this layout exists for -- that hierarchy's own name is the honest
// heading. `level::Table::Hierarchy::Level` is the documented object-ID scheme authored by
// state/metadataIndex.ts and re-derived server-side by AnalysisValidator, so reading the
// hierarchy segment here is using a contract, not guessing at a string. Anything else
// (plain columns, or levels from two different hierarchies) falls back to naming the
// fields it actually merged.
function compactColumnHeading(rowFields: QueryResult["rowFields"]): string {
  const hierarchies = new Set<string>()
  for (const field of rowFields) {
    const parts = field.objectId.split("::")
    if (parts[0] !== "level" || parts.length < 4) {
      hierarchies.clear()
      break
    }
    hierarchies.add(parts[1] + "::" + parts[2])
  }
  if (hierarchies.size === 1) {
    const only = [...hierarchies][0]
    return only.slice(only.indexOf("::") + 2)
  }
  return rowFields.map((field) => field.caption).join(" / ")
}

export function CrosstabGrid(props: CrosstabGridProps) {
  const { result, onDrillDown, onDrillUp, definition, dispatchCommands } = props
  const drill = props.drill ?? EMPTY_DRILL
  const rowFieldCount = Math.max(1, result.rowFields.length)
  const measureCount = Math.max(1, result.measures.length)
  const columnHeaderRowCount = result.columnFields.length + 1

  // Compact form needs BOTH a nested axis and the rollup members that make a parent row
  // exist. With subtotals off there is no parent to nest anything under, so a single
  // column would collapse distinct fields into one ambiguous label -- fall back to the
  // per-field columns instead of rendering something misleading.
  const rowAxisHasRollups = useMemo(
    () => hasCollapsibleLevels(result.rowAxis, rowFieldCount),
    [result.rowAxis, rowFieldCount],
  )
  const compactRows = (props.rowLayout ?? "compact") === "compact" && rowFieldCount > 1 && rowAxisHasRollups
  const rowHeaderColumnCount = compactRows ? 1 : rowFieldCount

  // Sparse: only fields/columns the user has actually dragged/keyboard-resized get an
  // entry; everything else falls back to ROW_HEADER_COLUMN_WIDTH (row fields) or the
  // browser's own content-based auto width (data/measure columns, key
  // "<originalColumnIndex>-<measureIndex>", matching the <td> key below).
  const [rowHeaderWidths, setRowHeaderWidths] = useState<Record<number, number>>({})
  const [columnWidths, setColumnWidths] = useState<Record<string, number>>({})

  // Compact form carries every level's labels plus their indentation in ONE column, so it
  // starts wider than a single per-field column would. Still just a default: the resize
  // handle works the same either way.
  const rowHeaderWidthFor = (fieldIndex: number) =>
    rowHeaderWidths[fieldIndex] ?? (compactRows ? COMPACT_ROW_HEADER_COLUMN_WIDTH : ROW_HEADER_COLUMN_WIDTH)
  const setRowHeaderWidth = (fieldIndex: number, width: number) =>
    setRowHeaderWidths((prev) => ({ ...prev, [fieldIndex]: width }))
  const setColumnWidth = (key: string, width: number) => setColumnWidths((prev) => ({ ...prev, [key]: width }))

  // Cumulative left offsets for the sticky row-header columns, derived from each field's
  // own (possibly resized) width rather than a fixed multiple of ROW_HEADER_COLUMN_WIDTH --
  // this is what keeps the sticky `left` offsets matching each column's real rendered
  // width after a resize (the same class of bug fixed for the un-resized default widths).
  const rowHeaderLefts = useMemo(() => {
    const lefts: number[] = []
    let acc = 0
    for (let fieldIndex = 0; fieldIndex < rowHeaderColumnCount; fieldIndex += 1) {
      lefts.push(acc)
      acc += rowHeaderWidthFor(fieldIndex)
    }
    return lefts
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [rowHeaderColumnCount, rowHeaderWidths])
  const totalRowHeaderWidth = rowHeaderLefts.length > 0 ? rowHeaderLefts[rowHeaderLefts.length - 1] + rowHeaderWidthFor(rowHeaderColumnCount - 1) : 0

  const collapsedRowKeys = useMemo(() => new Set(drill.collapsedRowKeys), [drill.collapsedRowKeys])
  const collapsedColumnKeys = useMemo(() => new Set(drill.collapsedColumnKeys), [drill.collapsedColumnKeys])

  // Compact layout does not walk the axis array: the server returns rollup and detail rows
  // in no particular order, and a ragged hierarchy pads unused levels with blanks. Both are
  // resolved once, into an ordered, blank-compressed tree. See compactRows.ts.
  const compactTree = useMemo(
    () => (compactRows ? buildCompactRows(result.rowAxis, collapsedRowKeys, result.cells) : []),
    [compactRows, result.rowAxis, collapsedRowKeys, result.cells],
  )

  // Which original rows are drawn, and in what order. Compact takes both from the tree
  // (which has already applied the collapse set); tabular keeps the axis's own order and
  // filters it by prefix, exactly as before.
  const visibleRowIndices = useMemo(
    () =>
      compactRows
        ? compactTree.map((row) => row.originalIndex)
        : result.rowAxis.map((_, i) => i).filter((i) => !isHiddenByCollapse(result.rowAxis[i], collapsedRowKeys)),
    [compactRows, compactTree, result.rowAxis, collapsedRowKeys],
  )
  const visibleRows = useMemo(() => visibleRowIndices.map((i) => result.rowAxis[i]), [visibleRowIndices, result.rowAxis])

  const visibleColumnIndices = useMemo(
    () => result.columnAxis.map((_, i) => i).filter((i) => !isHiddenByCollapse(result.columnAxis[i], collapsedColumnKeys)),
    [result.columnAxis, collapsedColumnKeys],
  )

  const hasRealColumns = result.columnAxis.length > 0
  const displayColumns: AxisMember[] = hasRealColumns
    ? visibleColumnIndices.map((i) => result.columnAxis[i])
    : [emptyMember()]
  const displayColumnOriginalIndices: number[] = hasRealColumns ? visibleColumnIndices : [0]

  const { containerRef, onScroll, visibleItems, topPadding, bottomPadding } = useWindowedList(visibleRows, {
    itemHeight: ROW_HEIGHT,
    threshold: 40,
  })

  const totalLeafColumns = useMemo(
    () => Math.max(1, displayColumns.length) * measureCount,
    [displayColumns.length, measureCount],
  )

  // Single source of truth for the measure-header row, the <colgroup>, and (by construction
  // of the same widthKey below) every body <td> -- one placeholder "Value" measure when the
  // analysis has none yet, matching the placeholder AxisMember column below.
  const measuresForHeader =
    result.measures.length > 0 ? result.measures : [{ objectId: "measure", caption: "Value", dataType: "string", formatString: null }]

  const handleToggleRow = (member: AxisMember) => {
    const key = collapseKeyFor(member)
    if (collapsedRowKeys.has(key)) onDrillUp?.("rows", key)
    else onDrillDown?.("rows", key)
  }

  const handleToggleColumn = (member: AxisMember) => {
    const key = collapseKeyFor(member)
    if (collapsedColumnKeys.has(key)) onDrillUp?.("columns", key)
    else onDrillDown?.("columns", key)
  }

  // Contextual grid menu (TASK-0019). menuState is the single source of truth for "is the
  // menu open" -- ContextMenu is only ever mounted while it is non-null, so its own
  // outside-click/scroll listeners are added/removed exactly once per open/close, never
  // once per cell. Native right-click is untouched everywhere OUTSIDE an eligible
  // cell/header, since these handlers are only ever attached to those specific elements,
  // never to the viewport as a whole.
  const [menuState, setMenuState] = useState<{ readonly target: ClickTarget; readonly position: { readonly x: number; readonly y: number } } | null>(null)
  const menuInvokerRef = useRef<HTMLElement | null>(null)
  const contextMenuEnabled = Boolean(definition && dispatchCommands)

  // A re-run (Auto-run or manual) must never leave a menu open over rows/columns that no
  // longer exist.
  useEffect(() => {
    setMenuState(null)
  }, [result.stateRevision])

  const openMenuAt = (target: ClickTarget, invoker: HTMLElement, position: { x: number; y: number }) => {
    if (!contextMenuEnabled) return
    menuInvokerRef.current = invoker
    setMenuState({ target, position })
  }

  const handleCellContextMenu = (event: React.MouseEvent<HTMLElement>, target: ClickTarget) => {
    if (!contextMenuEnabled) return
    event.preventDefault()
    openMenuAt(target, event.currentTarget, { x: event.clientX, y: event.clientY })
  }

  const menuSections = menuState && definition ? resolveContextMenu(menuState.target, { definition, result, drill, rowLayout: props.rowLayout ?? "compact" }) : []

  const runAction = (action: { readonly commands?: readonly AnalysisCommand[]; readonly copy?: () => void }) => {
    if (action.copy) {
      action.copy()
      return
    }
    if (action.commands && dispatchCommands) dispatchCommands(action.commands)
  }

  return (
    <div
      ref={containerRef}
      onScroll={onScroll}
      className="crosstab-grid__viewport"
      role="group"
      aria-label="Crosstab result grid"
    >
      <table className="crosstab-grid" aria-rowcount={visibleRows.length + columnHeaderRowCount}>
        {/* Authoritative column widths for table-layout: fixed (crosstab.css) -- the
            browser uses ONLY these, never later per-cell width styles, which is what
            keeps every column's actual rendered width permanently in sync with the
            sticky `left` offsets computed from this same state above. One <col> per
            row-header field, then one per (displayColumns x measure) leaf, in exactly
            the iteration order the header row and every body row below also use. */}
        <colgroup>
          {Array.from({ length: rowHeaderColumnCount }).map((_, fieldIndex) => (
            <col key={fieldIndex} style={{ width: rowHeaderWidthFor(fieldIndex) }} />
          ))}
          {displayColumns.flatMap((_member, columnIndex) =>
            measuresForHeader.map((measure, measureIndex) => (
              <col
                key={columnIndex + "-" + measure.objectId}
                style={{ width: columnWidths[columnIndex + "-" + measureIndex] ?? MEASURE_COLUMN_DEFAULT_WIDTH }}
              />
            )),
          )}
        </colgroup>
        <thead>
          {result.columnFields.map((field, fieldIndex) => {
            const columnFieldTarget: ClickTarget = { kind: "fieldHeader", axis: "columns", fieldIndex }
            return (
              <tr key={field.objectId} style={{ height: ROW_HEIGHT }}>
                <th
                  scope="col"
                  colSpan={rowHeaderColumnCount}
                  className="crosstab-grid__corner"
                  style={{ top: fieldIndex * ROW_HEIGHT, left: 0, width: totalRowHeaderWidth }}
                  aria-label={field.caption}
                  onContextMenu={(event) => handleCellContextMenu(event, columnFieldTarget)}
                >
                  {fieldIndex === 0 ? field.caption : ""}
                  {contextMenuEnabled && (
                    <ContextMenuTrigger
                      label={"More actions for " + field.caption}
                      onOpen={(invoker, position) => openMenuAt(columnFieldTarget, invoker, position)}
                    />
                  )}
                </th>
                {displayColumns.map((member, columnIndex) => {
                  const boundary = subtotalBoundary(member)
                  const showToggle = hasRealColumns && member.isSubtotal && !member.isGrandTotal && fieldIndex === boundary - 1
                  const key = collapseKeyFor(member)
                  const collapsed = collapsedColumnKeys.has(key)
                  const columnMemberTarget: ClickTarget = { kind: "member", axis: "columns", member, fieldIndex }
                  return (
                    <th
                      key={columnIndex}
                      scope="colgroup"
                      colSpan={measureCount}
                      className={cellClassNames("crosstab-grid__column-header", member.isSubtotal, member.isGrandTotal)}
                      style={{ top: fieldIndex * ROW_HEIGHT }}
                      onContextMenu={hasRealColumns ? (event) => handleCellContextMenu(event, columnMemberTarget) : undefined}
                    >
                      {showToggle && (
                        <button
                          type="button"
                          className="crosstab-grid__drill-toggle"
                          aria-label={(collapsed ? "Expand " : "Collapse ") + rowHeaderLabel(member, fieldIndex)}
                          onClick={() => handleToggleColumn(member)}
                        >
                          <span aria-hidden="true">{collapsed ? "+" : "-"}</span>
                        </button>
                      )}
                      {rowHeaderLabel(member, fieldIndex)}
                      {contextMenuEnabled && hasRealColumns && (
                        <ContextMenuTrigger
                          label={"More actions for " + rowHeaderLabel(member, fieldIndex)}
                          onOpen={(invoker, position) => openMenuAt(columnMemberTarget, invoker, position)}
                        />
                      )}
                    </th>
                  )
                })}
              </tr>
            )
          })}
          <tr style={{ height: ROW_HEIGHT }}>
            {Array.from({ length: rowHeaderColumnCount }).map((_, fieldIndex) => {
              const label = compactRows
                ? compactColumnHeading(result.rowFields)
                : (result.rowFields[fieldIndex]?.caption ?? "Total")
              const width = rowHeaderWidthFor(fieldIndex)
              const rowFieldTarget: ClickTarget = { kind: "fieldHeader", axis: "rows", fieldIndex: compactRows ? null : fieldIndex }
              return (
                <th
                  key={fieldIndex}
                  scope="col"
                  className="crosstab-grid__corner"
                  style={{
                    top: result.columnFields.length * ROW_HEIGHT,
                    left: rowHeaderLefts[fieldIndex],
                    width,
                    minWidth: width,
                    maxWidth: width,
                  }}
                  title={label}
                  aria-label={label}
                  onContextMenu={(event) => handleCellContextMenu(event, rowFieldTarget)}
                >
                  {label}
                  <ColumnResizeHandle currentWidth={width} onResize={(next) => setRowHeaderWidth(fieldIndex, next)} label={label} />
                  {contextMenuEnabled && (
                    <ContextMenuTrigger
                      label={"More actions for " + label}
                      onOpen={(invoker, position) => openMenuAt(rowFieldTarget, invoker, position)}
                    />
                  )}
                </th>
              )
            })}
            {displayColumns.flatMap((_member, columnIndex) =>
              measuresForHeader.map((measure, measureIndex) => {
                const widthKey = columnIndex + "-" + measureIndex
                const width = columnWidths[widthKey] ?? MEASURE_COLUMN_DEFAULT_WIDTH
                const realMeasure = result.measures[measureIndex]
                const measureHeaderTarget: ClickTarget | null = realMeasure ? { kind: "measureHeader", measure: realMeasure } : null
                return (
                  <th
                    key={columnIndex + "-" + measure.objectId}
                    scope="col"
                    className="crosstab-grid__measure-header"
                    style={{ top: result.columnFields.length * ROW_HEIGHT, width, minWidth: width, maxWidth: width }}
                    aria-label={measure.caption}
                    onContextMenu={measureHeaderTarget ? (event) => handleCellContextMenu(event, measureHeaderTarget) : undefined}
                  >
                    {measure.caption}
                    <ColumnResizeHandle currentWidth={width} onResize={(next) => setColumnWidth(widthKey, next)} label={measure.caption} />
                    {contextMenuEnabled && measureHeaderTarget && (
                      <ContextMenuTrigger
                        label={"More actions for " + measure.caption}
                        onOpen={(invoker, position) => openMenuAt(measureHeaderTarget, invoker, position)}
                      />
                    )}
                  </th>
                )
              }),
            )}
          </tr>
        </thead>
        <tbody>
          {topPadding > 0 && (
            <tr aria-hidden="true" style={{ height: topPadding }}>
              <td colSpan={rowHeaderColumnCount + totalLeafColumns} />
            </tr>
          )}
          {visibleItems.map(({ item: rowMember, index: visibleRowIndex }) => {
            const originalRowIndex = visibleRowIndices[visibleRowIndex]
            return (
              <tr key={originalRowIndex} style={{ height: ROW_HEIGHT }}>
                {compactRows
                  ? (() => {
                      // One tree cell for the whole nested axis. Everything positional --
                      // caption, depth, whether there is anything to expand -- comes from
                      // the arranged tree, never from the member's physical level index,
                      // which a ragged hierarchy inflates with blank padding levels.
                      const treeRow = compactTree[visibleRowIndex]
                      const label = treeRow.label
                      const key = treeRow.collapseKey
                      const showToggle = !rowMember.isGrandTotal && treeRow.hasChildren
                      const collapsed = collapsedRowKeys.has(key)
                      const fieldWidth = rowHeaderWidthFor(0)
                      const indent = 8 + treeRow.depth * COMPACT_INDENT_STEP
                      // The tabular layout shows a member's depth positionally -- which
                      // column its label sits in. Compact form has one column, so depth has
                      // to be stated instead. It goes in the accessible NAME rather than
                      // aria-level, which ARIA only supports on treegrid rows: this table
                      // does not implement the treegrid keyboard model, and claiming the
                      // role without it would promise navigation that does not exist.
                      const accessibleName = `${label}, level ${treeRow.depth + 1}`
                      const compactMemberTarget: ClickTarget = { kind: "member", axis: "rows", member: rowMember, fieldIndex: null }
                      return (
                        <th
                          scope="row"
                          className={cellClassNames("crosstab-grid__row-header", rowMember.isSubtotal, rowMember.isGrandTotal)}
                          style={{
                            left: 0,
                            // A leaf reserves the toggle's own width so its caption lines
                            // up with the captions of sibling rows that do have one.
                            paddingLeft: indent + (showToggle ? 0 : COMPACT_TOGGLE_WIDTH),
                            width: fieldWidth,
                            minWidth: fieldWidth,
                            maxWidth: fieldWidth,
                          }}
                          title={label}
                          aria-label={accessibleName}
                          onContextMenu={(event) => handleCellContextMenu(event, compactMemberTarget)}
                        >
                          {showToggle && (
                            <button
                              type="button"
                              className="crosstab-grid__drill-toggle"
                              aria-label={(collapsed ? "Expand " : "Collapse ") + label}
                              aria-expanded={!collapsed}
                              onClick={() => handleToggleRow(rowMember)}
                            >
                              <span aria-hidden="true">{collapsed ? "+" : "-"}</span>
                            </button>
                          )}
                          <span className="crosstab-grid__tree-caption">{label}</span>
                          {contextMenuEnabled && (
                            <ContextMenuTrigger
                              label={"More actions for " + label}
                              onOpen={(invoker, position) => openMenuAt(compactMemberTarget, invoker, position)}
                            />
                          )}
                        </th>
                      )
                    })()
                  : Array.from({ length: rowHeaderColumnCount }).map((_, fieldIndex) => {
                      const boundary = subtotalBoundary(rowMember)
                      const showToggle = rowMember.isSubtotal && !rowMember.isGrandTotal && fieldIndex === boundary - 1
                      const key = collapseKeyFor(rowMember)
                      const collapsed = collapsedRowKeys.has(key)
                      const fieldWidth = rowHeaderWidthFor(fieldIndex)
                      const tabularMemberTarget: ClickTarget = { kind: "member", axis: "rows", member: rowMember, fieldIndex }
                      return (
                        <th
                          key={fieldIndex}
                          scope="row"
                          className={cellClassNames("crosstab-grid__row-header", rowMember.isSubtotal, rowMember.isGrandTotal)}
                          style={{
                            left: rowHeaderLefts[fieldIndex],
                            paddingLeft: 8 + fieldIndex * 14,
                            width: fieldWidth,
                            minWidth: fieldWidth,
                            maxWidth: fieldWidth,
                          }}
                          title={rowHeaderLabel(rowMember, fieldIndex)}
                          onContextMenu={(event) => handleCellContextMenu(event, tabularMemberTarget)}
                        >
                          {showToggle && (
                            <button
                              type="button"
                              className="crosstab-grid__drill-toggle"
                              aria-label={(collapsed ? "Expand " : "Collapse ") + rowHeaderLabel(rowMember, fieldIndex)}
                              aria-expanded={!collapsed}
                              onClick={() => handleToggleRow(rowMember)}
                            >
                              <span aria-hidden="true">{collapsed ? "+" : "-"}</span>
                            </button>
                          )}
                          {rowHeaderLabel(rowMember, fieldIndex)}
                          {contextMenuEnabled && (
                            <ContextMenuTrigger
                              label={"More actions for " + rowHeaderLabel(rowMember, fieldIndex)}
                              onOpen={(invoker, position) => openMenuAt(tabularMemberTarget, invoker, position)}
                            />
                          )}
                        </th>
                      )
                    })}
                {displayColumnOriginalIndices.flatMap((originalColumnIndex, columnPosition) => {
                  const columnCells: CellValue[] = result.cells[originalRowIndex]?.[originalColumnIndex] ?? []
                  const columnMember = displayColumns[columnPosition]
                  // A cell shades as subtotal/grand-total if EITHER its row or its column
                  // is one -- matching the row-header/column-header emphasis so the
                  // $ value itself is visually tied to the "Total"/"Grand Total" label it
                  // sits under or beside, not just the label alone (UI review finding: a
                  // grand-total value previously looked identical to any other cell).
                  const isSubtotal = rowMember.isSubtotal || columnMember.isSubtotal
                  const isGrandTotal = rowMember.isGrandTotal || columnMember.isGrandTotal
                  return columnCells.map((cell, measureIndex) => {
                    const width = columnWidths[columnPosition + "-" + measureIndex]
                    const realMeasure = result.measures[measureIndex]
                    const measureCellTarget: ClickTarget | null = realMeasure
                      ? { kind: "measureCell", rowMember, columnMember, measure: realMeasure, cell }
                      : null
                    return (
                      <td
                        key={originalColumnIndex + "-" + measureIndex}
                        className={cellDataClassNames(cell, result.measures[measureIndex]?.dataType, isSubtotal, isGrandTotal)}
                        title={String(cell.raw ?? "")}
                        style={width !== undefined ? { width, minWidth: width, maxWidth: width } : undefined}
                        onContextMenu={measureCellTarget ? (event) => handleCellContextMenu(event, measureCellTarget) : undefined}
                      >
                        {cell.isBlank ? "" : cell.display}
                        {contextMenuEnabled && measureCellTarget && (
                          <ContextMenuTrigger
                            label={"More actions for this " + realMeasure!.caption + " value"}
                            onOpen={(invoker, position) => openMenuAt(measureCellTarget, invoker, position)}
                          />
                        )}
                      </td>
                    )
                  })
                })}
              </tr>
            )
          })}
          {bottomPadding > 0 && (
            <tr aria-hidden="true" style={{ height: bottomPadding }}>
              <td colSpan={rowHeaderColumnCount + totalLeafColumns} />
            </tr>
          )}
        </tbody>
      </table>
      {menuState && menuSections.length > 0 && (
        <ContextMenu
          label={menuLabelFor(menuState.target)}
          position={menuState.position}
          invokerRef={menuInvokerRef}
          onClose={() => setMenuState(null)}
          sections={menuSections.map((section) => ({
            key: section.key,
            items: section.actions.map((action) => ({
              key: action.key,
              label: action.label,
              disabled: action.disabled,
              onSelect: () => runAction(action),
            })),
          }))}
        />
      )}
    </div>
  )
}

// Accessible name for the whole open context menu -- read from the target itself so it
// never needs the caller own describe()/caption lookups this component otherwise has no
// access to.
function menuLabelFor(target: ClickTarget): string {
  switch (target.kind) {
    case "member": {
      const boundary = subtotalBoundary(target.member)
      const caption = boundary === 0 ? (target.member.isGrandTotal ? "Grand Total" : "Total") : (target.member.displayValues[boundary - 1] ?? "")
      return "Actions for " + (caption || "(Blank)")
    }
    case "fieldHeader":
      return "Actions for field header"
    case "measureCell":
      return "Actions for " + target.measure.caption + " value"
    case "measureHeader":
      return "Actions for " + target.measure.caption
  }
}

function emptyMember(): AxisMember {
  return { values: [], displayValues: [], isSubtotal: false, isGrandTotal: false, rolledUpFields: [] }
}

function cellClassNames(base: string, isSubtotal: boolean, isGrandTotal: boolean): string {
  return [base, isGrandTotal ? base + "--grand-total" : isSubtotal ? base + "--subtotal" : ""].filter(Boolean).join(" ")
}

function cellDataClassNames(cell: CellValue, dataType: string | undefined, isSubtotal: boolean, isGrandTotal: boolean): string {
  const numeric = dataType === "int64" || dataType === "double" || dataType === "decimal"
  return [
    "crosstab-grid__cell",
    numeric ? "crosstab-grid__cell--numeric" : "",
    cell.isBlank ? "crosstab-grid__cell--blank" : "",
    isGrandTotal ? "crosstab-grid__cell--grand-total" : isSubtotal ? "crosstab-grid__cell--subtotal" : "",
  ]
    .filter(Boolean)
    .join(" ")
}
