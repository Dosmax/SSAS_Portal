import { describe, expect, it } from "vitest"
import {
  applyAnalysisCommand,
  createEmptyDefinition,
  defaultAxisFor,
  type AnalysisDefinition,
  type ObjectAuthorization,
} from "./analysisState"

const authorization: ObjectAuthorization = {
  resolve: (objectId) => {
    if (objectId === "measure::Sales::Amount") return { kind: "measure" }
    if (objectId === "measure::Sales::Quantity") return { kind: "measure" }
    if (objectId === "column::Date::CalendarYear") return { kind: "column", physicalKey: "Date::CalendarYear" }
    if (objectId === "column::Date::CalendarMonth") return { kind: "column", physicalKey: "Date::CalendarMonth" }
    if (objectId === "column::Product::Category") return { kind: "column", physicalKey: "Product::Category" }
    // TASK-0017: a Level resolving to the SAME physical field as
    // column::Date::CalendarYear -- the client-side mirror of AnalysisValidator resolving
    // level::Date::Calendar::Year to the "Calendar Year"/"CalendarYear" column.
    if (objectId === "level::Date::Calendar::Year") return { kind: "level", physicalKey: "Date::CalendarYear" }
    return undefined
  },
}

function empty(): AnalysisDefinition {
  return createEmptyDefinition("model-1")
}

describe("defaultAxisFor", () => {
  it("routes measures to the Measures shelf and columns to Rows", () => {
    expect(defaultAxisFor("measure")).toBe("measures")
    expect(defaultAxisFor("column")).toBe("rows")
  })
})

describe("applyAnalysisCommand AddAxisItem", () => {
  it("adds an eligible column to rows", () => {
    const result = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    expect(result.ok).toBe(true)
    if (result.ok) {
      expect(result.definition.rows).toEqual([{ objectId: "column::Date::CalendarYear", insertion: "without-details" }])
    }
  })

  it("rejects a measure added to Rows", () => {
    const result = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "measure::Sales::Amount" },
      authorization,
    )
    expect(result.ok).toBe(false)
  })

  it("rejects an unknown object id", () => {
    const result = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Ghost::Nope" },
      authorization,
    )
    expect(result.ok).toBe(false)
  })

  // Gap 1 (code-reviewer, test-coverage): physicalKeyOf (~line 158-159) falls back to the
  // raw objectId for a "measure" kind (no physicalKey is ever reported for measures), so two
  // DIFFERENT measure object IDs must never collide through the duplicate-detection path --
  // unlike a column/level pair, which legitimately CAN share a physicalKey. Both additions
  // must succeed and both end up on the Measures shelf.
  it("adds two distinct measures to the Measures shelf without a false duplicate rejection", () => {
    const first = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "measures", objectId: "measure::Sales::Amount" },
      authorization,
    )
    expect(first.ok).toBe(true)
    if (!first.ok) return
    const second = applyAnalysisCommand(
      first.definition,
      { type: "AddAxisItem", axis: "measures", objectId: "measure::Sales::Quantity" },
      authorization,
    )
    expect(second.ok).toBe(true)
    if (second.ok) {
      expect(second.definition.measures).toEqual([
        { objectId: "measure::Sales::Amount", insertion: "without-details" },
        { objectId: "measure::Sales::Quantity", insertion: "without-details" },
      ])
    }
  })

  it("rejects a duplicate object on the same axis", () => {
    const once = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    expect(once.ok).toBe(true)
    if (!once.ok) return
    const twice = applyAnalysisCommand(
      once.definition,
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    expect(twice.ok).toBe(false)
  })
})

