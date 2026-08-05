import { describe, expect, it } from "vitest"
import { buildExplorerIndex, columnObjectId, levelObjectId, measureObjectId, searchExplorerIndex } from "./metadataIndex"
import type { ModelMetadata } from "../api/types"

function sampleMetadata(): ModelMetadata {
  return {
    modelId: "model-1",
    cubeName: "Model",
    retrievedAtUtc: "2026-08-02T00:00:00Z",
    tables: [
      {
        name: "Date",
        isVisible: true,
        columns: [
          { name: "CalendarYear", dataType: "Int64", isVisible: true },
          { name: "FiscalYear", dataType: "Int64", isVisible: true },
          { name: "HiddenHelper", dataType: "Int64", isVisible: false },
        ],
        measures: [],
        hierarchies: [
          {
            name: "Calendar",
            isVisible: true,
            levels: [{ name: "Year", isVisible: true, ordinal: 0, columnName: "CalendarYear", dataType: "int64" }],
          },
          {
            name: "Fiscal",
            isVisible: true,
            levels: [{ name: "Year", isVisible: true, ordinal: 0, columnName: "FiscalYear", dataType: "int64" }],
          },
          {
            name: "Hidden Hierarchy",
            isVisible: false,
            levels: [{ name: "Year", isVisible: true, ordinal: 0, columnName: "CalendarYear", dataType: "int64" }],
          },
        ],
      },
      {
        name: "Sales",
        isVisible: true,
        columns: [],
        measures: [
          { name: "Amount", isVisible: true },
          { name: "InternalCost", isVisible: false },
        ],
      },
      {
        name: "HiddenTable",
        isVisible: false,
        columns: [{ name: "Whatever", dataType: "String", isVisible: true }],
        measures: [],
      },
    ],
  }
}

describe("buildExplorerIndex", () => {
  it("omits every hidden table, column, and measure", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const tableNames = index.tables.map((t) => t.caption)
    expect(tableNames).toEqual(["Date", "Sales"])

    const dateTable = index.tables.find((t) => t.caption === "Date")
    expect(dateTable?.columns.map((c) => c.caption)).toEqual(["CalendarYear", "FiscalYear"])

    const salesTable = index.tables.find((t) => t.caption === "Sales")
    expect(salesTable?.measures.map((m) => m.caption)).toEqual(["Amount"])
  })

  it("resolves eligible object ids and rejects hidden or unknown ones", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const yearId = columnObjectId("Date", "CalendarYear")
    const hiddenId = columnObjectId("Date", "HiddenHelper")
    const amountId = measureObjectId("Sales", "Amount")

    expect(index.authorization.resolve(yearId)).toMatchObject({ kind: "column" })
    expect(index.authorization.resolve(amountId)).toMatchObject({ kind: "measure" })
    expect(index.authorization.resolve(hiddenId)).toBeUndefined()
    expect(index.authorization.resolve("column::Nope::Nope")).toBeUndefined()
  })
})

describe("searchExplorerIndex", () => {
  it("filters tables to matching columns or measures by caption", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const filtered = searchExplorerIndex(index, "amount")
    expect(filtered.tables.map((t) => t.caption)).toEqual(["Sales"])
    expect(filtered.tables[0].measures.map((m) => m.caption)).toEqual(["Amount"])
  })

  it("returns the full index unchanged for an empty query", () => {
    const index = buildExplorerIndex(sampleMetadata())
    expect(searchExplorerIndex(index, "  ")).toEqual(index)
  })
})

// TASK-0017: Hierarchy/Level tree building.
describe("levelObjectId", () => {
  it("joins table, hierarchy, and level names with the 4-segment level:: scheme", () => {
    expect(levelObjectId("Date", "Calendar", "Year")).toBe("level::Date::Calendar::Year")
  })

  it("produces distinct IDs for two levels literally named the same under different hierarchies on the same table", () => {
    expect(levelObjectId("Date", "Calendar", "Year")).not.toBe(levelObjectId("Date", "Fiscal", "Year"))
  })
})

describe("buildExplorerIndex hierarchies", () => {
  it("builds a hierarchy tree, omitting hidden hierarchies", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const dateTable = index.tables.find((t) => t.caption === "Date")

    expect(dateTable?.hierarchies.map((h) => h.caption)).toEqual(["Calendar", "Fiscal"])
    expect(dateTable?.hierarchies[0].levels.map((l) => l.caption)).toEqual(["Year"])
  })

  it("registers a level leaf under its own level:: object ID, separate from the underlying column's own entry", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const calendarYearLevelId = levelObjectId("Date", "Calendar", "Year")
    const fiscalYearLevelId = levelObjectId("Date", "Fiscal", "Year")
    const calendarYearColumnId = columnObjectId("Date", "CalendarYear")

    const levelLeaf = index.describe(calendarYearLevelId)
    const columnLeaf = index.describe(calendarYearColumnId)

    expect(levelLeaf).toMatchObject({ kind: "level", caption: "Year", hierarchyName: "Calendar" })
    expect(columnLeaf).toMatchObject({ kind: "column", caption: "CalendarYear" })
    // Both leaves coexist -- the tree can show Table > Columns > "CalendarYear" AND
    // Table > Hierarchies > Calendar > "Year" at once.
    expect(index.describe(fiscalYearLevelId)).toMatchObject({ kind: "level", caption: "Year", hierarchyName: "Fiscal" })
  })

  it("resolves a level's underlying-column member-search object ID, never a level:: ID", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const calendarYearLevelId = levelObjectId("Date", "Calendar", "Year")

    expect(index.describe(calendarYearLevelId)?.memberSearchObjectId).toBe(columnObjectId("Date", "CalendarYear"))
  })

  it("sets a shared physicalKey for a level and its underlying column, but distinct physicalKeys for Calendar Year vs Fiscal Year", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const calendarYearLevel = index.describe(levelObjectId("Date", "Calendar", "Year"))
    const calendarYearColumn = index.describe(columnObjectId("Date", "CalendarYear"))
    const fiscalYearLevel = index.describe(levelObjectId("Date", "Fiscal", "Year"))

    expect(calendarYearLevel?.physicalKey).toBe(calendarYearColumn?.physicalKey)
    expect(calendarYearLevel?.physicalKey).not.toBe(fiscalYearLevel?.physicalKey)
  })

  it("omits levels belonging to a hidden hierarchy", () => {
    const index = buildExplorerIndex(sampleMetadata())
    expect(index.describe(levelObjectId("Date", "Hidden Hierarchy", "Year"))).toBeUndefined()
  })

  it("searchExplorerIndex filters hierarchy levels by caption, and by hierarchy name", () => {
    const index = buildExplorerIndex(sampleMetadata())

    const byLevelCaption = searchExplorerIndex(index, "year")
    const dateTableByLevel = byLevelCaption.tables.find((t) => t.caption === "Date")
    expect(dateTableByLevel?.hierarchies.map((h) => h.caption)).toEqual(["Calendar", "Fiscal"])

    const byHierarchyCaption = searchExplorerIndex(index, "fiscal")
    const dateTableByHierarchy = byHierarchyCaption.tables.find((t) => t.caption === "Date")
    expect(dateTableByHierarchy?.hierarchies.map((h) => h.caption)).toEqual(["Fiscal"])
  })
})
