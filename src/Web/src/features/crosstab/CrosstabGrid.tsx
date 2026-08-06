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

import { useLayoutEffect, useMemo, useRef, useState } from "react"
import type { AxisMember, CellValue, QueryResult } from "../../api/types"
import type { DrillState, SortableAxis } from "../../state/analysisState"
import { useWindowedList } from "../explorer/useWindowedList"
import "./crosstab.css"

const ROW_HEIGHT = 32
// UI review finding: these defaults truncated nearly every realistic caption in the
// Adventure Works sample model ("Internet Total Sales" -> "Internet Total S...",
// "Product Category Name" -> "Product Category ...") before the user ever touched a
// resize handle, making similarly-prefixed columns indistinguishable at a glance. Both
// still just defaults -- ColumnResizeHandle lets the user resize either narrower or wider.
const ROW_HEADER_COLUMN_WIDTH = 190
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
const DRILL_KEY_SEPARATOR = "\u0001"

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

export interface CrosstabGridProps {
  readonly result: QueryResult
  readonly drill?: DrillState
  readonly onDrillDown?: (axis: SortableAxis, key: string) => void
  readonly onDrillUp?: (axis: SortableAxis, key: string) => void
}

const EMPTY_DRILL: DrillState = { collapsedRowKeys: [], collapsedColumnKeys: [] }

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

// Count of a member own leading not-rolled-up fields: for a full detail member this
// equals its field count; for a subtotal it is the index of the first rolled-up field;
// for the grand total it is 0. Derived from member.rolledUpFields (explicit per-field
// server signal), NOT from value nullness -- a genuinely-null detail-level value must not
// be mistaken for a subtotal-rollup boundary.
function subtotalBoundary(member: AxisMember): number {
  const idx = member.rolledUpFields.findIndex((rolledUp) => rolledUp)
  return idx === -1 ? member.values.length : idx
}

function collapseKeyFor(member: AxisMember): string {
  return member.values.slice(0, subtotalBoundary(member)).join(DRILL_KEY_SEPARATOR)
}

function isHiddenByCollapse(member: AxisMember, collapsedKeys: ReadonlySet<string>): boolean {
  if (collapsedKeys.size === 0) return false
  const boundary = subtotalBoundary(member)
  for (let len = 1; len < boundary; len += 1) {
    const prefix = member.values.slice(0, len)
    if (collapsedKeys.has(prefix.join(DRILL_KEY_SEPARATOR))) return true
  }
  return false
}

