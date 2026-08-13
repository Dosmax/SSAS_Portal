import { describe, expect, it, vi } from "vitest"
import type { AxisMember, CellValue, QueryResult } from "../../api/types"
import type { AnalysisDefinition, DrillState } from "../../state/analysisState"
import { createEmptyDefinition } from "../../state/analysisState"
import { resolveContextMenu, type ClickTarget, type ContextMenuAction } from "./crosstabContextMenu"
import { joinValuePrefix } from "./drillLevels"

const EMPTY_DRILL: DrillState = { collapsedRowKeys: [], collapsedColumnKeys: [] }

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
    rowFields: [
      { objectId: "column::Product::Category", caption: "Category", dataType: "string" },
      { objectId: "column::Product::Subcategory", caption: "Subcategory", dataType: "string" },
    ],
    columnFields: [{ objectId: "column::Date::CalendarYear", caption: "Year", dataType: "int64" }],
    measures: [{ objectId: "measure::Sales::Amount", caption: "Amount", dataType: "double", formatString: null }],
    rowAxis: [
      member(["Bikes", "Mountain"]),
      member(["Bikes", null], { isSubtotal: true }),
    ],
    columnAxis: [member(["2012"])],
    cells: [[[cell(100, "100")]], [[cell(150, "150")]]],
    warnings: [],
    truncatedByRowLimit: false,
    truncatedByCellLimit: false,
    ...overrides,
  }
}

function definitionFor(result: QueryResult, overrides?: Partial<AnalysisDefinition>): AnalysisDefinition {
  const base = createEmptyDefinition("model-1")
  return {
    ...base,
    rows: result.rowFields.map((f) => ({ objectId: f.objectId, insertion: "without-details" as const })),
    columns: result.columnFields.map((f) => ({ objectId: f.objectId, insertion: "without-details" as const })),
    measures: result.measures.map((m) => ({ objectId: m.objectId, insertion: "without-details" as const })),
    ...overrides,
  }
}

function findAction(sections: ReturnType<typeof resolveContextMenu>, key: string): ContextMenuAction {
  for (const section of sections) {
    const found = section.actions.find((a) => a.key === key)
    if (found) return found
  }
  throw new Error(`action "${key}" not found`)
}

function resolve(
  target: ClickTarget,
  result: QueryResult,
  definition?: AnalysisDefinition,
  rowLayout: "compact" | "tabular" = "tabular",
  drill = EMPTY_DRILL,
) {
  return resolveContextMenu(target, { definition: definition ?? definitionFor(result), result, rowLayout, drill })
}

