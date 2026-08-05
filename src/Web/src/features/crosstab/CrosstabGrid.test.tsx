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