export function CrosstabGrid(props: CrosstabGridProps) {
  const { result, onDrillDown, onDrillUp } = props
  const drill = props.drill ?? EMPTY_DRILL
  const rowFieldCount = Math.max(1, result.rowFields.length)
  const measureCount = Math.max(1, result.measures.length)
  const columnHeaderRowCount = result.columnFields.length + 1

  // Sparse: only fields/columns the user has actually dragged/keyboard-resized get an
  // entry; everything else falls back to ROW_HEADER_COLUMN_WIDTH (row fields) or the
  // browser's own content-based auto width (data/measure columns, key
  // "<originalColumnIndex>-<measureIndex>", matching the <td> key below).
  const [rowHeaderWidths, setRowHeaderWidths] = useState<Record<number, number>>({})
  const [columnWidths, setColumnWidths] = useState<Record<string, number>>({})

  const rowHeaderWidthFor = (fieldIndex: number) => rowHeaderWidths[fieldIndex] ?? ROW_HEADER_COLUMN_WIDTH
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
    for (let fieldIndex = 0; fieldIndex < rowFieldCount; fieldIndex += 1) {
      lefts.push(acc)
      acc += rowHeaderWidthFor(fieldIndex)
    }
    return lefts
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [rowFieldCount, rowHeaderWidths])
  const totalRowHeaderWidth = rowHeaderLefts.length > 0 ? rowHeaderLefts[rowHeaderLefts.length - 1] + rowHeaderWidthFor(rowFieldCount - 1) : 0

  const collapsedRowKeys = useMemo(() => new Set(drill.collapsedRowKeys), [drill.collapsedRowKeys])
  const collapsedColumnKeys = useMemo(() => new Set(drill.collapsedColumnKeys), [drill.collapsedColumnKeys])

  const visibleRowIndices = useMemo(
    () => result.rowAxis.map((_, i) => i).filter((i) => !isHiddenByCollapse(result.rowAxis[i], collapsedRowKeys)),
    [result.rowAxis, collapsedRowKeys],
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
          {Array.from({ length: rowFieldCount }).map((_, fieldIndex) => (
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
          {result.columnFields.map((field, fieldIndex) => (
            <tr key={field.objectId} style={{ height: ROW_HEIGHT }}>
              <th
                scope="col"
                colSpan={rowFieldCount}
                className="crosstab-grid__corner"
                style={{ top: fieldIndex * ROW_HEIGHT, left: 0, width: totalRowHeaderWidth }}
                aria-hidden={fieldIndex !== 0}
              >
                {fieldIndex === 0 ? field.caption : ""}
              </th>
              {displayColumns.map((member, columnIndex) => {
                const boundary = subtotalBoundary(member)
                const showToggle = hasRealColumns && member.isSubtotal && !member.isGrandTotal && fieldIndex === boundary - 1
                const key = collapseKeyFor(member)
                const collapsed = collapsedColumnKeys.has(key)
                return (
                  <th
                    key={columnIndex}
                    scope="colgroup"
                    colSpan={measureCount}
                    className={cellClassNames("crosstab-grid__column-header", member.isSubtotal, member.isGrandTotal)}
                    style={{ top: fieldIndex * ROW_HEIGHT }}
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
                  </th>
                )
              })}
            </tr>
          ))}
          <tr style={{ height: ROW_HEIGHT }}>
            {Array.from({ length: rowFieldCount }).map((_, fieldIndex) => {
              const label = result.rowFields[fieldIndex]?.caption ?? "Total"
              const width = rowHeaderWidthFor(fieldIndex)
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
                >
                  {label}
                  <ColumnResizeHandle currentWidth={width} onResize={(next) => setRowHeaderWidth(fieldIndex, next)} label={label} />
                </th>
              )
            })}
            {displayColumns.flatMap((_member, columnIndex) =>
              measuresForHeader.map((measure, measureIndex) => {
                const widthKey = columnIndex + "-" + measureIndex
                const width = columnWidths[widthKey] ?? MEASURE_COLUMN_DEFAULT_WIDTH
                return (
                  <th
                    key={columnIndex + "-" + measure.objectId}
                    scope="col"
                    className="crosstab-grid__measure-header"
                    style={{ top: result.columnFields.length * ROW_HEIGHT, width, minWidth: width, maxWidth: width }}
                    aria-label={measure.caption}
                  >
                    {measure.caption}
                    <ColumnResizeHandle currentWidth={width} onResize={(next) => setColumnWidth(widthKey, next)} label={measure.caption} />
                  </th>
                )
              }),
            )}
          </tr>
        </thead>
        <tbody>
          {topPadding > 0 && (
            <tr aria-hidden="true" style={{ height: topPadding }}>
              <td colSpan={rowFieldCount + totalLeafColumns} />
            </tr>
          )}
          {visibleItems.map(({ item: rowMember, index: visibleRowIndex }) => {
            const originalRowIndex = visibleRowIndices[visibleRowIndex]
            return (
              <tr key={originalRowIndex} style={{ height: ROW_HEIGHT }}>
                {Array.from({ length: rowFieldCount }).map((_, fieldIndex) => {
                  const boundary = subtotalBoundary(rowMember)
                  const showToggle = rowMember.isSubtotal && !rowMember.isGrandTotal && fieldIndex === boundary - 1
                  const key = collapseKeyFor(rowMember)
                  const collapsed = collapsedRowKeys.has(key)
                  const fieldWidth = rowHeaderWidthFor(fieldIndex)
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
                    >
                      {showToggle && (
                        <button
                          type="button"
                          className="crosstab-grid__drill-toggle"
                          aria-label={(collapsed ? "Expand " : "Collapse ") + rowHeaderLabel(rowMember, fieldIndex)}
                          onClick={() => handleToggleRow(rowMember)}
                        >
                          <span aria-hidden="true">{collapsed ? "+" : "-"}</span>
                        </button>
                      )}
                      {rowHeaderLabel(rowMember, fieldIndex)}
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
                    return (
                      <td
                        key={originalColumnIndex + "-" + measureIndex}
                        className={cellDataClassNames(cell, result.measures[measureIndex]?.dataType, isSubtotal, isGrandTotal)}
                        title={String(cell.raw ?? "")}
                        style={width !== undefined ? { width, minWidth: width, maxWidth: width } : undefined}
                      >
                        {cell.isBlank ? "" : cell.display}
                      </td>
                    )
                  })
                })}
              </tr>
            )
          })}
          {bottomPadding > 0 && (
            <tr aria-hidden="true" style={{ height: bottomPadding }}>
              <td colSpan={rowFieldCount + totalLeafColumns} />
            </tr>
          )}
        </tbody>
      </table>
    </div>
  )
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