describe("applyAnalysisCommand RemoveAxisItem", () => {
  it("removes a present item and no-ops with a reason for a missing one", () => {
    const added = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!added.ok) throw new Error("setup failed")
    const removed = applyAnalysisCommand(
      added.definition,
      { type: "RemoveAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    expect(removed.ok).toBe(true)
    if (removed.ok) expect(removed.definition.rows).toEqual([])

    const missing = applyAnalysisCommand(
      empty(),
      { type: "RemoveAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    expect(missing.ok).toBe(false)
  })
})

describe("applyAnalysisCommand MoveAxisItem", () => {
  it("moves an eligible column from rows to columns", () => {
    const added = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!added.ok) throw new Error("setup failed")
    const moved = applyAnalysisCommand(
      added.definition,
      { type: "MoveAxisItem", fromAxis: "rows", toAxis: "columns", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    expect(moved.ok).toBe(true)
    if (moved.ok) {
      expect(moved.definition.rows).toEqual([])
      expect(moved.definition.columns).toEqual([{ objectId: "column::Date::CalendarYear", insertion: "without-details" }])
    }
  })

  it("rejects moving a measure out of the Measures shelf", () => {
    const added = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "measures", objectId: "measure::Sales::Amount" },
      authorization,
    )
    if (!added.ok) throw new Error("setup failed")
    const moved = applyAnalysisCommand(
      added.definition,
      { type: "MoveAxisItem", fromAxis: "measures", toAxis: "rows", objectId: "measure::Sales::Amount" },
      authorization,
    )
    expect(moved.ok).toBe(false)
  })
})

describe("applyAnalysisCommand ReorderAxisItem", () => {
  it("changes the item order within the same axis", () => {
    const first = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!first.ok) throw new Error("setup failed")
    const second = applyAnalysisCommand(
      first.definition,
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarMonth" },
      authorization,
    )
    if (!second.ok) throw new Error("setup failed")
    const reordered = applyAnalysisCommand(
      second.definition,
      { type: "ReorderAxisItem", axis: "rows", objectId: "column::Date::CalendarMonth", toIndex: 0 },
      authorization,
    )
    expect(reordered.ok).toBe(true)
    if (reordered.ok) {
      expect(reordered.definition.rows.map((item) => item.objectId)).toEqual([
        "column::Date::CalendarMonth",
        "column::Date::CalendarYear",
      ])
    }
  })
})

describe("applyAnalysisCommand ReplaceAxisItem", () => {
  it("swaps one chip for an eligible replacement in place", () => {
    const added = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!added.ok) throw new Error("setup failed")
    const replaced = applyAnalysisCommand(
      added.definition,
      {
        type: "ReplaceAxisItem",
        axis: "rows",
        objectId: "column::Date::CalendarYear",
        withObjectId: "column::Date::CalendarMonth",
      },
      authorization,
    )
    expect(replaced.ok).toBe(true)
    if (replaced.ok) {
      expect(replaced.definition.rows).toEqual([{ objectId: "column::Date::CalendarMonth", insertion: "without-details" }])
    }
  })
})

