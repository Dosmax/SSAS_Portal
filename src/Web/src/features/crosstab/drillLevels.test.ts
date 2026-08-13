import { describe, expect, it } from "vitest"
import type { AxisMember } from "../../api/types"
import {
  branchDescendants,
  collapseKeyFor,
  collapseKeysForLevel,
  directChildren,
  hasCollapsibleLevels,
  isHiddenByCollapse,
  subtotalBoundary,
  visibleLevel,
} from "./drillLevels"

// A null value means "this field is rolled up" (a subtotal placeholder), matching the
// convention CrosstabGrid.test.tsx already uses for the same server contract.
function member(values: (string | null)[]): AxisMember {
  return {
    values,
    displayValues: values,
    isSubtotal: values.some((v) => v === null),
    isGrandTotal: values.every((v) => v === null),
    rolledUpFields: values.map((v) => v === null),
  }
}

// A 3-field row axis (Country > State > City) exactly as SSAS returns it with
// ROLLUPADDISSUBTOTAL on: grand total, then a level-1 subtotal per country, a level-2
// subtotal per state, and the level-3 detail members.
const THREE_LEVEL_AXIS: readonly AxisMember[] = [
  member([null, null, null]),
  member(["Canada", null, null]),
  member(["Canada", "BC", null]),
  member(["Canada", "BC", "Vancouver"]),
  member(["Canada", "BC", "Victoria"]),
  member(["Canada", "ON", null]),
  member(["Canada", "ON", "Toronto"]),
  member(["USA", null, null]),
  member(["USA", "WA", null]),
  member(["USA", "WA", "Seattle"]),
]

describe("drillLevels", () => {
  it("derives a member's boundary from rolledUpFields, not from value nullness", () => {
    expect(subtotalBoundary(member([null, null, null]))).toBe(0)
    expect(subtotalBoundary(member(["Canada", null, null]))).toBe(1)
    expect(subtotalBoundary(member(["Canada", "BC", "Vancouver"]))).toBe(3)

    // A genuinely-null DETAIL value (rolledUpFields all false) is a real member, not a
    // rollup boundary -- the distinction the server's rolledUpFields signal exists for.
    const nullDetail: AxisMember = {
      values: ["Canada", null, "Vancouver"],
      displayValues: ["Canada", null, "Vancouver"],
      isSubtotal: false,
      isGrandTotal: false,
      rolledUpFields: [false, false, false],
    }
    expect(subtotalBoundary(nullDetail)).toBe(3)
  })

  it("reports an axis as collapsible only when it nests more than one field AND carries rollups", () => {
    expect(hasCollapsibleLevels(THREE_LEVEL_AXIS, 3)).toBe(true)
    // One field: nothing to collapse into.
    expect(hasCollapsibleLevels([member(["Canada"])], 1)).toBe(false)
    // Subtotals off: every member is full detail, so there is no parent row to collapse to.
    expect(
      hasCollapsibleLevels([member(["Canada", "BC", "Vancouver"]), member(["USA", "WA", "Seattle"])], 3),
    ).toBe(false)
  })

  it("collapses to a level by keying every subtotal member at that exact depth", () => {
    expect(collapseKeysForLevel(THREE_LEVEL_AXIS, 3, 1).slice().sort()).toEqual(["Canada", "USA"])

    const level2 = collapseKeysForLevel(THREE_LEVEL_AXIS, 3, 2).slice().sort()
    expect(level2).toEqual([
      collapseKeyFor(member(["Canada", "BC", null])),
      collapseKeyFor(member(["Canada", "ON", null])),
      collapseKeyFor(member(["USA", "WA", null])),
    ])

    // At or beyond the field count means fully expanded.
    expect(collapseKeysForLevel(THREE_LEVEL_AXIS, 3, 3)).toEqual([])
    expect(collapseKeysForLevel(THREE_LEVEL_AXIS, 3, 9)).toEqual([])
  })

  it("hides exactly the members deeper than the collapsed level, keeping that level visible", () => {
    const collapsed = new Set(collapseKeysForLevel(THREE_LEVEL_AXIS, 3, 1))
    const visible = THREE_LEVEL_AXIS.filter((m) => !isHiddenByCollapse(m, collapsed))

    expect(visible.map((m) => m.values.join("/"))).toEqual([
      "//",
      "Canada//",
      "USA//",
    ])
  })

  it("reports the deepest still-visible level, and the full field count when nothing is collapsed", () => {
    expect(visibleLevel(THREE_LEVEL_AXIS, 3, new Set())).toBe(3)
    expect(visibleLevel(THREE_LEVEL_AXIS, 3, new Set(collapseKeysForLevel(THREE_LEVEL_AXIS, 3, 1)))).toBe(1)
    expect(visibleLevel(THREE_LEVEL_AXIS, 3, new Set(collapseKeysForLevel(THREE_LEVEL_AXIS, 3, 2)))).toBe(2)
  })

  it("round-trips: stepping one level out then back in returns the original key set", () => {
    const atThree = collapseKeysForLevel(THREE_LEVEL_AXIS, 3, 3)
    const level = visibleLevel(THREE_LEVEL_AXIS, 3, new Set(atThree))
    const stepOut = collapseKeysForLevel(THREE_LEVEL_AXIS, 3, level - 1)
    expect(visibleLevel(THREE_LEVEL_AXIS, 3, new Set(stepOut))).toBe(2)

    const stepBackIn = collapseKeysForLevel(THREE_LEVEL_AXIS, 3, 3)
    expect(stepBackIn).toEqual(atThree)
  })
})

describe("branchDescendants / directChildren", () => {
  // Powers the crosstab context menu's per-member "Expand/Collapse entire branch" and
  // "Expand one level below" actions -- scoped to ONE member's own subtree, unlike
  // collapseKeysForLevel (a whole axis level).
  it("branchDescendants returns every deeper member sharing the ancestor's own value prefix, not siblings", () => {
    const canadaBc = THREE_LEVEL_AXIS[2] // ["Canada", "BC", null]
    const descendants = branchDescendants(THREE_LEVEL_AXIS, canadaBc)

    expect(descendants.map((m) => m.values)).toEqual([
      ["Canada", "BC", "Vancouver"],
      ["Canada", "BC", "Victoria"],
    ])
  })

  it("branchDescendants returns nothing for the grand total (boundary 0 has no branch of its own)", () => {
    expect(branchDescendants(THREE_LEVEL_AXIS, THREE_LEVEL_AXIS[0])).toEqual([])
  })

  it("branchDescendants returns nothing for a leaf member", () => {
    const vancouver = THREE_LEVEL_AXIS[3]
    expect(branchDescendants(THREE_LEVEL_AXIS, vancouver)).toEqual([])
  })

  it("directChildren returns only the immediate next level, not grandchildren", () => {
    const canada = THREE_LEVEL_AXIS[1] // ["Canada", null, null]
    const children = directChildren(THREE_LEVEL_AXIS, canada)

    expect(children.map((m) => m.values)).toEqual([
      ["Canada", "BC", null],
      ["Canada", "ON", null],
    ])
  })

  it("does not confuse an unrelated member whose values happen to share a text prefix", () => {
    // "Canada" and "CanadaEast" (say) must never be treated as ancestor/descendant just
    // because one string starts with the other -- branchDescendants compares by VALUES
    // slices, not by string prefix.
    const canada = member(["Canada", null, null])
    const canadaEast = member(["CanadaEast", "Region", null])
    const axis = [canada, canadaEast]
    expect(branchDescendants(axis, canada)).toEqual([])
  })
})
