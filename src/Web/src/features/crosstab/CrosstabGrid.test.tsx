import { act, cleanup, fireEvent, render, screen } from "@testing-library/react"
import { axe } from "jest-axe"
import { describe, expect, it, vi } from "vitest"
import { CrosstabGrid } from "./CrosstabGrid"
import type { AxisMember, CellValue, QueryResult } from "../../api/types"
import { createEmptyDefinition, type AnalysisCommand, type AnalysisDefinition } from "../../state/analysisState"
import { joinValuePrefix } from "./drillLevels"
import { useAnalysisHistory } from "../../state/historyStore"

// Default rolledUpFields mirrors the old null-inference behavior (a null entry is a
// rollup) so existing fixtures below -- which only ever use null to mean "rolled up" --
// keep working unchanged. Tests that need a genuinely-null (non-rollup) value must pass an
// explicit rolledUpFields override.
function member(values: (string | null)[], overrides?: Partial<AxisMember>): AxisMember {
  return {
    values,
    displayValues: values,
    isSubtotal: false,
    isGrandTotal: false,
    rolledUpFields: values.map((v) => v === null),
    ...overrides,
  }
}

function cell(raw: unknown, display: string, isBlank = false): CellValue {
  return { raw, display, isBlank }
}

function baseResult(overrides?: Partial<QueryResult>): QueryResult {
  return {
    stateRevision: 1,
    correlationId: "corr-1",
    modelId: "model-1",
    fingerprint: "fp",
    elapsed: "00:00:00.0100000",
    rowFields: [{ objectId: "column::Date::CalendarYear", caption: "Year", dataType: "int64" }],
    columnFields: [{ objectId: "column::Product::Category", caption: "Category", dataType: "string" }],
    measures: [{ objectId: "measure::Sales::Amount", caption: "Amount", dataType: "double", formatString: null }],
    rowAxis: [member(["2012"])],
    columnAxis: [member(["Bikes"])],
    cells: [[[cell(100, "100")]]],
    warnings: [],
    truncatedByRowLimit: false,
    truncatedByCellLimit: false,
    ...overrides,
  }
}