describe("applyAnalysisCommand ApplyFilter / ClearFilter", () => {
  function withFilterField() {
    const added = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "filters", objectId: "column::Product::Category" },
      authorization,
    )
    if (!added.ok) throw new Error("setup failed")
    return added.definition
  }

  it("sets mode and values on a filter already on the shelf", () => {
    const applied = applyAnalysisCommand(
      withFilterField(),
      {
        type: "ApplyFilter",
        objectId: "column::Product::Category",
        mode: "include",
        values: [{ type: "string", key: "Bikes", caption: "Bikes" }],
      },
      authorization,
    )
    expect(applied.ok).toBe(true)
    if (applied.ok) {
      expect(applied.definition.filters).toEqual([
        {
          objectId: "column::Product::Category",
          mode: "include",
          values: [{ type: "string", key: "Bikes", caption: "Bikes" }],
        },
      ])
    }
  })

  it("supports exclude mode", () => {
    const applied = applyAnalysisCommand(
      withFilterField(),
      {
        type: "ApplyFilter",
        objectId: "column::Product::Category",
        mode: "exclude",
        values: [{ type: "string", key: "Clothing", caption: "Clothing" }],
      },
      authorization,
    )
    expect(applied.ok).toBe(true)
    if (applied.ok) expect(applied.definition.filters[0].mode).toBe("exclude")
  })

  it("rejects ApplyFilter for an objectId not on the Context Filters shelf", () => {
    const applied = applyAnalysisCommand(
      empty(),
      {
        type: "ApplyFilter",
        objectId: "column::Product::Category",
        mode: "include",
        values: [{ type: "string", key: "Bikes", caption: "Bikes" }],
      },
      authorization,
    )
    expect(applied.ok).toBe(false)
  })

  it("ClearFilter empties values but keeps the field on the shelf (All = no filter)", () => {
    const applied = applyAnalysisCommand(
      withFilterField(),
      {
        type: "ApplyFilter",
        objectId: "column::Product::Category",
        mode: "include",
        values: [{ type: "string", key: "Bikes", caption: "Bikes" }],
      },
      authorization,
    )
    if (!applied.ok) throw new Error("setup failed")
    const cleared = applyAnalysisCommand(
      applied.definition,
      { type: "ClearFilter", objectId: "column::Product::Category" },
      authorization,
    )
    expect(cleared.ok).toBe(true)
    if (cleared.ok) {
      expect(cleared.definition.filters).toEqual([
        { objectId: "column::Product::Category", mode: "include", values: [] },
      ])
    }
  })

  it("rejects ClearFilter for an objectId not on the Context Filters shelf", () => {
    const cleared = applyAnalysisCommand(empty(), { type: "ClearFilter", objectId: "column::Product::Category" }, authorization)
    expect(cleared.ok).toBe(false)
  })
})

describe("applyAnalysisCommand ResetWorkspace", () => {
  it("returns to an empty definition for the same model", () => {
    const added = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!added.ok) throw new Error("setup failed")
    const reset = applyAnalysisCommand(added.definition, { type: "ResetWorkspace" }, authorization)
    expect(reset.ok).toBe(true)
    if (reset.ok) {
      expect(reset.definition).toEqual(createEmptyDefinition("model-1"))
    }
  })
})

describe("applyAnalysisCommand ChangeSort / ClearSort", () => {
  function withRowsAndMeasure(): AnalysisDefinition {
    const added = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!added.ok) throw new Error("setup failed")
    const withMeasure = applyAnalysisCommand(
      added.definition,
      { type: "AddAxisItem", axis: "measures", objectId: "measure::Sales::Amount" },
      authorization,
    )
    if (!withMeasure.ok) throw new Error("setup failed")
    return withMeasure.definition
  }

  it("sets a label sort when by is a field already on the target axis", () => {
    const result = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "ChangeSort", target: "rows", by: "column::Date::CalendarYear", direction: "asc" },
      authorization,
    )
    expect(result.ok).toBe(true)
    if (result.ok) {
      expect(result.definition.sorts).toEqual([{ target: "rows", by: "column::Date::CalendarYear", direction: "asc" }])
    }
  })

  it("sets a measure sort when by is a measure already on Measures", () => {
    const result = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "ChangeSort", target: "rows", by: "measure::Sales::Amount", direction: "desc" },
      authorization,
    )
    expect(result.ok).toBe(true)
    if (result.ok) {
      expect(result.definition.sorts).toEqual([{ target: "rows", by: "measure::Sales::Amount", direction: "desc" }])
    }
  })

  it("rejects a sort by an object not already on the analysis", () => {
    const result = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "ChangeSort", target: "rows", by: "column::Product::Category", direction: "asc" },
      authorization,
    )
    expect(result.ok).toBe(false)
  })

  it("rejects a measure sort on an axis with no fields", () => {
    const result = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "ChangeSort", target: "columns", by: "measure::Sales::Amount", direction: "asc" },
      authorization,
    )
    expect(result.ok).toBe(false)
  })

  it("replaces any prior sort for the same target axis", () => {
    const first = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "ChangeSort", target: "rows", by: "column::Date::CalendarYear", direction: "asc" },
      authorization,
    )
    if (!first.ok) throw new Error("setup failed")
    const second = applyAnalysisCommand(
      first.definition,
      { type: "ChangeSort", target: "rows", by: "measure::Sales::Amount", direction: "desc" },
      authorization,
    )
    expect(second.ok).toBe(true)
    if (second.ok) {
      expect(second.definition.sorts).toEqual([{ target: "rows", by: "measure::Sales::Amount", direction: "desc" }])
    }
  })

  it("clears an active sort", () => {
    const sorted = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "ChangeSort", target: "rows", by: "column::Date::CalendarYear", direction: "asc" },
      authorization,
    )
    if (!sorted.ok) throw new Error("setup failed")
    const cleared = applyAnalysisCommand(sorted.definition, { type: "ClearSort", target: "rows" }, authorization)
    expect(cleared.ok).toBe(true)
    if (cleared.ok) {
      expect(cleared.definition.sorts).toEqual([])
    }
  })

  it("rejects ClearSort when the target axis has no active sort", () => {
    const result = applyAnalysisCommand(withRowsAndMeasure(), { type: "ClearSort", target: "rows" }, authorization)
    expect(result.ok).toBe(false)
  })
})

