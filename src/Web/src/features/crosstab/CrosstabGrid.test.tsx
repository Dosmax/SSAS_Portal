import { act, fireEvent, render, screen } from "@testing-library/react"
import { axe } from "jest-axe"
import { describe, expect, it, vi } from "vitest"
import { CrosstabGrid } from "./CrosstabGrid"
import type { AxisMember, CellValue, QueryResult } from "../../api/types"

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
    expect(screen.getByRole("rowheader", { name: "Bikes" })).toBeInTheDocument()
    expect(screen.getByRole("rowheader", { name: /Jerseys/ })).toBeInTheDocument()
    expect(screen.getAllByRole("rowheader", { name: "Grand Total" }).length).toBeGreaterThan(0)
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
    expect(screen.getByRole("rowheader", { name: "Bikes" })).toBeInTheDocument()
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
