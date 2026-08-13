import { describe, expect, it } from "vitest"
import { buildExplorerIndex, columnObjectId, levelObjectId, measureObjectId, searchExplorerIndex } from "./metadataIndex"
import type { ModelMetadata } from "../api/types"

function sampleMetadata(): ModelMetadata {
  return {
    modelId: "model-1",
    cubeName: "Model",
    retrievedAtUtc: "2026-08-02T00:00:00Z",
    // Shaped like the PUBLIC payload since TASK-0023: hidden objects are absent, not
    // flagged, and a level carries the opaque physicalKey of its underlying column instead
    // of that column's name. The keys here are readable stand-ins for the server's keyed
    // hash -- what matters is that a level and its column share one, and that two different
    // columns do not.
    tables: [
      {
        name: "Date",
        columns: [
          { name: "CalendarYear", dataType: "Int64", physicalKey: "k-date-calendaryear" },
          { name: "FiscalYear", dataType: "Int64", physicalKey: "k-date-fiscalyear" },
        ],
        measures: [],
        hierarchies: [
          {
            name: "Calendar",
            levels: [{ name: "Year", ordinal: 0, dataType: "int64", physicalKey: "k-date-calendaryear" }],
          },
          {
            name: "Fiscal",
            levels: [{ name: "Year", ordinal: 0, dataType: "int64", physicalKey: "k-date-fiscalyear" }],
          },
        ],
      },
      {
        name: "Sales",
        columns: [{ name: "SalesRegion", dataType: "String", physicalKey: "k-sales-salesregion" }],
        measures: [{ name: "Amount" }],
      },
    ],
  }
}

describe("buildExplorerIndex", () => {
  it("builds the tree from exactly what the payload contains", () => {
    // Hidden objects are filtered by the API since TASK-0023, so there is nothing left to
    // filter here. That the server really omits them is asserted where it happens, in
    // MetadataResponseMapper's own tests -- not simulated again with a flag this contract
    // no longer carries.
    const index = buildExplorerIndex(sampleMetadata())

    expect(index.tables.map((t) => t.caption)).toEqual(["Date", "Sales"])

    const dateTable = index.tables.find((t) => t.caption === "Date")
    expect(dateTable?.columns.map((c) => c.caption)).toEqual(["CalendarYear", "FiscalYear"])

    const salesTable = index.tables.find((t) => t.caption === "Sales")
    expect(salesTable?.measures.map((m) => m.caption)).toEqual(["Amount"])
  })

  it("resolves object ids that arrived, and rejects any that did not", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const yearId = columnObjectId("Date", "CalendarYear")
    const amountId = measureObjectId("Sales", "Amount")

    expect(index.authorization.resolve(yearId)).toMatchObject({ kind: "column" })
    expect(index.authorization.resolve(amountId)).toMatchObject({ kind: "measure" })
    // An object the payload never mentioned -- withheld or genuinely absent, one answer.
    expect(index.authorization.resolve(columnObjectId("Date", "HiddenHelper"))).toBeUndefined()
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

  // UX review finding: a table-name match previously dumped every child unfiltered
  // (e.g. searching "sales" against a table literally named "Sales" returned all of that
  // table's columns/measures regardless of whether their own captions matched), diluting
  // results in tables with many fields. When at least one field ALSO matches, narrow to
  // those, same as a table whose name doesn't match at all.
  it("narrows a table-name match to fields that also match, when at least one field matches too", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const filtered = searchExplorerIndex(index, "sales")

    const salesTable = filtered.tables.find((t) => t.caption === "Sales")
    expect(salesTable?.columns.map((c) => c.caption)).toEqual(["SalesRegion"])
    // "Amount" doesn't contain "sales" -- must be excluded now that Sales has a genuine
    // field match (SalesRegion) to narrow to, not dumped alongside it.
    expect(salesTable?.measures).toEqual([])
  })

  // The opposite case: the table name is the SOLE match (no field matches at all) --
  // falls back to every child so the table stays browsable instead of vanishing from the
  // results (which .filter((table) => table !== null) would otherwise do once fields were
  // narrowed down to zero).
  it("falls back to every child when the table name is the only match (no field also matches)", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const filtered = searchExplorerIndex(index, "date")

    const dateTable = filtered.tables.find((t) => t.caption === "Date")
    expect(dateTable).toBeDefined()
    expect(dateTable?.columns.map((c) => c.caption)).toEqual(["CalendarYear", "FiscalYear"])
    expect(dateTable?.hierarchies.map((h) => h.caption)).toEqual(["Calendar", "Fiscal"])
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
  it("builds a hierarchy tree from the payload's hierarchies", () => {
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

  it("carries no physical member-search target on a level leaf (TASK-0023)", () => {
    // The browser used to browse a level's members by its underlying COLUMN's object ID,
    // which meant it had to know that column's name. The server resolves the level itself
    // now, so nothing here may carry a second, physical identifier.
    const index = buildExplorerIndex(sampleMetadata())
    const leaf = index.describe(levelObjectId("Date", "Calendar", "Year"))

    expect(leaf).toBeDefined()
    expect(Object.keys(leaf!)).not.toContain("memberSearchObjectId")
  })

  it("sets a shared physicalKey for a level and its underlying column, but distinct physicalKeys for Calendar Year vs Fiscal Year", () => {
    const index = buildExplorerIndex(sampleMetadata())
    const calendarYearLevel = index.describe(levelObjectId("Date", "Calendar", "Year"))
    const calendarYearColumn = index.describe(columnObjectId("Date", "CalendarYear"))
    const fiscalYearLevel = index.describe(levelObjectId("Date", "Fiscal", "Year"))

    expect(calendarYearLevel?.physicalKey).toBe(calendarYearColumn?.physicalKey)
    expect(calendarYearLevel?.physicalKey).not.toBe(fiscalYearLevel?.physicalKey)
  })

  it("does not invent a level for a hierarchy the payload never sent", () => {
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