describe("applyAnalysisCommand SetTopBottom / ClearTopBottom", () => {
  function withRowsAndMeasure(): AnalysisDefinition {
    const added = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!added.ok) throw new Error("setup failed")
    const withMeasure = applyAnalysisCommand(
      added.definition,
      { type: "AddAxisItem", axis: "measures", objectId: "measure::Sales::Amount" },
      authorization,
    )
    if (!withMeasure.ok) throw new Error("setup failed")
    return withMeasure.definition
  }

  it("sets an overall Top N", () => {
    const result = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "SetTopBottom", target: "rows", by: "measure::Sales::Amount", direction: "top", count: 10 },
      authorization,
    )
    expect(result.ok).toBe(true)
    if (result.ok) {
      expect(result.definition.topBottom).toEqual({ target: "rows", by: "measure::Sales::Amount", direction: "top", count: 10 })
    }
  })

  it("rejects Top/Bottom N on an axis with no fields", () => {
    const result = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "SetTopBottom", target: "columns", by: "measure::Sales::Amount", direction: "top", count: 10 },
      authorization,
    )
    expect(result.ok).toBe(false)
  })

  it("rejects Top/Bottom N by an object that is not a measure already on Measures", () => {
    const result = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "SetTopBottom", target: "rows", by: "column::Date::CalendarYear", direction: "top", count: 10 },
      authorization,
    )
    expect(result.ok).toBe(false)
  })

  it("rejects a non-positive count", () => {
    const result = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "SetTopBottom", target: "rows", by: "measure::Sales::Amount", direction: "top", count: 0 },
      authorization,
    )
    expect(result.ok).toBe(false)
  })

  it("clears an active Top/Bottom N", () => {
    const applied = applyAnalysisCommand(
      withRowsAndMeasure(),
      { type: "SetTopBottom", target: "rows", by: "measure::Sales::Amount", direction: "top", count: 10 },
      authorization,
    )
    if (!applied.ok) throw new Error("setup failed")
    const cleared = applyAnalysisCommand(applied.definition, { type: "ClearTopBottom" }, authorization)
    expect(cleared.ok).toBe(true)
    if (cleared.ok) {
      expect(cleared.definition.topBottom).toBeNull()
    }
  })

  it("rejects ClearTopBottom when there is no active Top/Bottom N", () => {
    const result = applyAnalysisCommand(withRowsAndMeasure(), { type: "ClearTopBottom" }, authorization)
    expect(result.ok).toBe(false)
  })
})

