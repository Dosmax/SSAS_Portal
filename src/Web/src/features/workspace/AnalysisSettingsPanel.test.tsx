import { fireEvent, render, screen } from "@testing-library/react"
import { axe } from "jest-axe"
import { describe, expect, it, vi } from "vitest"
import { AnalysisSettingsPanel } from "./AnalysisSettingsPanel"
import { createEmptyDefinition, type AnalysisDefinition } from "../../state/analysisState"
import type { ExplorerLeaf } from "../../state/metadataIndex"

function definitionWith(overrides: Partial<AnalysisDefinition>): AnalysisDefinition {
  return { ...createEmptyDefinition("model-1"), ...overrides }
}

function describeLeaf(objectId: string): ExplorerLeaf | undefined {
  const captions: Record<string, string> = {
    "column::Date::CalendarYear": "Year",
    "measure::Sales::Amount": "Amount",
  }
  const caption = captions[objectId]
  if (!caption) return undefined
  return {
    objectId,
    caption,
    kind: objectId.startsWith("measure") ? "measure" : "column",
    tableName: "Sales",
    dataType: "string",
  }
}

describe("AnalysisSettingsPanel", () => {
  it("reflects current totals and suppression state in the checkboxes", () => {
    const definition = definitionWith({
      totals: { rows: true, columns: false, subtotals: true },
      suppression: { blankRows: false, blankColumns: true, zeroRows: false, zeroColumns: false },
    })
    render(<AnalysisSettingsPanel definition={definition} describe={describeLeaf} dispatchCommand={() => {}} />)

    expect(screen.getByLabelText("Row totals")).toBeChecked()
    expect(screen.getByLabelText("Column totals")).not.toBeChecked()
    expect(screen.getByLabelText("Show subtotals")).toBeChecked()
    expect(screen.getByLabelText("Suppress blank rows")).not.toBeChecked()
    expect(screen.getByLabelText("Suppress blank columns")).toBeChecked()
  })

  it("dispatches ToggleTotals when a totals checkbox is toggled", () => {
    const dispatchCommand = vi.fn()
    render(<AnalysisSettingsPanel definition={definitionWith({})} describe={describeLeaf} dispatchCommand={dispatchCommand} />)

    fireEvent.click(screen.getByLabelText("Row totals"))
    expect(dispatchCommand).toHaveBeenCalledWith({ type: "ToggleTotals", field: "rows" })
  })

  it("dispatches ToggleSuppression when a suppression checkbox is toggled", () => {
    const dispatchCommand = vi.fn()
    render(<AnalysisSettingsPanel definition={definitionWith({})} describe={describeLeaf} dispatchCommand={dispatchCommand} />)

    fireEvent.click(screen.getByLabelText("Suppress zero rows"))
    expect(dispatchCommand).toHaveBeenCalledWith({ type: "ToggleSuppression", field: "zeroRows" })
  })

  it("dispatches SwapAxes when the swap button is activated", () => {
    const dispatchCommand = vi.fn()
    render(<AnalysisSettingsPanel definition={definitionWith({})} describe={describeLeaf} dispatchCommand={dispatchCommand} />)

    fireEvent.click(screen.getByRole("button", { name: "Swap Rows and Columns" }))
    expect(dispatchCommand).toHaveBeenCalledWith({ type: "SwapAxes" })
  })

  it("lists an active sort with a working Clear action", () => {
    const dispatchCommand = vi.fn()
    const definition = definitionWith({
      rows: [{ objectId: "column::Date::CalendarYear", insertion: "without-details" }],
      sorts: [{ target: "rows", by: "column::Date::CalendarYear", direction: "asc" }],
    })
    render(<AnalysisSettingsPanel definition={definition} describe={describeLeaf} dispatchCommand={dispatchCommand} />)

    expect(screen.getByText(/Rows sorted by Year \(ascending\)/)).toBeInTheDocument()
    fireEvent.click(screen.getByRole("button", { name: "Clear" }))
    expect(dispatchCommand).toHaveBeenCalledWith({ type: "ClearSort", target: "rows" })
  })

  it("applies a sort via the sort form", () => {
    const dispatchCommand = vi.fn()
    const definition = definitionWith({
      rows: [{ objectId: "column::Date::CalendarYear", insertion: "without-details" }],
    })
    render(<AnalysisSettingsPanel definition={definition} describe={describeLeaf} dispatchCommand={dispatchCommand} />)

    fireEvent.change(screen.getByLabelText("By"), { target: { value: "column::Date::CalendarYear" } })
    fireEvent.click(screen.getByRole("button", { name: "Apply sort" }))

    expect(dispatchCommand).toHaveBeenCalledWith({
      type: "ChangeSort",
      target: "rows",
      by: "column::Date::CalendarYear",
      direction: "asc",
    })
  })

  it("applies Top/Bottom N via the form", () => {
    const dispatchCommand = vi.fn()
    const definition = definitionWith({
      rows: [{ objectId: "column::Date::CalendarYear", insertion: "without-details" }],
      measures: [{ objectId: "measure::Sales::Amount", insertion: "without-details" }],
    })
    render(<AnalysisSettingsPanel definition={definition} describe={describeLeaf} dispatchCommand={dispatchCommand} />)

    fireEvent.change(screen.getByLabelText("By measure"), { target: { value: "measure::Sales::Amount" } })
    fireEvent.change(screen.getByLabelText("Count"), { target: { value: "5" } })
    fireEvent.click(screen.getByRole("button", { name: "Apply Top/Bottom N" }))

    expect(dispatchCommand).toHaveBeenCalledWith({
      type: "SetTopBottom",
      target: "rows",
      by: "measure::Sales::Amount",
      direction: "top",
      count: 5,
    })
  })

  it("has no automated accessibility violations", async () => {
    const definition = definitionWith({
      rows: [{ objectId: "column::Date::CalendarYear", insertion: "without-details" }],
      measures: [{ objectId: "measure::Sales::Amount", insertion: "without-details" }],
      sorts: [{ target: "rows", by: "column::Date::CalendarYear", direction: "asc" }],
      topBottom: { target: "rows", by: "measure::Sales::Amount", direction: "top", count: 5 },
    })
    const { container } = render(<AnalysisSettingsPanel definition={definition} describe={describeLeaf} dispatchCommand={() => {}} />)

    const results = await axe(container, { rules: { region: { enabled: false } } })
    expect(results).toHaveNoViolations()
  })
})