describe("resolveContextMenu -- hierarchy member", () => {
  it("Keep only this value dispatches AddAxisItem+ApplyFilter(include) using the member's own semantic value, never the caption", () => {
    const result = baseResult()
    const leaf = result.rowAxis[0] // ["Bikes", "Mountain"], fieldIndex=null -> own field = 1 (Subcategory)
    const target: ClickTarget = { kind: "member", axis: "rows", member: leaf, fieldIndex: null }

    const action = findAction(resolve(target, result), "keep-only")
    expect(action.disabled).toBe(false)
    expect(action.commands).toEqual([
      { type: "AddAxisItem", axis: "filters", objectId: "column::Product::Subcategory" },
      {
        type: "ApplyFilter",
        objectId: "column::Product::Subcategory",
        mode: "include",
        values: [{ type: "string", key: "Mountain", caption: "Mountain" }],
      },
    ])
  })

  it("Exclude this value unions with an existing exclude-mode filter on the same field instead of replacing it", () => {
    const result = baseResult()
    const leaf = result.rowAxis[0]
    const target: ClickTarget = { kind: "member", axis: "rows", member: leaf, fieldIndex: null }
    const definition = definitionFor(result, {
      filters: [{ objectId: "column::Product::Subcategory", mode: "exclude", values: [{ type: "string", key: "Road", caption: "Road" }] }],
    })

    const action = findAction(resolve(target, result, definition), "exclude")
    expect(action.commands).toEqual([
      {
        type: "ApplyFilter",
        objectId: "column::Product::Subcategory",
        mode: "exclude",
        values: [
          { type: "string", key: "Road", caption: "Road" },
          { type: "string", key: "Mountain", caption: "Mountain" },
        ],
      },
    ])
  })

  it("Keep only this value REPLACES an existing include filter rather than unioning", () => {
    const result = baseResult()
    const leaf = result.rowAxis[0]
    const target: ClickTarget = { kind: "member", axis: "rows", member: leaf, fieldIndex: null }
    const definition = definitionFor(result, {
      filters: [{ objectId: "column::Product::Subcategory", mode: "include", values: [{ type: "string", key: "Road", caption: "Road" }] }],
    })

    const action = findAction(resolve(target, result, definition), "keep-only")
    expect(action.commands).toEqual([
      {
        type: "ApplyFilter",
        objectId: "column::Product::Subcategory",
        mode: "include",
        values: [{ type: "string", key: "Mountain", caption: "Mountain" }],
      },
    ])
  })

  it("disables filter-by-value actions for a real (Blank) member (a genuinely-null, non-rollup value)", () => {
    const result = baseResult({
      rowAxis: [member(["Bikes", null], { isSubtotal: false, isGrandTotal: false, rolledUpFields: [false, false] })],
      cells: [[[cell(1, "1")]]],
    })
    const blankMember = result.rowAxis[0]
    const target: ClickTarget = { kind: "member", axis: "rows", member: blankMember, fieldIndex: null }

    const sections = resolve(target, result)
    expect(findAction(sections, "keep-only").disabled).toBe(true)
    expect(findAction(sections, "exclude").disabled).toBe(true)
    expect(findAction(sections, "add-to-filters").disabled).toBe(true)
    expect(findAction(sections, "keep-only").commands).toBeUndefined()
  })

  it("Grand Total offers no filter-by-value actions but still offers hierarchy actions", () => {
    const result = baseResult()
    const grandTotal = member([null, null], { isSubtotal: true, isGrandTotal: true })
    const target: ClickTarget = { kind: "member", axis: "rows", member: grandTotal, fieldIndex: null }

    const sections = resolve(target, result)
    expect(findAction(sections, "keep-only").disabled).toBe(true)
    expect(findAction(sections, "exclude").disabled).toBe(true)
    expect(findAction(sections, "add-to-filters").disabled).toBe(true)
    expect(findAction(sections, "collapse").disabled).toBe(true)
    expect(findAction(sections, "expand-branch").disabled).toBe(true)
    expect(findAction(sections, "remove-hierarchy").disabled).toBe(false)
  })

  it("Collapse is enabled only when the member is a real, non-grand-total subtotal that is not already collapsed", () => {
    const result = baseResult()
    const subtotal = result.rowAxis[1] // ["Bikes", null], isSubtotal true
    const target: ClickTarget = { kind: "member", axis: "rows", member: subtotal, fieldIndex: null }

    const sections = resolve(target, result)
    expect(findAction(sections, "collapse").disabled).toBe(false)
    expect(findAction(sections, "expand").disabled).toBe(true)

    // The collapsed set the GRID is rendering is what decides this, not a second copy
    // hidden on the definition -- see ResolveContextMenuContext.drill.
    const sectionsCollapsed = resolve(target, result, undefined, "tabular", {
      collapsedRowKeys: [joinValuePrefix(["Bikes"])],
      collapsedColumnKeys: [],
    })
    expect(findAction(sectionsCollapsed, "collapse").disabled).toBe(true)
    expect(findAction(sectionsCollapsed, "expand").disabled).toBe(false)
  })

  it("Expand entire branch removes the member's own key and every descendant subtotal key, in one SetDrillCollapse command", () => {
    const result = baseResult({
      rowFields: [
        { objectId: "column::Product::Category", caption: "Category", dataType: "string" },
        { objectId: "column::Product::Subcategory", caption: "Subcategory", dataType: "string" },
        { objectId: "column::Product::Model", caption: "Model", dataType: "string" },
      ],
      rowAxis: [
        member(["Bikes", null, null], { isSubtotal: true }),
        member(["Bikes", "Mountain", null], { isSubtotal: true }),
        member(["Bikes", "Mountain", "Trail"]),
      ],
      cells: [[[cell(1, "1")]], [[cell(1, "1")]], [[cell(1, "1")]]],
    })
    const bikes = result.rowAxis[0]
    const target: ClickTarget = { kind: "member", axis: "rows", member: bikes, fieldIndex: null }
    const definition = definitionFor(result, {
      drill: { collapsedRowKeys: ["Bikes", ["Bikes", "Mountain"].join(String.fromCharCode(1))], collapsedColumnKeys: [] },
    })

    const action = findAction(resolve(target, result, definition), "expand-branch")
    expect(action.commands).toEqual([{ type: "SetDrillCollapse", axis: "rows", keys: [] }])
  })

  it("Move hierarchy to Columns batches MoveAxisItem for every field currently on Rows as one gesture", () => {
    const result = baseResult()
    const leaf = result.rowAxis[0]
    const target: ClickTarget = { kind: "member", axis: "rows", member: leaf, fieldIndex: null }

    const action = findAction(resolve(target, result), "move-hierarchy")
    expect(action.label).toBe("Move hierarchy to Columns")
    expect(action.commands).toEqual([
      { type: "MoveAxisItem", fromAxis: "rows", toAxis: "columns", objectId: "column::Product::Category" },
      { type: "MoveAxisItem", fromAxis: "rows", toAxis: "columns", objectId: "column::Product::Subcategory" },
    ])
  })

  it("Add hierarchy to Context Filters skips fields already filtered and disables when every field is already there", () => {
    const result = baseResult()
    const leaf = result.rowAxis[0]
    const target: ClickTarget = { kind: "member", axis: "rows", member: leaf, fieldIndex: null }
    const definition = definitionFor(result, {
      filters: [{ objectId: "column::Product::Category", mode: "include", values: [] }],
    })

    const action = findAction(resolve(target, result, definition), "add-hierarchy-to-filters")
    expect(action.commands).toEqual([{ type: "AddAxisItem", axis: "filters", objectId: "column::Product::Subcategory" }])

    const bothFiltered = definitionFor(result, {
      filters: [
        { objectId: "column::Product::Category", mode: "include", values: [] },
        { objectId: "column::Product::Subcategory", mode: "include", values: [] },
      ],
    })
    expect(findAction(resolve(target, result, bothFiltered), "add-hierarchy-to-filters").disabled).toBe(true)
  })
})