describe("applyAnalysisCommand ToggleTotals / ToggleSuppression", () => {
  it("flips one totals flag without touching the others", () => {
    const result = applyAnalysisCommand(empty(), { type: "ToggleTotals", field: "subtotals" }, authorization)
    expect(result.ok).toBe(true)
    if (result.ok) {
      expect(result.definition.totals).toEqual({ rows: true, columns: true, subtotals: false })
    }
  })

  it("flips one suppression flag without touching the others", () => {
    const result = applyAnalysisCommand(empty(), { type: "ToggleSuppression", field: "zeroRows" }, authorization)
    expect(result.ok).toBe(true)
    if (result.ok) {
      expect(result.definition.suppression).toEqual({
        blankRows: true,
        blankColumns: true,
        zeroRows: true,
        zeroColumns: false,
      })
    }
  })

  // Finding 1 (code-reviewer): a collapsed drill key's "expand" affordance depends on the
  // subtotal row/column it was collapsed from still being returned by the server, which
  // stops happening once subtotals (or that axis's own grand total) are toggled off.
  // finalizeDefinition must clear the affected axis's drill state whenever its own
  // totals/subtotals setting changes, so a stale collapse key can never silently hide
  // ordinary detail rows with no way to undo it.
  it("clears row drill collapse state when subtotals are toggled off with an active collapse", () => {
    const rowed = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!rowed.ok) throw new Error("setup failed")
    const drilled = applyAnalysisCommand(rowed.definition, { type: "DrillDown", axis: "rows", key: "2012" }, authorization)
    if (!drilled.ok) throw new Error("setup failed")
    expect(drilled.definition.drill.collapsedRowKeys).toEqual(["2012"])

    const subtotalsOff = applyAnalysisCommand(drilled.definition, { type: "ToggleTotals", field: "subtotals" }, authorization)
    expect(subtotalsOff.ok).toBe(true)
    if (subtotalsOff.ok) {
      expect(subtotalsOff.definition.totals.subtotals).toBe(false)
      expect(subtotalsOff.definition.drill).toEqual({ collapsedRowKeys: [], collapsedColumnKeys: [] })
    }
  })

  it("clears only the affected axis's drill collapse state when that axis's own grand-total setting changes", () => {
    const rowed = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!rowed.ok) throw new Error("setup failed")
    const columned = applyAnalysisCommand(
      rowed.definition,
      { type: "AddAxisItem", axis: "columns", objectId: "column::Product::Category" },
      authorization,
    )
    if (!columned.ok) throw new Error("setup failed")
    const rowDrilled = applyAnalysisCommand(columned.definition, { type: "DrillDown", axis: "rows", key: "2012" }, authorization)
    if (!rowDrilled.ok) throw new Error("setup failed")
    const columnDrilled = applyAnalysisCommand(rowDrilled.definition, { type: "DrillDown", axis: "columns", key: "Bikes" }, authorization)
    if (!columnDrilled.ok) throw new Error("setup failed")
    expect(columnDrilled.definition.drill).toEqual({ collapsedRowKeys: ["2012"], collapsedColumnKeys: ["Bikes"] })

    const rowTotalsOff = applyAnalysisCommand(columnDrilled.definition, { type: "ToggleTotals", field: "rows" }, authorization)
    expect(rowTotalsOff.ok).toBe(true)
    if (rowTotalsOff.ok) {
      // Only the rows axis's own grand-total setting changed -- only its collapse state
      // is cleared; the columns axis's collapse is untouched.
      expect(rowTotalsOff.definition.drill).toEqual({ collapsedRowKeys: [], collapsedColumnKeys: ["Bikes"] })
    }
  })
})

