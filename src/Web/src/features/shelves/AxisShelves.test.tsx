import { fireEvent, render, screen } from "@testing-library/react"
import userEvent from "@testing-library/user-event"
import { axe } from "jest-axe"
import { describe, expect, it, vi } from "vitest"
import { AxisShelves } from "./AxisShelves"
import { createEmptyDefinition, type AnalysisDefinition } from "../../state/analysisState"
import type { ExplorerLeaf } from "../../state/metadataIndex"

const LEAVES: Record<string, ExplorerLeaf> = {
  "column::Date::CalendarYear": {
    objectId: "column::Date::CalendarYear",
    kind: "column",
    caption: "Calendar Year",
    tableName: "Date",
    dataType: "Int64",
  },
  "column::Date::CalendarMonth": {
    objectId: "column::Date::CalendarMonth",
    kind: "column",
    caption: "Calendar Month",
    tableName: "Date",
    dataType: "Int64",
  },
  "measure::Sales::Amount": {
    objectId: "measure::Sales::Amount",
    kind: "measure",
    caption: "Amount",
    tableName: "Sales",
    dataType: null,
  },
  "column::Product::Category": {
    objectId: "column::Product::Category",
    kind: "column",
    caption: "Category",
    tableName: "Product",
    dataType: "string",
  },
}

function describe_(objectId: string) {
  return LEAVES[objectId]
}

function definitionWithRows(...objectIds: string[]): AnalysisDefinition {
  const base = createEmptyDefinition("model-1")
  return { ...base, rows: objectIds.map((objectId) => ({ objectId, insertion: "without-details" as const })) }
}

function definitionWithFilter(
  objectId: string,
  mode: "include" | "exclude",
  values: readonly { type: string; key: string; caption: string }[],
): AnalysisDefinition {
  const base = createEmptyDefinition("model-1")
  return { ...base, filters: [{ objectId, mode, values }] }
}

function noop() {}