describe("resolveContextMenu -- field header", () => {
  it("Tabular: sort/move/add-to-filters/remove target exactly the clicked field, not the whole axis", () => {
    const result = baseResult()
    const target: ClickTarget = { kind: "fieldHeader", axis: "rows", fieldIndex: 1 } // Subcategory

    const sections = resolve(target, result)
    expect(findAction(sections, "sort-asc").commands).toEqual([
      { type: "ChangeSort", target: "rows", by: "column::Product::Subcategory", direction: "asc" },
    ])
    expect(findAction(sections, "move").commands).toEqual([
      { type: "MoveAxisItem", fromAxis: "rows", toAxis: "columns", objectId: "column::Product::Subcategory" },
    ])
    expect(findAction(sections, "remove").commands).toEqual([
      { type: "RemoveAxisItem", axis: "rows", objectId: "column::Product::Subcategory" },
    ])
  })

  it("Expand/Collapse all at this level does not affect other levels (delegates to collapseKeysForLevel)", () => {
    const result = baseResult({
      rowAxis: [
        member(["Bikes", null], { isSubtotal: true }),
        member(["Bikes", "Mountain"]),
        member(["Clothing", null], { isSubtotal: true }),
        member(["Clothing", "Jerseys"]),
      ],
      cells: [[[cell(1, "1")]], [[cell(1, "1")]], [[cell(1, "1")]], [[cell(1, "1")]]],
    })
    const target: ClickTarget = { kind: "fieldHeader", axis: "rows", fieldIndex: 1 }

    const action = findAction(resolve(target, result), "collapse-at-level")
    expect(action.commands).toEqual([{ type: "SetDrillCollapse", axis: "rows", keys: ["Bikes", "Clothing"] }])
  })

  it("Compact combined header (fieldIndex null) batches sort/move/remove across every field on the axis", () => {
    const result = baseResult()
    const target: ClickTarget = { kind: "fieldHeader", axis: "rows", fieldIndex: null }

    const sections = resolve(target, result, undefined, "compact")
    expect(findAction(sections, "sort-asc").commands).toEqual([
      { type: "ChangeSort", target: "rows", by: "column::Product::Category", direction: "asc" },
    ])
    expect(findAction(sections, "remove-hierarchy").commands).toEqual([
      { type: "RemoveAxisItem", axis: "rows", objectId: "column::Product::Category" },
      { type: "RemoveAxisItem", axis: "rows", objectId: "column::Product::Subcategory" },
    ])
  })

  it("Add to Context Filters is disabled once the field is already on Context Filters", () => {
    const result = baseResult()
    const target: ClickTarget = { kind: "fieldHeader", axis: "rows", fieldIndex: 0 }
    const definition = definitionFor(result, {
      filters: [{ objectId: "column::Product::Category", mode: "include", values: [] }],
    })

    expect(findAction(resolve(target, result, definition), "add-to-filters").disabled).toBe(true)
  })
})