describe("applyAnalysisCommand SwapAxes", () => {
  it("swaps rows and columns and remaps sort/Top-Bottom-N targets", () => {
    const rowed = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!rowed.ok) throw new Error("setup failed")
    const columned = applyAnalysisCommand(
      rowed.definition,
      { type: "AddAxisItem", axis: "columns", objectId: "column::Product::Category" },
      authorization,
    )
    if (!columned.ok) throw new Error("setup failed")
    const measured = applyAnalysisCommand(
      columned.definition,
      { type: "AddAxisItem", axis: "measures", objectId: "measure::Sales::Amount" },
      authorization,
    )
    if (!measured.ok) throw new Error("setup failed")
    const sorted = applyAnalysisCommand(
      measured.definition,
      { type: "ChangeSort", target: "rows", by: "column::Date::CalendarYear", direction: "asc" },
      authorization,
    )
    if (!sorted.ok) throw new Error("setup failed")
    const withTopBottom = applyAnalysisCommand(
      sorted.definition,
      { type: "SetTopBottom", target: "columns", by: "measure::Sales::Amount", direction: "top", count: 5 },
      authorization,
    )
    if (!withTopBottom.ok) throw new Error("setup failed")

    const swapped = applyAnalysisCommand(withTopBottom.definition, { type: "SwapAxes" }, authorization)
    expect(swapped.ok).toBe(true)
    if (swapped.ok) {
      expect(swapped.definition.rows).toEqual([{ objectId: "column::Product::Category", insertion: "without-details" }])
      expect(swapped.definition.columns).toEqual([{ objectId: "column::Date::CalendarYear", insertion: "without-details" }])
      expect(swapped.definition.sorts).toEqual([{ target: "columns", by: "column::Date::CalendarYear", direction: "asc" }])
      expect(swapped.definition.topBottom).toEqual({ target: "rows", by: "measure::Sales::Amount", direction: "top", count: 5 })
    }
  })

  it("swaps collapsed drill keys between axes", () => {
    const rowed = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!rowed.ok) throw new Error("setup failed")
    const drilled = applyAnalysisCommand(rowed.definition, { type: "DrillDown", axis: "rows", key: "2012" }, authorization)
    if (!drilled.ok) throw new Error("setup failed")

    const swapped = applyAnalysisCommand(drilled.definition, { type: "SwapAxes" }, authorization)
    expect(swapped.ok).toBe(true)
    if (swapped.ok) {
      expect(swapped.definition.drill).toEqual({ collapsedRowKeys: [], collapsedColumnKeys: ["2012"] })
    }
  })
})

describe("applyAnalysisCommand DrillDown / DrillUp", () => {
  it("collapses and expands a row group", () => {
    const collapsed = applyAnalysisCommand(empty(), { type: "DrillDown", axis: "rows", key: "2012" }, authorization)
    expect(collapsed.ok).toBe(true)
    if (collapsed.ok) {
      expect(collapsed.definition.drill.collapsedRowKeys).toEqual(["2012"])
    }
    if (!collapsed.ok) throw new Error("setup failed")

    const expanded = applyAnalysisCommand(collapsed.definition, { type: "DrillUp", axis: "rows", key: "2012" }, authorization)
    expect(expanded.ok).toBe(true)
    if (expanded.ok) {
      expect(expanded.definition.drill.collapsedRowKeys).toEqual([])
    }
  })

  it("rejects collapsing an already-collapsed key", () => {
    const collapsed = applyAnalysisCommand(empty(), { type: "DrillDown", axis: "rows", key: "2012" }, authorization)
    if (!collapsed.ok) throw new Error("setup failed")
    const again = applyAnalysisCommand(collapsed.definition, { type: "DrillDown", axis: "rows", key: "2012" }, authorization)
    expect(again.ok).toBe(false)
  })

  it("rejects expanding a key that is not collapsed", () => {
    const result = applyAnalysisCommand(empty(), { type: "DrillUp", axis: "rows", key: "2012" }, authorization)
    expect(result.ok).toBe(false)
  })
})