describe("AxisShelves", () => {
  it("shows empty-state instructions for each shelf with no items", () => {
    render(
      <AxisShelves
        definition={createEmptyDefinition("model-1")}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    expect(screen.getAllByText(/Drag a (column|measure)/)).toHaveLength(4)
  })

  it("renders a chip for an axis item using the metadata caption", () => {
    render(
      <AxisShelves
        definition={definitionWithRows("column::Date::CalendarYear")}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    expect(screen.getByText("Calendar Year")).toBeInTheDocument()
  })

  it("dispatches RemoveAxisItem when the chip remove button is activated", async () => {
    const user = userEvent.setup()
    const dispatchCommand = vi.fn()
    render(
      <AxisShelves
        definition={definitionWithRows("column::Date::CalendarYear")}
        describe={describe_}
        dispatchCommand={dispatchCommand}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    await user.click(screen.getByRole("button", { name: /Remove Calendar Year from Rows/ }))
    expect(dispatchCommand).toHaveBeenCalledWith({ type: "RemoveAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" })
  })

  it("dispatches RemoveAxisItem on Delete while a chip is focused (keyboard equivalent)", async () => {
    const user = userEvent.setup()
    const dispatchCommand = vi.fn()
    render(
      <AxisShelves
        definition={definitionWithRows("column::Date::CalendarYear")}
        describe={describe_}
        dispatchCommand={dispatchCommand}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    screen.getByRole("listitem", { name: /Calendar Year/ }).focus()
    await user.keyboard("{Delete}")
    expect(dispatchCommand).toHaveBeenCalledWith({ type: "RemoveAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" })
  })

  it("dispatches ReorderAxisItem on Alt+ArrowRight (keyboard equivalent for reorder)", async () => {
    const user = userEvent.setup()
    const dispatchCommand = vi.fn()
    render(
      <AxisShelves
        definition={definitionWithRows("column::Date::CalendarYear", "column::Date::CalendarMonth")}
        describe={describe_}
        dispatchCommand={dispatchCommand}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    screen.getByRole("listitem", { name: /Calendar Year/ }).focus()
    await user.keyboard("{Alt>}{ArrowRight}{/Alt}")
    expect(dispatchCommand).toHaveBeenCalledWith({
      type: "ReorderAxisItem",
      axis: "rows",
      objectId: "column::Date::CalendarYear",
      toIndex: 1,
    })
  })

  it("dispatches MoveAxisItem via the chip action menu (keyboard equivalent for drag move)", async () => {
    const user = userEvent.setup()
    const dispatchCommand = vi.fn()
    render(
      <AxisShelves
        definition={definitionWithRows("column::Date::CalendarYear")}
        describe={describe_}
        dispatchCommand={dispatchCommand}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    await user.click(screen.getByRole("button", { name: /More actions for Calendar Year/ }))
    await user.click(screen.getByRole("menuitem", { name: "Move to Columns" }))
    expect(dispatchCommand).toHaveBeenCalledWith({
      type: "MoveAxisItem",
      fromAxis: "rows",
      toAxis: "columns",
      objectId: "column::Date::CalendarYear",
    })
  })

  it("shows a single-value filter summary on the Context Filters chip", () => {
    render(
      <AxisShelves
        definition={definitionWithFilter("column::Product::Category", "include", [
          { type: "string", key: "Bikes", caption: "Bikes" },
        ])}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    expect(screen.getByText("Bikes")).toBeInTheDocument()
  })

  it("shows an 'N selected' filter summary for multiple values", () => {
    render(
      <AxisShelves
        definition={definitionWithFilter("column::Product::Category", "include", [
          { type: "string", key: "Bikes", caption: "Bikes" },
          { type: "string", key: "Clothing", caption: "Clothing" },
        ])}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    expect(screen.getByText("2 selected")).toBeInTheDocument()
  })

  it("prefixes an exclude-mode summary with 'Not '", () => {
    render(
      <AxisShelves
        definition={definitionWithFilter("column::Product::Category", "exclude", [
          { type: "string", key: "Bikes", caption: "Bikes" },
        ])}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    expect(screen.getByText("Not Bikes")).toBeInTheDocument()
  })

  it("shows no filter summary for an 'All' (empty values) filter", () => {
    render(
      <AxisShelves
        definition={definitionWithFilter("column::Product::Category", "include", [])}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    expect(screen.queryByText(/selected/)).not.toBeInTheDocument()
  })

  it("calls onEditFilter with the objectId via the filter chip's action menu", async () => {
    const user = userEvent.setup()
    const onEditFilter = vi.fn()
    render(
      <AxisShelves
        definition={definitionWithFilter("column::Product::Category", "include", [])}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
        onEditFilter={onEditFilter}
      />,
    )
    await user.click(screen.getByRole("button", { name: /More actions for Category/ }))
    await user.click(screen.getByRole("menuitem", { name: "Edit filter…" }))
    expect(onEditFilter).toHaveBeenCalledWith("column::Product::Category")
  })

  it("has no automated accessibility violations", async () => {
    const { container } = render(
      <AxisShelves
        definition={definitionWithRows("column::Date::CalendarYear")}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    const results = await axe(container, { rules: { region: { enabled: false } } })
    expect(results).toHaveNoViolations()
  })

  it("dispatches ChangeSort via a Rows chip action menu sort action", async () => {
    const user = userEvent.setup()
    const dispatchCommand = vi.fn()
    render(
      <AxisShelves
        definition={definitionWithRows("column::Date::CalendarYear")}
        describe={describe_}
        dispatchCommand={dispatchCommand}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )
    await user.click(screen.getByRole("button", { name: /More actions for Calendar Year/ }))
    await user.click(screen.getByRole("menuitem", { name: "Sort ascending" }))
    expect(dispatchCommand).toHaveBeenCalledWith({
      type: "ChangeSort",
      target: "rows",
      by: "column::Date::CalendarYear",
      direction: "asc",
    })
  })

  it("shows a Clear sort action and a sort indicator only once a sort targets this chip", async () => {
    const user = userEvent.setup()
    const definition = definitionWithRows("column::Date::CalendarYear")
    const sorted = { ...definition, sorts: [{ target: "rows" as const, by: "column::Date::CalendarYear", direction: "desc" as const }] }

    render(
      <AxisShelves
        definition={sorted}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )

    expect(screen.getByRole("listitem", { name: /sorted descending/ })).toBeInTheDocument()
    await user.click(screen.getByRole("button", { name: /More actions for Calendar Year/ }))
    expect(screen.getByRole("menuitem", { name: "Clear sort" })).toBeInTheDocument()
  })

  // Finding 4 (code-reviewer): sorting an axis by a measure must show a sort-state
  // indicator on the Measures chip too, not just on Rows/Columns field chips.
  it("shows a sort indicator on a Measures chip when an axis is sorted by that measure", () => {
    const base = createEmptyDefinition("model-1")
    const definition: AnalysisDefinition = {
      ...base,
      rows: [{ objectId: "column::Date::CalendarYear", insertion: "without-details" }],
      measures: [{ objectId: "measure::Sales::Amount", insertion: "without-details" }],
      sorts: [{ target: "rows", by: "measure::Sales::Amount", direction: "desc" }],
    }

    render(
      <AxisShelves
        definition={definition}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
      />,
    )

    expect(screen.getByRole("listitem", { name: /Amount.*sorted descending/ })).toBeInTheDocument()
  })

  // Drag equivalent of double-click/Enter on a Model Explorer member row (see
  // ModelExplorer.tsx's member row and docs/ux/INTERACTIONS.md "Selecting a member adds
  // the column/level to Context Filters"). Only the filters shelf accepts it.
  it("calls onAddMember when a dragged member is dropped on Context Filters", () => {
    const onAddMember = vi.fn()
    render(
      <AxisShelves
        definition={createEmptyDefinition("model-1")}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={noop}
        onAddMember={onAddMember}
      />,
    )
    const filtersShelf = screen.getByText("Context Filters").closest(".shelf") as HTMLElement
    const payload = JSON.stringify({
      objectId: "column::Product::Category",
      member: { key: "Bikes", caption: "Bikes" },
      dataType: "string",
    })
    fireEvent.drop(filtersShelf, { dataTransfer: { getData: (type: string) => (type === "application/x-ssas-member" ? payload : "") } })
    expect(onAddMember).toHaveBeenCalledWith("column::Product::Category", { key: "Bikes", caption: "Bikes" }, "string")
  })

  it("reports an invalid drop when a dragged member lands on a non-filters shelf", () => {
    const onAddMember = vi.fn()
    const onInvalidDrop = vi.fn()
    render(
      <AxisShelves
        definition={createEmptyDefinition("model-1")}
        describe={describe_}
        dispatchCommand={noop}
        replaceTarget={null}
        onArmReplace={noop}
        onCancelReplace={noop}
        onInvalidDrop={onInvalidDrop}
        onAddMember={onAddMember}
      />,
    )
    const rowsShelf = screen.getByText("Rows").closest(".shelf") as HTMLElement
    const payload = JSON.stringify({
      objectId: "column::Product::Category",
      member: { key: "Bikes", caption: "Bikes" },
      dataType: "string",
    })
    fireEvent.drop(rowsShelf, { dataTransfer: { getData: (type: string) => (type === "application/x-ssas-member" ? payload : "") } })
    expect(onAddMember).not.toHaveBeenCalled()
    expect(onInvalidDrop).toHaveBeenCalledWith("Values can only be dropped on Context Filters.")
  })
})