describe("resolveContextMenu -- measure cell", () => {
  it("Copy formatted/raw call the clipboard with the display/raw value respectively", () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.assign(navigator, { clipboard: { writeText } })
    const result = baseResult()
    const target: ClickTarget = {
      kind: "measureCell",
      rowMember: result.rowAxis[0],
      columnMember: result.columnAxis[0],
      measure: result.measures[0],
      cell: cell(1234.5, "1,234.50"),
    }

    const sections = resolve(target, result)
    findAction(sections, "copy-formatted").copy?.()
    expect(writeText).toHaveBeenCalledWith("1,234.50")
    findAction(sections, "copy-raw").copy?.()
    expect(writeText).toHaveBeenCalledWith("1234.5")
  })

  it("Sort rows by this measure and Clear measure sort round-trip through ChangeSort/ClearSort", () => {
    const result = baseResult()
    const target: ClickTarget = {
      kind: "measureCell",
      rowMember: result.rowAxis[0],
      columnMember: result.columnAxis[0],
      measure: result.measures[0],
      cell: cell(1, "1"),
    }

    const sections = resolve(target, result)
    expect(findAction(sections, "sort-rows-asc").commands).toEqual([
      { type: "ChangeSort", target: "rows", by: "measure::Sales::Amount", direction: "asc" },
    ])
    expect(findAction(sections, "clear-measure-sort").disabled).toBe(true)

    const sorted = definitionFor(result, {
      sorts: [{ target: "columns", by: "measure::Sales::Amount", direction: "desc" }],
    })
    const clearAction = findAction(resolve(target, result, sorted), "clear-measure-sort")
    expect(clearAction.disabled).toBe(false)
    expect(clearAction.commands).toEqual([{ type: "ClearSort", target: "columns" }])
  })

  it("Keep only / Exclude this row member act on the row's own deepest field only", () => {
    const result = baseResult()
    const target: ClickTarget = {
      kind: "measureCell",
      rowMember: result.rowAxis[0], // ["Bikes", "Mountain"]
      columnMember: result.columnAxis[0],
      measure: result.measures[0],
      cell: cell(1, "1"),
    }

    const action = findAction(resolve(target, result), "keep-only-row")
    expect(action.commands).toEqual([
      { type: "AddAxisItem", axis: "filters", objectId: "column::Product::Subcategory" },
      {
        type: "ApplyFilter",
        objectId: "column::Product::Subcategory",
        mode: "include",
        values: [{ type: "string", key: "Mountain", caption: "Mountain" }],
      },
    ])
  })
})

describe("resolveContextMenu -- measure header", () => {
  it("Sort targets Rows when the analysis has row fields", () => {
    const result = baseResult()
    const target: ClickTarget = { kind: "measureHeader", measure: result.measures[0] }

    const action = findAction(resolve(target, result), "sort-asc")
    expect(action.commands).toEqual([{ type: "ChangeSort", target: "rows", by: "measure::Sales::Amount", direction: "asc" }])
  })

  it("Sort falls back to Columns when the analysis has no row fields", () => {
    const result = baseResult({ rowFields: [], rowAxis: [] })
    const target: ClickTarget = { kind: "measureHeader", measure: result.measures[0] }

    const action = findAction(resolve(target, result), "sort-asc")
    expect(action.commands).toEqual([{ type: "ChangeSort", target: "columns", by: "measure::Sales::Amount", direction: "asc" }])
  })

  it("Move left/right are disabled at the respective boundary, and dispatch ReorderAxisItem otherwise", () => {
    const result = baseResult({
      measures: [
        { objectId: "measure::Sales::Amount", caption: "Amount", dataType: "double", formatString: null },
        { objectId: "measure::Sales::Margin", caption: "Margin", dataType: "double", formatString: null },
      ],
    })
    const definition = definitionFor(result)

    const first: ClickTarget = { kind: "measureHeader", measure: result.measures[0] }
    const firstSections = resolveContextMenu(first, { definition, result, rowLayout: "tabular", drill: EMPTY_DRILL })
    expect(findAction(firstSections, "move-left").disabled).toBe(true)
    expect(findAction(firstSections, "move-right").disabled).toBe(false)
    expect(findAction(firstSections, "move-right").commands).toEqual([
      { type: "ReorderAxisItem", axis: "measures", objectId: "measure::Sales::Amount", toIndex: 1 },
    ])

    const last: ClickTarget = { kind: "measureHeader", measure: result.measures[1] }
    const lastSections = resolveContextMenu(last, { definition, result, rowLayout: "tabular", drill: EMPTY_DRILL })
    expect(findAction(lastSections, "move-right").disabled).toBe(true)
    expect(findAction(lastSections, "move-left").disabled).toBe(false)
  })

  it("Remove dispatches RemoveAxisItem on the measures axis", () => {
    const result = baseResult()
    const target: ClickTarget = { kind: "measureHeader", measure: result.measures[0] }

    const action = findAction(resolve(target, result), "remove")
    expect(action.commands).toEqual([{ type: "RemoveAxisItem", axis: "measures", objectId: "measure::Sales::Amount" }])
  })
})