describe("applyAnalysisCommand SetDrillCollapse", () => {
  it("replaces one axis's whole collapsed set, leaving the other axis untouched", () => {
    const columnCollapsed = applyAnalysisCommand(
      empty(),
      { type: "DrillDown", axis: "columns", key: "Bikes" },
      authorization,
    )
    if (!columnCollapsed.ok) throw new Error("setup failed")

    const rowsToLevel1 = applyAnalysisCommand(
      columnCollapsed.definition,
      { type: "SetDrillCollapse", axis: "rows", keys: ["Canada", "USA"] },
      authorization,
    )
    expect(rowsToLevel1.ok).toBe(true)
    if (!rowsToLevel1.ok) throw new Error("setup failed")
    expect(rowsToLevel1.definition.drill.collapsedRowKeys).toEqual(["Canada", "USA"])
    expect(rowsToLevel1.definition.drill.collapsedColumnKeys).toEqual(["Bikes"])

    // "Expand all" is the same command with an empty key set -- not a separate concept.
    const expandAll = applyAnalysisCommand(
      rowsToLevel1.definition,
      { type: "SetDrillCollapse", axis: "rows", keys: [] },
      authorization,
    )
    expect(expandAll.ok).toBe(true)
    if (expandAll.ok) {
      expect(expandAll.definition.drill.collapsedRowKeys).toEqual([])
      expect(expandAll.definition.drill.collapsedColumnKeys).toEqual(["Bikes"])
    }
  })

  it("deduplicates keys and rejects a set that changes nothing, whatever order it arrives in", () => {
    const first = applyAnalysisCommand(
      empty(),
      { type: "SetDrillCollapse", axis: "rows", keys: ["USA", "Canada", "USA"] },
      authorization,
    )
    expect(first.ok).toBe(true)
    if (!first.ok) throw new Error("setup failed")
    expect(first.definition.drill.collapsedRowKeys).toEqual(["Canada", "USA"])

    const sameSetDifferentOrder = applyAnalysisCommand(
      first.definition,
      { type: "SetDrillCollapse", axis: "rows", keys: ["USA", "Canada"] },
      authorization,
    )
    expect(sameSetDifferentOrder.ok).toBe(false)
  })

  it("survives finalizeDefinition, which only clears drill on a field or totals change", () => {
    const rowed = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!rowed.ok) throw new Error("setup failed")
    const collapsed = applyAnalysisCommand(
      rowed.definition,
      { type: "SetDrillCollapse", axis: "rows", keys: ["2012"] },
      authorization,
    )
    expect(collapsed.ok).toBe(true)
    if (collapsed.ok) {
      expect(collapsed.definition.drill.collapsedRowKeys).toEqual(["2012"])
    }
  })
})

describe("finalizeDefinition (via applyAnalysisCommand)", () => {
  it("prunes a sort whose field is removed from its axis", () => {
    const rowed = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!rowed.ok) throw new Error("setup failed")
    const sorted = applyAnalysisCommand(
      rowed.definition,
      { type: "ChangeSort", target: "rows", by: "column::Date::CalendarYear", direction: "asc" },
      authorization,
    )
    if (!sorted.ok) throw new Error("setup failed")

    const removed = applyAnalysisCommand(
      sorted.definition,
      { type: "RemoveAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    expect(removed.ok).toBe(true)
    if (removed.ok) {
      expect(removed.definition.sorts).toEqual([])
    }
  })

  it("clears drill collapse state when the row field composition changes", () => {
    const rowed = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!rowed.ok) throw new Error("setup failed")
    const drilled = applyAnalysisCommand(rowed.definition, { type: "DrillDown", axis: "rows", key: "2012" }, authorization)
    if (!drilled.ok) throw new Error("setup failed")

    const addedSecondField = applyAnalysisCommand(
      drilled.definition,
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarMonth" },
      authorization,
    )
    expect(addedSecondField.ok).toBe(true)
    if (addedSecondField.ok) {
      expect(addedSecondField.definition.drill).toEqual({ collapsedRowKeys: [], collapsedColumnKeys: [] })
    }
  })

  it("clears a Top/Bottom N whose measure is removed from Measures", () => {
    const rowed = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!rowed.ok) throw new Error("setup failed")
    const measured = applyAnalysisCommand(
      rowed.definition,
      { type: "AddAxisItem", axis: "measures", objectId: "measure::Sales::Amount" },
      authorization,
    )
    if (!measured.ok) throw new Error("setup failed")
    const withTopBottom = applyAnalysisCommand(
      measured.definition,
      { type: "SetTopBottom", target: "rows", by: "measure::Sales::Amount", direction: "top", count: 5 },
      authorization,
    )
    if (!withTopBottom.ok) throw new Error("setup failed")

    const removedMeasure = applyAnalysisCommand(
      withTopBottom.definition,
      { type: "RemoveAxisItem", axis: "measures", objectId: "measure::Sales::Amount" },
      authorization,
    )
    expect(removedMeasure.ok).toBe(true)
    if (removedMeasure.ok) {
      expect(removedMeasure.definition.topBottom).toBeNull()
    }
  })
})

