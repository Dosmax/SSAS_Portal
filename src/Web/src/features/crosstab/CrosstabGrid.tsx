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

import { useMemo } from "react"
import type { AxisMember, CellValue, QueryResult } from "../../api/types"
import type { DrillState, SortableAxis } from "../../state/analysisState"
import { useWindowedList } from "../explorer/useWindowedList"
import "./crosstab.css"

const ROW_HEIGHT = 32
const ROW_HEADER_COLUMN_WIDTH = 160
const DRILL_KEY_SEPARATOR = "\u0001"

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
        <thead>
          {result.columnFields.map((field, fieldIndex) => (
            <tr key={field.objectId} style={{ height: ROW_HEIGHT }}>
              <th
                scope="col"
                colSpan={rowFieldCount}
                className="crosstab-grid__corner"
                style={{ top: fieldIndex * ROW_HEIGHT, left: 0 }}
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
            <th
              scope="col"
              colSpan={rowFieldCount}
              className="crosstab-grid__corner"
              style={{ top: result.columnFields.length * ROW_HEIGHT, left: 0 }}
              aria-hidden={result.columnFields.length !== 0}
            >
              {result.columnFields.length === 0 ? "Total" : ""}
            </th>
            {displayColumns.flatMap((_member, columnIndex) =>
              (result.measures.length > 0 ? result.measures : [{ objectId: "measure", caption: "Value", dataType: "string", formatString: null }]).map(
                (measure) => (
                  <th
                    key={columnIndex + "-" + measure.objectId}
                    scope="col"
                    className="crosstab-grid__measure-header"
                    style={{ top: result.columnFields.length * ROW_HEIGHT }}
                  >
                    {measure.caption}
                  </th>
                ),
              ),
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
                  return (
                    <th
                      key={fieldIndex}
                      scope="row"
                      className={cellClassNames("crosstab-grid__row-header", rowMember.isSubtotal, rowMember.isGrandTotal)}
                      style={{ left: fieldIndex * ROW_HEADER_COLUMN_WIDTH, paddingLeft: 8 + fieldIndex * 14 }}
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
                {displayColumnOriginalIndices.flatMap((originalColumnIndex) => {
                  const columnCells: CellValue[] = result.cells[originalRowIndex]?.[originalColumnIndex] ?? []
                  return columnCells.map((cell, measureIndex) => (
                    <td
                      key={originalColumnIndex + "-" + measureIndex}
                      className={cellDataClassNames(cell, result.measures[measureIndex]?.dataType)}
                      title={String(cell.raw ?? "")}
                    >
                      {cell.isBlank ? "" : cell.display}
                    </td>
                  ))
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

function cellDataClassNames(cell: CellValue, dataType: string | undefined): string {
  const numeric = dataType === "int64" || dataType === "double" || dataType === "decimal"
  return ["crosstab-grid__cell", numeric ? "crosstab-grid__cell--numeric" : "", cell.isBlank ? "crosstab-grid__cell--blank" : ""]
    .filter(Boolean)
    .join(" ")
}