describe("CrosstabGrid", () => {
  it("renders row headers, column headers, measure headers, and cell values from a QueryResult", () => {
    render(<CrosstabGrid result={baseResult()} />)

    expect(screen.getByRole("columnheader", { name: "Bikes" })).toBeInTheDocument()
    expect(screen.getByRole("columnheader", { name: "Amount" })).toBeInTheDocument()
    expect(screen.getByRole("rowheader", { name: "2012" })).toBeInTheDocument()
    expect(screen.getByText("100")).toBeInTheDocument()
  })

  // Regression test for a real horizontal-scroll bug (reported in production): sticky
  // row-header columns and measure/data columns drifted out of sync and visually
  // overlapped once the grid needed horizontal scroll. Root cause had two parts:
  // (1) table-layout: auto only treats a cell's width as a HINT the browser's column-
  // sizing algorithm can override, so the actually-rendered column width could silently
  // drift from the width this component's own sticky `left` offsets are computed from --
  // fixed by table-layout: fixed (crosstab.css) with this <colgroup> as the single,
  // authoritative width source for every column, verified below; (2) a CSS specificity
  // bug made ".crosstab-grid__corner"'s intended z-index: 3 lose to the more specific
  // ".crosstab-grid thead th { z-index: 2 }", so a sticky row-header column rendered
  // BEHIND (not above) a scrolled measure column instead of clipping it. Neither cause is
  // observable through jsdom (no real layout/paint, so getBoundingClientRect and resolved
  // stylesheet cascade don't reflect crosstab.css) -- this test covers the parts that are
  // meaningfully verifiable here (colgroup is the sole width source and stays in sync with
  // the same state a resize updates); the actual pixel-level "no visual overlap at any
  // scroll position" behavior was verified manually against the real running app with
  // Playwright at the start/middle/end of the scroll range, with screenshots, before and
  // after the fix.
  it("renders a <colgroup> with one authoritative <col> per row-header field and per measure column, matching header/body's own width keys", () => {
    const result = baseResult({
      rowFields: [
        { objectId: "column::Customer::Id", caption: "Customer Id", dataType: "int64" },
        { objectId: "column::Customer::Title", caption: "Title", dataType: "string" },
      ],
      columnFields: [],
      columnAxis: [],
      measures: [
        { objectId: "measure::Sales::Amount", caption: "Amount", dataType: "double", formatString: null },
        { objectId: "measure::Sales::Margin", caption: "Margin", dataType: "double", formatString: null },
      ],
      rowAxis: [member(["11000", "Mr."])],
      cells: [[[cell(100, "100"), cell(20, "20")]]],
    })

    const { container } = render(<CrosstabGrid result={result} />)

    const cols = container.querySelectorAll("colgroup col")
    // 2 row-header fields + 2 measures (1 display column x 2 measures) = 4.
    expect(cols).toHaveLength(4)
    // Row-header <col>s default to ROW_HEADER_COLUMN_WIDTH (190); every <col> must have a
    // real positive width -- a zero/undefined width here is exactly the class of bug that
    // let a column collapse to nothing during the reported horizontal-scroll breakage.
    for (const col of cols) {
      const width = (col as HTMLElement).style.width
      expect(width).not.toBe("")
      expect(Number.parseInt(width, 10)).toBeGreaterThan(0)
    }
    expect((cols[0] as HTMLElement).style.width).toBe("190px")
    expect((cols[1] as HTMLElement).style.width).toBe("190px")
    // Un-resized measure columns get the deterministic MEASURE_COLUMN_DEFAULT_WIDTH
    // (170px), never an unset/auto width -- table-layout: fixed requires every column to
    // have a real width up front, not just the ones the user happened to resize.
    expect((cols[2] as HTMLElement).style.width).toBe("170px")
    expect((cols[3] as HTMLElement).style.width).toBe("170px")
  })

  it("keeps the <colgroup> in sync after a row-header column is resized (single source of truth for header/body/col widths)", () => {
    const result = baseResult({
      rowFields: [{ objectId: "column::Customer::Id", caption: "Customer Id", dataType: "int64" }],
      columnFields: [],
      columnAxis: [],
      rowAxis: [member(["11000"])],
      cells: [[[cell(100, "100")]]],
    })

    const { container } = render(<CrosstabGrid result={result} />)

    const handle = screen.getByRole("separator", { name: "Resize Customer Id column" })
    fireEvent.pointerDown(handle, { clientX: 100 })
    act(() => {
      window.dispatchEvent(new PointerEvent("pointermove", { clientX: 260 }))
    })
    act(() => {
      window.dispatchEvent(new PointerEvent("pointerup"))
    })

    const rowHeaderCol = container.querySelector("colgroup col") as HTMLElement
    const rowHeaderCell = screen.getByRole("rowheader", { name: "11000" })
    // jsdom's getBoundingClientRect always reports 0 (no real layout engine), so the
    // resize handle's own "measure the real rendered width" start point is 0 here, not
    // 160 -- the resulting width is exactly the pointer's clientX delta (260 - 100).
    // The <col> (authoritative for table-layout: fixed) and the body cell's own inline
    // width must never disagree -- that drift is exactly what broke sticky offsets before.
    expect(rowHeaderCol.style.width).toBe("160px")
    expect(rowHeaderCell).toHaveStyle({ width: "160px" })
  })

  it("shows each row field's own caption as a header, not a single merged corner cell", () => {
    const result = baseResult({
      rowFields: [
        { objectId: "column::Customer::Gender", caption: "Gender", dataType: "string" },
        { objectId: "column::Customer::MaritalStatus", caption: "Marital Status", dataType: "string" },
      ],
      columnFields: [],
      columnAxis: [],
      rowAxis: [member(["M", "S"])],
      cells: [[[cell(10, "10")]]],
    })

    render(<CrosstabGrid result={result} />)

    expect(screen.getByRole("columnheader", { name: "Gender" })).toBeInTheDocument()
    expect(screen.getByRole("columnheader", { name: "Marital Status" })).toBeInTheDocument()
  })

  it("resizes a row-header column via pointer drag on its resize handle", () => {
    render(<CrosstabGrid result={baseResult()} />)

    const handle = screen.getByRole("separator", { name: "Resize Year column" })
    fireEvent.pointerDown(handle, { clientX: 100 })
    // Dispatched directly on window (not via a testing-library helper on a rendered
    // element), so React 18 automatic batching schedules the resulting state update
    // asynchronously -- act() flushes it before the assertions below read the DOM.
    act(() => {
      window.dispatchEvent(new PointerEvent("pointermove", { clientX: 300 }))
    })
    act(() => {
      window.dispatchEvent(new PointerEvent("pointerup"))
    })

    expect(handle).toHaveAttribute("aria-valuenow", "200")
    expect(screen.getByRole("rowheader", { name: "2012" })).toHaveStyle({ width: "200px" })
  })

  it("resizes a measure column via ArrowRight/ArrowLeft while its resize handle is focused (keyboard equivalent of drag)", () => {
    render(<CrosstabGrid result={baseResult()} />)

    const handle = screen.getByRole("separator", { name: "Resize Amount column" })
    handle.focus()
    fireEvent.keyDown(handle, { key: "ArrowRight" })

    expect(handle).toHaveAttribute("aria-valuenow", "16")
    expect(screen.getByText("100").closest("td")).toHaveStyle({ width: "16px" })
  })

  it("applies subtotal and grand-total styling classes to row and column headers", () => {
    const result = baseResult({
      rowAxis: [
        member(["2012"]),
        member([null], { isSubtotal: true, isGrandTotal: false }),
        member([null], { isSubtotal: true, isGrandTotal: true }),
      ],
      columnAxis: [
        member(["Bikes"]),
        member([null], { isSubtotal: true, isGrandTotal: true }),
      ],
      cells: [
        [[cell(100, "100")], [cell(10, "10")]],
        [[cell(50, "50")], [cell(5, "5")]],
        [[cell(150, "150")], [cell(15, "15")]],
      ],
    })

    render(<CrosstabGrid result={result} />)

    const subtotalRowHeader = screen.getByRole("rowheader", { name: "Total" })
    expect(subtotalRowHeader).toHaveClass("crosstab-grid__row-header--subtotal")

    const grandTotalRowHeader = screen.getByRole("rowheader", { name: "Grand Total" })
    expect(grandTotalRowHeader).toHaveClass("crosstab-grid__row-header--grand-total")

    const grandTotalColumnHeader = screen.getByRole("columnheader", { name: "Grand Total" })
    expect(grandTotalColumnHeader).toHaveClass("crosstab-grid__column-header--grand-total")

    // UI review finding: the value <td> cells themselves must carry the matching
    // modifier class too, not just the row/column header labels -- a Grand Total number
    // previously looked identical to any ordinary data cell.
    expect(screen.getByText("100")).not.toHaveClass("crosstab-grid__cell--subtotal", "crosstab-grid__cell--grand-total")
    expect(screen.getByText("10")).toHaveClass("crosstab-grid__cell--grand-total") // detail row x grand-total column
    expect(screen.getByText("50")).toHaveClass("crosstab-grid__cell--subtotal") // subtotal row x detail column
    expect(screen.getByText("150")).toHaveClass("crosstab-grid__cell--grand-total") // grand-total row x detail column
    expect(screen.getByText("15")).toHaveClass("crosstab-grid__cell--grand-total") // grand-total row x grand-total column
  })

  it("renders blank cells as empty, not the literal display text, when cell.isBlank is true", () => {
    const result = baseResult({ cells: [[[cell(null, "SHOULD_NOT_RENDER", true)]]] })

    render(<CrosstabGrid result={result} />)

    expect(screen.queryByText("SHOULD_NOT_RENDER")).not.toBeInTheDocument()
    const blankCell = document.querySelector(".crosstab-grid__cell--blank")
    expect(blankCell).not.toBeNull()
    expect(blankCell).toHaveTextContent("")
  })

  it("right-aligns numeric measure cells via a numeric modifier class", () => {
    const result = baseResult({
      measures: [{ objectId: "measure::Sales::Amount", caption: "Amount", dataType: "double", formatString: null }],
      cells: [[[cell(100, "100")]]],
    })

    render(<CrosstabGrid result={result} />)

    expect(screen.getByText("100")).toHaveClass("crosstab-grid__cell--numeric")
  })

  it("virtualizes the row axis for large row counts, rendering fewer <tr> row-header cells than the full row count", () => {
    const rowCount = 60
    const result = baseResult({
      columnFields: [],
      columnAxis: [],
      rowAxis: Array.from({ length: rowCount }, (_, i) => member([`Row ${i}`])),
      cells: Array.from({ length: rowCount }, (_, i) => [[cell(i, String(i))]]),
    })

    const { container } = render(<CrosstabGrid result={result} />)

    const renderedRowHeaders = container.querySelectorAll(".crosstab-grid__row-header")
    expect(renderedRowHeaders.length).toBeGreaterThan(0)
    expect(renderedRowHeaders.length).toBeLessThan(rowCount)

    // A spacer row accounts for the height of the rows not currently rendered, so the
    // scrollable area still reflects the true row count.
    const spacerRows = container.querySelectorAll('tr[aria-hidden="true"]')
    expect(spacerRows.length).toBeGreaterThan(0)
  })

  // TASK-0016 performance slice: regression guard at the documented ceiling
  // (src/Domain's QueryLimits, docs/architecture/BACKEND.md "50,000 source rows,
  // 100,000 rendered cells") -- 50,000 rows x 2 measures = 100,000 cells, the largest
  // result SSAS is ever allowed to hand back. Proves virtualization actually engages at
  // this scale (not just the small n=60 sample above) and that no O(n^2)-class
  // computation sneaks into the render path as row count grows. jsdom has no real layout
  // engine, so this is a floor on catching an algorithmic regression, not a real-browser
  // paint/scroll timing measurement -- see this task's own report for real-browser
  // verification against the actually-running app.
  it("stays fast and keeps the rendered DOM bounded at the documented 50,000-row / 100,000-cell ceiling", () => {
    const rowCount = 50_000
    const result = baseResult({
      columnFields: [],
      columnAxis: [],
      measures: [
        { objectId: "measure::Sales::Amount", caption: "Amount", dataType: "double", formatString: null },
        { objectId: "measure::Sales::Margin", caption: "Margin", dataType: "double", formatString: null },
      ],
      rowAxis: Array.from({ length: rowCount }, (_, i) => member([`Row ${i}`])),
      cells: Array.from({ length: rowCount }, (_, i) => [[cell(i, String(i)), cell(i, String(i))]]),
    })

    const start = performance.now()
    const { container } = render(<CrosstabGrid result={result} />)
    const elapsedMs = performance.now() - start

    // Generous budget for a component-test (jsdom) render of the full pipeline (windowed-
    // range computation, collapse-visibility scan, colgroup, header rows): this is meant
    // to catch a catastrophic O(n^2)-class regression, not to assert a tight perf number.
    expect(elapsedMs).toBeLessThan(3000)

    // Only a small window of rows should ever be in the DOM at once, regardless of the
    // true row count -- the whole point of virtualization.
    const renderedRowHeaders = container.querySelectorAll(".crosstab-grid__row-header")
    expect(renderedRowHeaders.length).toBeGreaterThan(0)
    expect(renderedRowHeaders.length).toBeLessThan(200)

    // <colgroup> width source (TASK-0016 horizontal-scroll fix) must still be exactly
    // 1 row-header field + 2 measure columns, independent of row count.
    expect(container.querySelectorAll("colgroup col")).toHaveLength(3)
  })

  it("has no automated accessibility violations on a representative result with totals", async () => {
    const result = baseResult({
      rowAxis: [member(["2012"]), member([null], { isSubtotal: true, isGrandTotal: true })],
      cells: [[[cell(100, "100")]], [[cell(100, "100")]]],
    })

    const { container } = render(<CrosstabGrid result={result} />)

    const results = await axe(container, { rules: { region: { enabled: false } } })
    expect(results).toHaveNoViolations()
  })

  it("shows a collapse toggle on a subtotal row header and hides its detail children when collapsed", () => {
    const result = baseResult({
      rowFields: [
        { objectId: "column::Product::Category", caption: "Category", dataType: "string" },
        { objectId: "column::Product::Subcategory", caption: "Subcategory", dataType: "string" },
      ],
      columnFields: [],
      columnAxis: [],
      rowAxis: [
        member(["Bikes", "Mountain"]),
        member(["Bikes", null], { isSubtotal: true, isGrandTotal: false }),
        member(["Clothing", "Jerseys"]),
        member([null, null], { isSubtotal: true, isGrandTotal: true }),
      ],
      cells: [[[cell(10, "10")]], [[cell(10, "10")]], [[cell(20, "20")]], [[cell(30, "30")]]],
    })

    const { rerender } = render(
      <CrosstabGrid result={result} drill={{ collapsedRowKeys: [], collapsedColumnKeys: [] }} onDrillDown={() => {}} onDrillUp={() => {}} />,
    )

    expect(screen.getByRole("rowheader", { name: /Mountain/ })).toBeInTheDocument()
    expect(screen.getByRole("button", { name: /Collapse Bikes/ })).toBeInTheDocument()

    rerender(
      <CrosstabGrid
        result={result}
        drill={{ collapsedRowKeys: ["Bikes"], collapsedColumnKeys: [] }}
        onDrillDown={() => {}}
        onDrillUp={() => {}}
      />,
    )

    expect(screen.queryByRole("rowheader", { name: /Mountain/ })).not.toBeInTheDocument()
    // The subtotal row itself, and unrelated detail rows, remain visible.
    expect(screen.getByRole("rowheader", { name: /^Bikes/ })).toBeInTheDocument()
    expect(screen.getByRole("rowheader", { name: /Jerseys/ })).toBeInTheDocument()
    expect(screen.getAllByRole("rowheader", { name: /^Grand Total/ }).length).toBeGreaterThan(0)
    expect(screen.getByRole("button", { name: /Expand Bikes/ })).toBeInTheDocument()
  })

  it("calls onDrillDown with the collapse key when the toggle is activated", () => {
    const result = baseResult({
      rowFields: [
        { objectId: "column::Product::Category", caption: "Category", dataType: "string" },
        { objectId: "column::Product::Subcategory", caption: "Subcategory", dataType: "string" },
      ],
      columnFields: [],
      columnAxis: [],
      rowAxis: [member(["Bikes", "Mountain"]), member(["Bikes", null], { isSubtotal: true, isGrandTotal: false })],
      cells: [[[cell(10, "10")]], [[cell(10, "10")]]],
    })

    const onDrillDown = vi.fn()
    render(
      <CrosstabGrid
        result={result}
        drill={{ collapsedRowKeys: [], collapsedColumnKeys: [] }}
        onDrillDown={onDrillDown}
        onDrillUp={() => {}}
      />,
    )

    fireEvent.click(screen.getByRole("button", { name: /Collapse Bikes/ }))
    expect(onDrillDown).toHaveBeenCalledWith("rows", "Bikes")
  })

  it("never renders a collapse toggle for the grand total row", () => {
    const result = baseResult({
      rowAxis: [member(["2012"]), member([null], { isSubtotal: true, isGrandTotal: true })],
      cells: [[[cell(100, "100")]], [[cell(100, "100")]]],
    })

    render(<CrosstabGrid result={result} />)

    expect(screen.queryByRole("button", { name: /Collapse/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("button", { name: /Expand/ })).not.toBeInTheDocument()
  })

  // Finding 3 (code-reviewer): a genuinely-null detail-level value must never be
  // mistaken for a subtotal-rollup placeholder just because its value happens to be null.
  // rolledUpFields (not value nullness) is the only signal used to decide subtotal-ness.
  it("does not treat a genuinely-null detail-level value as a subtotal boundary", () => {
    const result = baseResult({
      rowFields: [
        { objectId: "column::Product::Category", caption: "Category", dataType: "string" },
        { objectId: "column::Product::Subcategory", caption: "Subcategory", dataType: "string" },
      ],
      columnFields: [],
      columnAxis: [],
      rowAxis: [
        // A genuine blank/unknown subcategory -- NOT a subtotal rollup: isSubtotal is
        // false and every field's rolledUpFields entry is false, even though the second
        // value is null.
        member(["Bikes", null], { isSubtotal: false, isGrandTotal: false, rolledUpFields: [false, false] }),
      ],
      cells: [[[cell(10, "10")]]],
    })

    render(<CrosstabGrid result={result} />)

    // No collapse/expand toggle: this is a genuine detail row, not a subtotal.
    expect(screen.queryByRole("button", { name: /Collapse/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("button", { name: /Expand/ })).not.toBeInTheDocument()
    // The genuinely-null field must never render the "Total" placeholder.
    expect(screen.queryByRole("rowheader", { name: "Total" })).not.toBeInTheDocument()
    expect(screen.getByRole("rowheader", { name: /^Bikes/ })).toBeInTheDocument()
  })

  // Test gap (code-reviewer): virtualization threshold combined with an active mid-list
  // collapse -- proves visible-row index remapping (visibleRowIndices) stays correct once
  // useWindowedList starts windowing, not just when every row fits unvirtualized.
  it("keeps virtualized row index remapping correct when a mid-list collapse hides rows above the virtualization threshold", () => {
    const rowFields = [
      { objectId: "column::Product::Category", caption: "Category", dataType: "string" },
      { objectId: "column::Product::Subcategory", caption: "Subcategory", dataType: "string" },
    ]
    const collapsedGroupSize = 5
    const detailCategoryCount = 50

    const rowAxis: AxisMember[] = [
      member(["Collapsed", null], { isSubtotal: true, isGrandTotal: false }),
      ...Array.from({ length: collapsedGroupSize }, (_, i) => member(["Collapsed", `Sub${i}`])),
      ...Array.from({ length: detailCategoryCount }, (_, i) => member([`Cat${i}`, "X"])),
    ]
    const cells = rowAxis.map((_, i) => [[cell(i, String(i))]])

    const result = baseResult({ rowFields, columnFields: [], columnAxis: [], rowAxis, cells })

    render(
      <CrosstabGrid
        result={result}
        drill={{ collapsedRowKeys: ["Collapsed"], collapsedColumnKeys: [] }}
        // Pinned to the tabular layout because the assertions below are tabular-layout
        // facts: they read a PARENT value ("Cat0") off a detail row's header, which
        // compact form deliberately never repeats. The remapping being tested is
        // layout-independent; the compact equivalent is covered separately below.
        rowLayout="tabular"
        onDrillDown={() => {}}
        onDrillUp={() => {}}
      />,
    )

    // The visible (post-collapse) row count is 51 (1 subtotal + 50 details), above the
    // grid's own virtualization threshold of 40 -- so this only actually exercises
    // useWindowedList's windowing path (confirmed below via a spacer row) rather than
    // rendering everything unvirtualized.
    expect(screen.queryByRole("rowheader", { name: /Sub0/ })).not.toBeInTheDocument()
    expect(screen.getByRole("rowheader", { name: "Collapsed" })).toBeInTheDocument()
    expect(screen.getByRole("rowheader", { name: "Cat0" })).toBeInTheDocument()
    // Cat0 is at original rowAxis/cells index (1 subtotal + collapsedGroupSize) -- its own
    // cell value must appear unshifted despite the still-hidden collapsed siblings ahead
    // of it in the original array.
    expect(screen.getByText(String(1 + collapsedGroupSize))).toBeInTheDocument()

    const spacerRows = document.querySelectorAll('tr[aria-hidden="true"]')
    expect(spacerRows.length).toBeGreaterThan(0)
  })
})

// Compact form: a nested row axis renders as ONE tree column instead of one grid column
// per level, the way a spreadsheet pivot table's Compact Form does.
//
// The fixture below mirrors what the real server actually returns, verified against the
// live SSAS instance: a depth-first pre-order walk (grand total, then each parent
// immediately followed by its own descendants), with `values` carrying stable member keys
// and `displayValues` the captions.
describe("CrosstabGrid compact row layout", () => {
  const ROW_FIELDS = [
    { objectId: "level::Account::Account OCG::L1", caption: "Account OCG L1", dataType: "string" },
    { objectId: "level::Account::Account OCG::L2", caption: "Account OCG L2", dataType: "string" },
    { objectId: "level::Account::Account OCG::Account", caption: "Account OCG", dataType: "string" },
  ]

  // COMPENSATION > EMPLOYEE BENEFITS > two leaf accounts, plus a sibling parent.
  const ROW_AXIS: AxisMember[] = [
    member([null, null, null], { isSubtotal: true, isGrandTotal: true }),
    member(["COMPENSATION", null, null], { isSubtotal: true }),
    member(["COMPENSATION", "EMPLOYEE BENEFITS", null], { isSubtotal: true }),
    member(["COMPENSATION", "EMPLOYEE BENEFITS", "3900041"]),
    member(["COMPENSATION", "EMPLOYEE BENEFITS", "3900061"]),
    member(["SUPPLIES", null, null], { isSubtotal: true }),
    member(["SUPPLIES", "MEDICAL", null], { isSubtotal: true }),
  ]

  function compactResult(overrides?: Partial<QueryResult>): QueryResult {
    return baseResult({
      rowFields: ROW_FIELDS,
      columnFields: [],
      columnAxis: [],
      rowAxis: ROW_AXIS,
      cells: ROW_AXIS.map((_, i) => [[cell(i * 100, String(i * 100))]]),
      ...overrides,
    })
  }

  function renderCompact(props?: Partial<React.ComponentProps<typeof CrosstabGrid>>) {
    const onDrillDown = vi.fn()
    const onDrillUp = vi.fn()
    render(
      <CrosstabGrid
        result={compactResult()}
        drill={{ collapsedRowKeys: [], collapsedColumnKeys: [] }}
        onDrillDown={onDrillDown}
        onDrillUp={onDrillUp}
        {...props}
      />,
    )
    return { onDrillDown, onDrillUp }
  }

  it("renders one row-header column for the whole hierarchy, not one per level", () => {
    renderCompact()

    // The per-level column headings are gone; a single heading names the hierarchy the
    // levels all belong to, read from the documented level:: object-ID scheme.
    expect(screen.getByRole("columnheader", { name: "Account OCG" })).toBeInTheDocument()
    expect(screen.queryByRole("columnheader", { name: "Account OCG L1" })).not.toBeInTheDocument()
    expect(screen.queryByRole("columnheader", { name: "Account OCG L2" })).not.toBeInTheDocument()

    // One row-header cell per row, never one per level.
    const firstBodyRow = document.querySelectorAll("tbody tr")[0]
    expect(firstBodyRow.querySelectorAll("th").length).toBe(1)
  })

  it("shows each member by its own deepest label and never repeats the parent", () => {
    renderCompact()

    expect(screen.getByRole("rowheader", { name: /COMPENSATION/ })).toBeInTheDocument()
    expect(screen.getByRole("rowheader", { name: /EMPLOYEE BENEFITS/ })).toBeInTheDocument()
    expect(screen.getByRole("rowheader", { name: /3900041/ })).toBeInTheDocument()

    // The leaf's own header names ONLY the leaf -- its ancestors are the rows above it.
    const leaf = screen.getByRole("rowheader", { name: /3900041/ })
    expect(leaf.textContent).not.toMatch(/COMPENSATION/)
    expect(leaf.textContent).not.toMatch(/EMPLOYEE BENEFITS/)
  })

  it("indents each level deeper than its parent", () => {
    renderCompact()

    const paddingOf = (name: RegExp) =>
      Number.parseFloat((screen.getByRole("rowheader", { name }) as HTMLElement).style.paddingLeft)

    const parent = paddingOf(/^COMPENSATION/)
    const child = paddingOf(/^EMPLOYEE BENEFITS/)
    const leaf = paddingOf(/3900041/)

    expect(child).toBeGreaterThan(parent)
    expect(leaf).toBeGreaterThan(child)
  })

  it("puts an expand control only on members that actually have children", () => {
    renderCompact()

    // COMPENSATION and EMPLOYEE BENEFITS have descendants in the axis.
    expect(screen.getByRole("button", { name: "Collapse COMPENSATION" })).toBeInTheDocument()
    expect(screen.getByRole("button", { name: "Collapse EMPLOYEE BENEFITS" })).toBeInTheDocument()
    // SUPPLIES > MEDICAL is a subtotal with nothing beneath it in this result, so it gets
    // no control: an expand affordance that reveals nothing is worse than none.
    expect(screen.queryByRole("button", { name: "Collapse MEDICAL" })).not.toBeInTheDocument()
    // A leaf never gets one either.
    expect(screen.queryByRole("button", { name: /3900041/ })).not.toBeInTheDocument()
    // Nor does the grand total, whose collapse would hide the entire grid.
    expect(screen.queryByRole("button", { name: /Grand Total/ })).not.toBeInTheDocument()
  })

  it("collapses by the member's stable key, not its caption", () => {
    const { onDrillDown } = renderCompact()

    fireEvent.click(screen.getByRole("button", { name: "Collapse EMPLOYEE BENEFITS" }))

    // The key is the joined raw `values` prefix -- the semantic member keys -- so a model
    // whose captions change (or repeat across branches) still collapses the right branch.
    expect(onDrillDown).toHaveBeenCalledWith("rows", ["COMPENSATION", "EMPLOYEE BENEFITS"].join(String.fromCharCode(1)))
  })

  it("hides every descendant of a collapsed member, keeping the member itself visible", () => {
    renderCompact({ drill: { collapsedRowKeys: ["COMPENSATION"], collapsedColumnKeys: [] } })

    expect(screen.getByRole("rowheader", { name: /COMPENSATION/ })).toBeInTheDocument()
    expect(screen.queryByRole("rowheader", { name: /EMPLOYEE BENEFITS/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("rowheader", { name: /3900041/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("rowheader", { name: /3900061/ })).not.toBeInTheDocument()
    // A sibling branch is untouched.
    expect(screen.getByRole("rowheader", { name: /SUPPLIES/ })).toBeInTheDocument()
  })

  it("exposes expansion state and depth to assistive tech", () => {
    const { onDrillUp } = renderCompact({ drill: { collapsedRowKeys: ["COMPENSATION"], collapsedColumnKeys: [] } })

    const toggle = screen.getByRole("button", { name: "Expand COMPENSATION" })
    expect(toggle).toHaveAttribute("aria-expanded", "false")
    // Depth is stated in the row header's accessible name, since this is a real table,
    // not a treegrid (see CrosstabGrid.tsx for why the role is not claimed).
    expect(screen.getByRole("rowheader", { name: "COMPENSATION, level 1" })).toBeInTheDocument()

    // A real <button>, so Enter/Space activation is the browser's own behavior; going
    // through the same handler proves the wiring the keyboard path also uses.
    fireEvent.click(toggle)
    expect(onDrillUp).toHaveBeenCalledWith("rows", "COMPENSATION")
  })

  it("keeps SSAS totals in their own value columns, untouched by the layout", () => {
    renderCompact()

    // The grand-total row still carries the server's own value (index 0 of the fixture),
    // and measures stay in the value column -- nothing here re-aggregates in the browser.
    expect(screen.getByRole("rowheader", { name: /Grand Total/ })).toBeInTheDocument()
    expect(screen.getByText("0")).toBeInTheDocument()
    expect(screen.getByText("100")).toBeInTheDocument()
  })

  it("falls back to per-level columns when asked for the tabular layout", () => {
    renderCompact({ rowLayout: "tabular" })

    expect(screen.getByRole("columnheader", { name: "Account OCG L1" })).toBeInTheDocument()
    expect(screen.getByRole("columnheader", { name: "Account OCG L2" })).toBeInTheDocument()
    const firstBodyRow = document.querySelectorAll("tbody tr")[0]
    expect(firstBodyRow.querySelectorAll("th").length).toBe(3)
  })

  // Without subtotals SSAS returns no rollup members, so there is no parent row to nest
  // anything under -- collapsing three fields into one column would just lose information.
  it("falls back to per-level columns when the axis has no rollup members", () => {
    const flat = compactResult({
      rowAxis: [member(["COMPENSATION", "EMPLOYEE BENEFITS", "3900041"])],
      cells: [[[cell(1, "1")]]],
    })
    render(<CrosstabGrid result={flat} />)

    expect(screen.getByRole("columnheader", { name: "Account OCG L1" })).toBeInTheDocument()
    expect(screen.getByRole("rowheader", { name: "COMPENSATION" })).toBeInTheDocument()
  })

  it("has no automated accessibility violations", async () => {
    renderCompact()
    expect(await axe(document.querySelector(".crosstab-grid__viewport") as HTMLElement)).toHaveNoViolations()
  })
})

// The redundant ragged leaf, end to end through the grid. Compact draws the pair as one
// row; Tabular is deliberately untouched, and so is the data every row still points at.
describe("CrosstabGrid redundant ragged leaf", () => {
  const ROW_FIELDS = [
    { objectId: "level::Account::OCG::L1", caption: "L1", dataType: "string" },
    { objectId: "level::Account::OCG::L2", caption: "L2", dataType: "string" },
    { objectId: "level::Account::OCG::L3", caption: "L3", dataType: "string" },
    { objectId: "level::Account::OCG::Account", caption: "Account", dataType: "string" },
  ]

  // ALL > AMORTIZED > 1509000 (named L3) > 1509000 (leaf repeating it), same value.
  const AXIS: AxisMember[] = [
    member([null, null, null, null], { isSubtotal: true, isGrandTotal: true }),
    member(["ALL", null, null, null], { isSubtotal: true }),
    member(["ALL", "AMORTIZED", null, null], { isSubtotal: true }),
    member(["ALL", "AMORTIZED", "1509000", null], { isSubtotal: true }),
    member(["ALL", "AMORTIZED", "1509000", "1509000"]),
  ]

  function raggedResult(leafRaw = 42) {
    return baseResult({
      rowFields: ROW_FIELDS,
      columnFields: [],
      columnAxis: [],
      rowAxis: AXIS,
      cells: [
        [[cell(1000, "1,000")]],
        [[cell(500, "500")]],
        [[cell(42, "42")]],
        [[cell(42, "42")]],
        [[cell(leafRaw, String(leafRaw))]],
      ],
    })
  }

  it("draws the redundant pair as one row in Compact", () => {
    render(<CrosstabGrid result={raggedResult()} />)

    // "1509000" appears once, not twice.
    expect(screen.getAllByRole("rowheader", { name: /1509000/ })).toHaveLength(1)
    // At the parent's depth: the same indent as it would have had without the extra level.
    const row = screen.getByRole("rowheader", { name: /1509000/ }) as HTMLElement
    const amortized = screen.getByRole("rowheader", { name: /AMORTIZED/ }) as HTMLElement
    expect(Number.parseFloat(row.style.paddingLeft)).toBeGreaterThan(Number.parseFloat(amortized.style.paddingLeft))
    // No expand control: the surviving row is terminal.
    expect(screen.queryByRole("button", { name: /1509000/ })).not.toBeInTheDocument()
  })

  it("keeps both rows when the leaf's value differs from its parent's", () => {
    render(<CrosstabGrid result={raggedResult(999)} />)

    expect(screen.getAllByRole("rowheader", { name: /1509000/ })).toHaveLength(2)
  })

  // 7. Tabular is semantically accurate and must not change: it still shows one column per
  // level and both physical rows, because that layout is what a user picks to see the
  // model exactly as the server returned it.
  it("leaves the Tabular layout untouched", () => {
    render(<CrosstabGrid result={raggedResult()} rowLayout="tabular" />)

    expect(screen.getByRole("columnheader", { name: "L1" })).toBeInTheDocument()
    expect(screen.getByRole("columnheader", { name: "Account" })).toBeInTheDocument()
    // Both the named L3 node and its repeating leaf are still drawn.
    expect(screen.getAllByRole("rowheader", { name: /^1509000/ }).length).toBeGreaterThanOrEqual(2)
    const bodyRows = document.querySelectorAll("tbody tr")
    expect(bodyRows).toHaveLength(AXIS.length)
  })
})

// Integration coverage for the contextual grid menu (TASK-0019). The 32 unit tests in
// crosstabContextMenu.test.ts / ContextMenu.test.tsx already pin action RESOLUTION and menu
// BEHAVIOR in isolation; these prove the WIRING between them -- a real DOM event on a real
// cell resolving the right target, rendering the right menu, and dispatching the right
// canonical command.
describe("CrosstabGrid contextual menu wiring", () => {
  const ROW_FIELDS = [
    { objectId: "level::Account::IS::L1", caption: "Account IS L1", dataType: "string" },
    { objectId: "level::Account::IS::Account", caption: "Account IS", dataType: "string" },
  ]

  // Grand total, a named parent with one named leaf, and a REAL blank member (non-rollup
  // null at its own level, its own data) -- the three cases whose menus must differ.
  const ROW_AXIS: AxisMember[] = [
    member([null, null], { isSubtotal: true, isGrandTotal: true }),
    member(["COMPENSATION", null], { isSubtotal: true }),
    member(["COMPENSATION", "SALARIES"]),
    {
      values: [null, null],
      displayValues: [null, null],
      isSubtotal: false,
      isGrandTotal: false,
      rolledUpFields: [false, false],
    },
  ]

  function menuResult(overrides?: Partial<QueryResult>): QueryResult {
    return baseResult({
      rowFields: ROW_FIELDS,
      columnFields: [],
      columnAxis: [],
      measures: [{ objectId: "measure::MG::Actual", caption: "Actual", dataType: "double", formatString: null }],
      rowAxis: ROW_AXIS,
      cells: ROW_AXIS.map((_, i) => [[cell(i * 10, `${i * 10}`)]]),
      ...overrides,
    })
  }

  function definitionWith(): AnalysisDefinition {
    const empty = createEmptyDefinition("model-1")
    return {
      ...empty,
      rows: ROW_FIELDS.map((f) => ({ objectId: f.objectId, insertion: "without-details" as const })),
      measures: [{ objectId: "measure::MG::Actual", insertion: "without-details" as const }],
    }
  }

  function renderGrid(props?: Partial<React.ComponentProps<typeof CrosstabGrid>>) {
    const dispatchCommands = vi.fn()
    render(
      <CrosstabGrid
        result={menuResult()}
        definition={definitionWith()}
        dispatchCommands={dispatchCommands}
        drill={{ collapsedRowKeys: [], collapsedColumnKeys: [] }}
        {...props}
      />,
    )
    return { dispatchCommands }
  }

  const rowHeaderFor = (name: RegExp) => screen.getByRole("rowheader", { name })
  const openOn = (element: HTMLElement) => fireEvent.contextMenu(element, { clientX: 40, clientY: 40 })

  // 1. Nothing outside an eligible cell is intercepted: the grid attaches contextmenu
  // handlers to specific cells/headers only, never to a container.
  it("does not intercept contextmenu outside an eligible cell", () => {
    renderGrid()
    const viewport = document.querySelector(".crosstab-grid__viewport") as HTMLElement

    const event = new MouseEvent("contextmenu", { bubbles: true, cancelable: true })
    viewport.dispatchEvent(event)

    expect(event.defaultPrevented).toBe(false)
    expect(screen.queryByRole("menu")).not.toBeInTheDocument()
  })

  it("attaches no menu affordance at all when the caller passes no canonical state", () => {
    render(<CrosstabGrid result={menuResult()} />)
    expect(screen.queryByRole("button", { name: /More actions for/ })).not.toBeInTheDocument()

    const header = rowHeaderFor(/COMPENSATION/)
    const event = new MouseEvent("contextmenu", { bubbles: true, cancelable: true })
    header.dispatchEvent(event)
    expect(event.defaultPrevented).toBe(false)
  })

  // 2/3. The resolved target drives which menu appears.
  it("opens a member menu on a row member, and suppresses the browser's own menu there", () => {
    renderGrid()
    const notCancelled = fireEvent.contextMenu(rowHeaderFor(/COMPENSATION/), { clientX: 10, clientY: 10 })

    // fireEvent returns false when a handler called preventDefault -- i.e. the native
    // browser menu was suppressed here, which is the whole point on an eligible cell.
    expect(notCancelled).toBe(false)
    expect(screen.getByRole("menu")).toBeInTheDocument()
    expect(screen.getByRole("menuitem", { name: "Expand this member" })).toBeInTheDocument()
    expect(screen.getByRole("menuitem", { name: "Keep only this value" })).toBeInTheDocument()
  })

  it("opens a measure-cell menu on a value cell and a measure menu on its header", () => {
    renderGrid()

    openOn(screen.getAllByRole("cell")[0])
    expect(screen.getByRole("menuitem", { name: "Copy formatted value" })).toBeInTheDocument()
    expect(screen.getByRole("menuitem", { name: /Sort rows ascending by this measure/ })).toBeInTheDocument()
    fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" })

    openOn(screen.getByRole("columnheader", { name: /Actual/ }))
    expect(screen.getByRole("menuitem", { name: "Move measure left" })).toBeInTheDocument()
    expect(screen.queryByRole("menuitem", { name: "Copy formatted value" })).not.toBeInTheDocument()
  })

  it("opens a field-header menu on the row-field corner header", () => {
    renderGrid()
    openOn(screen.getByRole("columnheader", { name: "IS" }))

    expect(screen.getByRole("menuitem", { name: "Sort ascending" })).toBeInTheDocument()
    // Compact's single corner header stands for every field on the axis, so its
    // placement actions are the whole-hierarchy batch.
    expect(screen.getByRole("menuitem", { name: "Remove hierarchy" })).toBeInTheDocument()
  })

  // 4/5. No cell in this grid is focusable (the project deliberately declined a treegrid
  // roving-tabindex model), so the keyboard path is the always-present trigger button.
  it("opens the same menu from the trigger via Shift+F10 and via the ContextMenu key", () => {
    renderGrid()
    const trigger = screen.getAllByRole("button", { name: /More actions for/ })[0]

    fireEvent.keyDown(trigger, { key: "F10", shiftKey: true })
    expect(screen.getByRole("menu")).toBeInTheDocument()
    fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" })

    fireEvent.keyDown(trigger, { key: "ContextMenu" })
    expect(screen.getByRole("menu")).toBeInTheDocument()
  })

  it("reaches the trigger by keyboard: it is a real button in the tab order", () => {
    renderGrid()
    const trigger = screen.getAllByRole("button", { name: /More actions for/ })[0]
    expect(trigger).toHaveAttribute("aria-haspopup", "menu")
    expect(trigger.tabIndex).toBeGreaterThanOrEqual(0)
  })

  // 6/7/8. Closing paths, and the invariant that merely opening changes nothing.
  it("Escape closes and returns focus to the element that opened the menu", () => {
    renderGrid()
    const trigger = screen.getAllByRole("button", { name: /More actions for/ })[0]
    fireEvent.click(trigger)

    fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" })

    expect(screen.queryByRole("menu")).not.toBeInTheDocument()
    expect(document.activeElement).toBe(trigger)
  })

  it("an outside pointerdown closes the menu", () => {
    renderGrid()
    openOn(rowHeaderFor(/COMPENSATION/))
    expect(screen.getByRole("menu")).toBeInTheDocument()

    fireEvent.pointerDown(document.body)

    expect(screen.queryByRole("menu")).not.toBeInTheDocument()
  })

  it("opening and closing without choosing an action dispatches nothing", () => {
    const { dispatchCommands } = renderGrid()

    openOn(rowHeaderFor(/COMPENSATION/))
    fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" })

    expect(dispatchCommands).not.toHaveBeenCalled()
  })

  // 30. A second open replaces the first: menuState is single-valued.
  it("opening a second menu replaces the first rather than stacking", () => {
    renderGrid()
    openOn(rowHeaderFor(/COMPENSATION/))
    openOn(screen.getByRole("columnheader", { name: /Actual/ }))

    expect(screen.getAllByRole("menu")).toHaveLength(1)
    expect(screen.getByRole("menuitem", { name: "Move measure left" })).toBeInTheDocument()
  })

  // 31. A re-run must never leave a menu hanging over rows that no longer exist.
  it("a new query result closes an open menu", () => {
    const { rerender } = render(
      <CrosstabGrid result={menuResult()} definition={definitionWith()} dispatchCommands={vi.fn()} />,
    )
    openOn(rowHeaderFor(/COMPENSATION/))
    expect(screen.getByRole("menu")).toBeInTheDocument()

    rerender(
      <CrosstabGrid
        result={menuResult({ stateRevision: 2 })}
        definition={definitionWith()}
        dispatchCommands={vi.fn()}
      />,
    )

    expect(screen.queryByRole("menu")).not.toBeInTheDocument()
  })

  // 32. Unmounting while open must not leave listeners behind that fire later.
  it("unmounting while the menu is open removes its listeners", () => {
    const removeSpy = vi.spyOn(document, "removeEventListener")
    const { unmount } = render(
      <CrosstabGrid result={menuResult()} definition={definitionWith()} dispatchCommands={vi.fn()} />,
    )
    openOn(rowHeaderFor(/COMPENSATION/))
    unmount()

    expect(removeSpy).toHaveBeenCalledWith("pointerdown", expect.any(Function), true)
    // A late outside click must not throw against the unmounted tree.
    expect(() => fireEvent.pointerDown(document.body)).not.toThrow()
    removeSpy.mockRestore()
  })

  // 9/10. The same semantic action from both layouts.
  it("drill actions dispatch the same canonical command in Compact and in Tabular", () => {
    const compact = renderGrid()
    openOn(rowHeaderFor(/COMPENSATION/))
    fireEvent.click(screen.getByRole("menuitem", { name: "Collapse this member" }))
    expect(compact.dispatchCommands).toHaveBeenCalledWith([
      { type: "DrillDown", axis: "rows", key: joinValuePrefix(["COMPENSATION"]) },
    ])

    cleanup()

    const tabular = renderGrid({ rowLayout: "tabular" })
    openOn(screen.getAllByRole("rowheader", { name: /COMPENSATION/ })[0])
    fireEvent.click(screen.getByRole("menuitem", { name: "Collapse this member" }))
    expect(tabular.dispatchCommands).toHaveBeenCalledWith([
      { type: "DrillDown", axis: "rows", key: joinValuePrefix(["COMPENSATION"]) },
    ])
  })

  // 15/16. Grand Total and a real (Blank) member are different things, and neither may
  // produce an invalid filter.
  // produce an invalid filter.
  it("offers no filter-by-value on Grand Total, and none on a real blank member either", () => {
    renderGrid()

    // Grand Total is not a member of anything, so it must never offer to filter BY itself.
    openOn(rowHeaderFor(/Grand Total/))
    const onGrandTotal = screen.queryByRole("menuitem", { name: "Keep only this value" })
    expect(onGrandTotal === null || (onGrandTotal as HTMLButtonElement).disabled).toBe(true)
    cleanup()

    // The real blank member renders as "(Blank)" and is NOT the grand total: it gets its
    // own menu, but filter-by-value stays unavailable because a null member key cannot be
    // serialized into a FilterValue (whose key is non-nullable client- and server-side).
    renderGrid()
    openOn(rowHeaderFor(/(Blank)/))
    const onBlank = screen.queryByRole("menuitem", { name: "Keep only this value" })
    expect(onBlank === null || (onBlank as HTMLButtonElement).disabled).toBe(true)
    // It still gets navigation actions, proving it was treated as a member at all.
    expect(screen.getByRole("menuitem", { name: /Expand all at this level/ })).toBeInTheDocument()
  })

  // 17/18/19. The filter actions dispatch the canonical ApplyFilter with the right mode and
  // the member's own KEY, never its caption.
  it("Keep only and Exclude dispatch ApplyFilter with include/exclude and the semantic key", () => {
    const { dispatchCommands } = renderGrid()

    openOn(rowHeaderFor(/SALARIES/))
    fireEvent.click(screen.getByRole("menuitem", { name: "Keep only this value" }))

    const keepOnly = dispatchCommands.mock.calls[0][0]
    const applyInclude = keepOnly.find((c: AnalysisCommand) => c.type === "ApplyFilter")
    expect(applyInclude).toMatchObject({
      type: "ApplyFilter",
      objectId: "level::Account::IS::Account",
      mode: "include",
      values: [{ key: "SALARIES" }],
    })

    dispatchCommands.mockClear()
    openOn(rowHeaderFor(/SALARIES/))
    fireEvent.click(screen.getByRole("menuitem", { name: "Exclude this value" }))
    const applyExclude = dispatchCommands.mock.calls[0][0].find((c: AnalysisCommand) => c.type === "ApplyFilter")
    expect(applyExclude).toMatchObject({ mode: "exclude", values: [{ key: "SALARIES" }] })
  })

  // 20/21. Moving the hierarchy is atomic: one dispatch, one command per field, no field
  // added without being removed from its old axis.
  it("moves the whole hierarchy between axes in one gesture without duplicating a field", () => {
    const { dispatchCommands } = renderGrid()

    openOn(rowHeaderFor(/COMPENSATION/))
    fireEvent.click(screen.getByRole("menuitem", { name: "Move hierarchy to Columns" }))

    expect(dispatchCommands).toHaveBeenCalledTimes(1)
    expect(dispatchCommands.mock.calls[0][0]).toEqual([
      { type: "MoveAxisItem", fromAxis: "rows", toAxis: "columns", objectId: "level::Account::IS::L1" },
      { type: "MoveAxisItem", fromAxis: "rows", toAxis: "columns", objectId: "level::Account::IS::Account" },
    ])
  })

  // 26. Sorting by a measure goes through the existing ChangeSort command.
  it("sorting by a measure dispatches ChangeSort against the measure's own object ID", () => {
    const { dispatchCommands } = renderGrid()

    openOn(screen.getAllByRole("cell")[0])
    fireEvent.click(screen.getByRole("menuitem", { name: /Sort rows descending by this measure/ }))

    expect(dispatchCommands).toHaveBeenCalledWith([
      { type: "ChangeSort", target: "rows", by: "measure::MG::Actual", direction: "desc" },
    ])
  })

  // 27/28. Clipboard: the right text, and a rejecting Clipboard API must not break the grid.
  it("copies the formatted and the raw value, and survives a rejected clipboard write", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.assign(navigator, { clipboard: { writeText } })
    const { dispatchCommands } = renderGrid()

    openOn(screen.getAllByRole("cell")[1])
    fireEvent.click(screen.getByRole("menuitem", { name: "Copy formatted value" }))
    expect(writeText).toHaveBeenCalledWith("10")
    // A clipboard action is not an analysis change.
    expect(dispatchCommands).not.toHaveBeenCalled()

    openOn(screen.getAllByRole("cell")[1])
    fireEvent.click(screen.getByRole("menuitem", { name: "Copy raw value" }))
    expect(writeText).toHaveBeenLastCalledWith("10")

    writeText.mockRejectedValueOnce(new Error("denied"))
    openOn(screen.getAllByRole("cell")[1])
    expect(() => fireEvent.click(screen.getByRole("menuitem", { name: "Copy raw value" }))).not.toThrow()
    await Promise.resolve()
  })

  // 29. A disabled item must not run its action.
  it("a disabled item dispatches nothing when activated", () => {
    const { dispatchCommands } = renderGrid({
      drill: { collapsedRowKeys: [joinValuePrefix(["COMPENSATION"])], collapsedColumnKeys: [] },
    })

    openOn(rowHeaderFor(/COMPENSATION/))
    const collapse = screen.getByRole("menuitem", { name: "Collapse this member" })
    expect(collapse).toBeDisabled()
    fireEvent.click(collapse)

    expect(dispatchCommands).not.toHaveBeenCalled()
  })

  it("has no automated accessibility violations while the menu is open", async () => {
    renderGrid()
    openOn(rowHeaderFor(/COMPENSATION/))
    expect(await axe(document.querySelector(".crosstab-grid__viewport") as HTMLElement)).toHaveNoViolations()
  })
})

// Undo/redo belongs to the history store above the grid, not to the grid, so these drive a
// REAL useAnalysisHistory rather than a vi.fn(): a menu click has to land in canonical
// state, and one menu click has to be exactly one undo step.
describe("CrosstabGrid contextual menu through the real history store", () => {
  const FIELDS = [
    { objectId: "level::Account::IS::L1", caption: "Account IS L1", dataType: "string" },
    { objectId: "level::Account::IS::Account", caption: "Account IS", dataType: "string" },
  ]
  const AXIS: AxisMember[] = [
    member([null, null], { isSubtotal: true, isGrandTotal: true }),
    member(["COMPENSATION", null], { isSubtotal: true }),
    member(["COMPENSATION", "SALARIES"]),
  ]

  // Every field the menu can act on must resolve, or the reducer rejects the command --
  // the same ObjectAuthorization contract every other gesture goes through.
  const AUTHORIZATION = {
    resolve: (objectId: string) =>
      objectId.startsWith("measure::")
        ? ({ kind: "measure" as const, physicalKey: objectId })
        : ({ kind: "column" as const, physicalKey: objectId }),
  }

  function Harness(props: { readonly onState: (h: ReturnType<typeof useAnalysisHistory>) => void }) {
    const history = useAnalysisHistory("model-1", AUTHORIZATION)
    props.onState(history)
    return (
      <CrosstabGrid
        result={baseResult({
          rowFields: FIELDS,
          columnFields: [],
          columnAxis: [],
          measures: [{ objectId: "measure::MG::Actual", caption: "Actual", dataType: "double", formatString: null }],
          rowAxis: AXIS,
          cells: AXIS.map((_, i) => [[cell(i, String(i))]]),
        })}
        definition={history.definition}
        dispatchCommands={history.dispatchCommands}
        drill={history.definition.drill}
      />
    )
  }

  function renderWithHistory() {
    let latest: ReturnType<typeof useAnalysisHistory> | null = null
    render(<Harness onState={(h) => { latest = h }} />)
    // Seed the axis the menu will act on, exactly as a drag/keyboard insertion would.
    act(() => {
      latest!.dispatchCommands([
        { type: "AddAxisItem", axis: "rows", objectId: FIELDS[0].objectId },
        { type: "AddAxisItem", axis: "rows", objectId: FIELDS[1].objectId },
      ])
    })
    return { history: () => latest! }
  }

  it("a Keep only click lands in canonical state, and Undo/Redo move it back and forth as ONE step", () => {
    const { history } = renderWithHistory()
    expect(history().definition.filters).toHaveLength(0)

    fireEvent.contextMenu(screen.getByRole("rowheader", { name: /SALARIES/ }), { clientX: 10, clientY: 10 })
    act(() => {
      fireEvent.click(screen.getByRole("menuitem", { name: "Keep only this value" }))
    })

    // One click produced a real include-mode filter on the member's own field.
    const applied = history().definition.filters
    expect(applied).toHaveLength(1)
    expect(applied[0]).toMatchObject({ objectId: FIELDS[1].objectId, mode: "include" })
    expect(applied[0].values.map((v) => v.key)).toEqual(["SALARIES"])

    // ONE undo step, not one per command in the batch.
    expect(history().canUndo).toBe(true)
    act(() => history().undo())
    expect(history().definition.filters).toHaveLength(0)

    act(() => history().redo())
    expect(history().definition.filters).toHaveLength(1)
    expect(history().definition.filters[0].mode).toBe("include")
  })

  it("a hierarchy move is atomic in canonical state: both fields change axis, neither is duplicated", () => {
    const { history } = renderWithHistory()
    expect(history().definition.rows).toHaveLength(2)

    fireEvent.contextMenu(screen.getByRole("rowheader", { name: /COMPENSATION/ }), { clientX: 10, clientY: 10 })
    act(() => {
      fireEvent.click(screen.getByRole("menuitem", { name: "Move hierarchy to Columns" }))
    })

    expect(history().definition.rows).toHaveLength(0)
    expect(history().definition.columns.map((i) => i.objectId)).toEqual(FIELDS.map((f) => f.objectId))

    act(() => history().undo())
    expect(history().definition.rows.map((i) => i.objectId)).toEqual(FIELDS.map((f) => f.objectId))
    expect(history().definition.columns).toHaveLength(0)
  })

  it("opening and dismissing the menu leaves canonical state byte-identical", () => {
    const { history } = renderWithHistory()
    const before = history().definition

    fireEvent.contextMenu(screen.getByRole("rowheader", { name: /COMPENSATION/ }), { clientX: 10, clientY: 10 })
    fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" })

    expect(history().definition).toBe(before)
  })
})