// TASK-0017: Hierarchy/Level. A "level" kind behaves exactly like "column" for axis
// eligibility (rows/columns/filters, never measures), and the physical-key duplicate
// guard rejects placing a Level after its underlying Column (or vice versa) on the same
// shelf -- the client-side mirror of AnalysisValidator's seenPhysical check.
describe("applyAnalysisCommand AddAxisItem with a level object", () => {
  it("routes a level to Rows by default, same as a column", () => {
    expect(defaultAxisFor("level")).toBe("rows")
  })

  it("adds an eligible level to rows", () => {
    const result = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "level::Date::Calendar::Year" },
      authorization,
    )
    expect(result.ok).toBe(true)
    if (result.ok) {
      expect(result.definition.rows).toEqual([{ objectId: "level::Date::Calendar::Year", insertion: "without-details" }])
    }
  })

  it("allows a level on Context Filters, same as a column", () => {
    const result = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "filters", objectId: "level::Date::Calendar::Year" },
      authorization,
    )
    expect(result.ok).toBe(true)
  })

  it("rejects a level added to the Measures shelf", () => {
    const result = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "measures", objectId: "level::Date::Calendar::Year" },
      authorization,
    )
    expect(result.ok).toBe(false)
  })

  it("rejects adding a level to a shelf that already holds its underlying column (same physical field)", () => {
    const withColumn = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!withColumn.ok) throw new Error("setup failed")
    const addLevel = applyAnalysisCommand(
      withColumn.definition,
      { type: "AddAxisItem", axis: "rows", objectId: "level::Date::Calendar::Year" },
      authorization,
    )
    expect(addLevel.ok).toBe(false)
  })

  it("rejects adding a column to a shelf that already holds an equivalent level (same physical field), the reverse order", () => {
    const withLevel = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "level::Date::Calendar::Year" },
      authorization,
    )
    if (!withLevel.ok) throw new Error("setup failed")
    const addColumn = applyAnalysisCommand(
      withLevel.definition,
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    expect(addColumn.ok).toBe(false)
  })

  it("still allows the level and column on DIFFERENT shelves (no physical collision across axes is checked by this command)", () => {
    const withColumn = applyAnalysisCommand(
      empty(),
      { type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" },
      authorization,
    )
    if (!withColumn.ok) throw new Error("setup failed")
    const withLevelOnFilters = applyAnalysisCommand(
      withColumn.definition,
      { type: "AddAxisItem", axis: "filters", objectId: "level::Date::Calendar::Year" },
      authorization,
    )
    // Filters and Rows are independent shelves; AddAxisItem's physical-key guard only
    // scans within the destination shelf, matching AnalysisValidator's own per-axis
    // seenPhysical scope (filters are resolved separately from rows/columns there too).
    expect(withLevelOnFilters.ok).toBe(true)
  })
})
