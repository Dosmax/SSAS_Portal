import { describe, expect, it } from "vitest"
import type { AxisMember } from "../../api/types"
import { BLANK_MEMBER_LABEL, buildCompactRows } from "./compactRows"
import { joinValuePrefix } from "./drillLevels"

// `rolledUpFields` is the server's explicit per-field rollup signal. It is passed
// explicitly here rather than inferred from null values, because these fixtures turn on
// exactly that distinction: a null that is a ROLLUP placeholder versus a null that is a
// real blank member key.
function m(values: (string | null)[], rolledUpFrom: number, overrides?: Partial<AxisMember>): AxisMember {
  return {
    values,
    displayValues: values,
    isSubtotal: rolledUpFrom < values.length,
    isGrandTotal: rolledUpFrom === 0,
    rolledUpFields: values.map((_, i) => i >= rolledUpFrom),
    ...overrides,
  }
}

const key = (...parts: (string | null)[]) => joinValuePrefix(parts)
const labels = (rows: readonly { label: string }[]) => rows.map((r) => r.label)
const shape = (rows: readonly { label: string; depth: number }[]) =>
  rows.map((r) => `${"  ".repeat(r.depth)}${r.label}`)

describe("buildCompactRows", () => {
  // Regression guard for the root cause behind the reported blank rows: the axis arrives
  // in NO order. Measured against the real server (Account OCG Hierarchy), depths arrived
  // as 6 4 0 2 3 1 5 ... so a tree cannot be produced by walking the array.
  it("arranges an unordered axis into depth-first pre-order", () => {
    const axis = [
      m(["A", "A2", "A3"], 3),
      m(["A", null, null], 1),
      m([null, null, null], 0),
      m(["B", "B2", "B3"], 3),
      m(["A", "A2", null], 2),
      m(["B", null, null], 1),
      m(["B", "B2", null], 2),
    ]

    expect(shape(buildCompactRows(axis, new Set()))).toEqual([
      "Grand Total",
      "A",
      "  A2",
      "    A3",
      "B",
      "  B2",
      "    B3",
    ])
  })

  it("keeps sibling order as the server returned it, so an explicit sort still decides it", () => {
    const axis = [
      m([null, null], 0),
      m(["Zebra", null], 1),
      m(["Apple", null], 1),
      m(["Zebra", "z1"], 2),
      m(["Apple", "a1"], 2),
    ]

    // Zebra before Apple: the arrangement groups children under parents, it does not sort.
    expect(shape(buildCompactRows(axis, new Set()))).toEqual([
      "Grand Total",
      "Zebra",
      "  z1",
      "Apple",
      "  a1",
    ])
  })

  // The ragged shape measured on the real server: the account really sits at L3, the next
  // level is blank padding, and the LEAF level repeats the L3 caption --
  // ALL / AMORTIZED / 1509000 / <blank> / 1509000.
  const RAGGED_AXIS: AxisMember[] = [
    m([null, null, null, null, null], 0),
    m(["ALL", null, null, null, null], 1),
    m(["ALL", "AMORTIZED", null, null, null], 2),
    m(["ALL", "AMORTIZED", "1509000", null, null], 3),
    // Blank padding level: adds no caption of its own, and has a descendant below it.
    m(["ALL", "AMORTIZED", "1509000", null, null], 4),
    m(["ALL", "AMORTIZED", "1509000", null, "1509000"], 5),
  ]

  it("omits a blank padding level and promotes its descendant to the nearest named parent", () => {
    const rows = buildCompactRows(RAGGED_AXIS, new Set())

    // The blank level is gone; nothing renders an empty caption, and nothing is mislabelled
    // "(Blank)" -- padding is structural, not a member.
    expect(labels(rows)).not.toContain("")
    expect(labels(rows)).not.toContain(BLANK_MEMBER_LABEL)
    // The leaf is promoted to sit directly under the named L3 node it belongs to.
    expect(shape(rows)).toEqual(["Grand Total", "ALL", "  AMORTIZED", "    1509000", "      1509000"])
  })

  it("indents from visible depth, not from the physical level index", () => {
    const rows = buildCompactRows(RAGGED_AXIS, new Set())
    const leaf = rows[rows.length - 1]

    // The leaf physically sits at level 5; with the blank padding level compressed out it
    // renders at visible depth 3.
    expect(leaf.collapseKey).toBe(key("ALL", "AMORTIZED", "1509000", null, "1509000"))
    expect(leaf.depth).toBe(3)
  })

  it("compresses several consecutive blank levels at once", () => {
    const axis = [
      m([null, null, null, null, null], 0),
      m(["ALL", null, null, null, null], 1),
      m(["ALL", "L2", null, null, null], 2),
      // Two consecutive blank padding levels between L2 and the named leaf.
      m(["ALL", "L2", null, null, null], 3, { rolledUpFields: [false, false, false, true, true] }),
      m(["ALL", "L2", null, null, null], 4, { rolledUpFields: [false, false, false, false, true] }),
      m(["ALL", "L2", null, null, "LEAF"], 5),
    ]

    expect(shape(buildCompactRows(axis, new Set()))).toEqual(["Grand Total", "ALL", "  L2", "    LEAF"])
  })

  it("keeps a blank structural node's named descendants distinct rather than merging them", () => {
    const axis = [
      m([null, null, null], 0),
      m(["ALL", null, null], 1),
      // One blank structural level carrying TWO different named children.
      m(["ALL", null, null], 2, { rolledUpFields: [false, false, true] }),
      m(["ALL", null, "FIRST"], 3),
      m(["ALL", null, "SECOND"], 3),
    ]

    const rows = buildCompactRows(axis, new Set())
    expect(shape(rows)).toEqual(["Grand Total", "ALL", "  FIRST", "  SECOND"])
    // Distinct members keep distinct semantic keys -- blank captions never collapse two
    // members into one row.
    expect(rows.find((r) => r.label === "FIRST")!.collapseKey).toBe(key("ALL", null, "FIRST"))
    expect(rows.find((r) => r.label === "SECOND")!.collapseKey).toBe(key("ALL", null, "SECOND"))
  })

  // The other real case measured on the server: a member blank at EVERY level, carrying
  // its own data. It is a genuine SSAS unknown/blank member, not padding.
  it("labels a real blank member instead of hiding it or leaving the row empty", () => {
    const axis = [
      m([null, null, null], 0),
      m(["ALL", null, null], 1),
      // The blank family: rollups at depth 1 and 2, then the actual leaf, all keys null.
      m([null, null, null], 1, { rolledUpFields: [false, true, true], isGrandTotal: false }),
      m([null, null, null], 2, { rolledUpFields: [false, false, true], isGrandTotal: false }),
      m([null, null, null], 3, { rolledUpFields: [false, false, false], isGrandTotal: false }),
    ]

    const rows = buildCompactRows(axis, new Set())

    // Exactly one visible row for it -- its own rollup levels are structural -- and it is
    // labelled, not blank.
    expect(rows.filter((r) => r.isBlankMember)).toHaveLength(1)
    const blank = rows.find((r) => r.isBlankMember)!
    expect(blank.label).toBe(BLANK_MEMBER_LABEL)
    expect(blank.hasChildren).toBe(false)
    // Its own row still points at a real axis row, so its measure cells render normally.
    expect(blank.originalIndex).toBe(4)
  })

  it("collapses a visible parent across skipped blank levels, hiding every semantic descendant", () => {
    const axis = [
      m([null, null, null, null], 0),
      m(["ALL", null, null, null], 1),
      m(["ALL", "L2", null, null], 2),
      m(["ALL", "L2", null, null], 3, { rolledUpFields: [false, false, false, true] }),
      m(["ALL", "L2", null, "LEAF"], 4),
    ]

    const expanded = buildCompactRows(axis, new Set())
    expect(shape(expanded)).toEqual(["Grand Total", "ALL", "  L2", "    LEAF"])

    // Collapsing the VISIBLE parent (L2) must hide LEAF even though the two are separated
    // by a structural level that is not itself rendered.
    const collapsed = buildCompactRows(axis, new Set([key("ALL", "L2")]))
    expect(shape(collapsed)).toEqual(["Grand Total", "ALL", "  L2"])
    expect(collapsed.find((r) => r.label === "L2")!.hasChildren).toBe(true)
  })

  it("reports hasChildren from promoted descendants, so a compressed branch stays expandable", () => {
    const rows = buildCompactRows(RAGGED_AXIS, new Set())
    expect(rows.find((r) => r.label === "AMORTIZED")!.hasChildren).toBe(true)
    // The named L3 node reaches its leaf only through the compressed blank level, and must
    // still report that it has something to expand.
    expect(rows[3].hasChildren).toBe(true)
    // The leaf itself has nothing beneath it.
    expect(rows[4].hasChildren).toBe(false)
  })

  it("never re-indexes the data: every row still points at its original axis position", () => {
    const rows = buildCompactRows(RAGGED_AXIS, new Set())
    for (const row of rows) {
      expect(RAGGED_AXIS[row.originalIndex]).toBeDefined()
    }
    // Arrangement is a permutation of the rows it keeps -- no duplicates.
    expect(new Set(rows.map((r) => r.originalIndex)).size).toBe(rows.length)
  })

  it("leaves a non-ragged hierarchy exactly as deep as its physical levels", () => {
    const axis = [
      m([null, null, null], 0),
      m(["A", null, null], 1),
      m(["A", "B", null], 2),
      m(["A", "B", "C"], 3),
    ]
    expect(shape(buildCompactRows(axis, new Set()))).toEqual(["Grand Total", "A", "  B", "    C"])
  })
})

// VISUAL COMPRESSION OF A REDUNDANT RAGGED LEAF -- not semantic deduplication. A ragged
// model can end a branch with a leaf that repeats its parent's caption and values exactly;
// where that is provably redundant the pair draws as one row. Every condition below must
// hold, and each test pins one of them.
describe("buildCompactRows redundant-leaf compression", () => {
  // ALL > AMORTIZED > 1509000 (named L3) > <blank padding> > 1509000 (leaf repeating L3).
  function raggedAxis(): AxisMember[] {
    return [
      m([null, null, null, null, null], 0),
      m(["ALL", null, null, null, null], 1),
      m(["ALL", "AMORTIZED", null, null, null], 2),
      m(["ALL", "AMORTIZED", "1509000", null, null], 3),
      m(["ALL", "AMORTIZED", "1509000", null, null], 4),
      m(["ALL", "AMORTIZED", "1509000", null, "1509000"], 5),
    ]
  }

  // One column, one measure. Same raw value on every row unless a test overrides it.
  function cellsFor(rowCount: number, overrides?: Record<number, number>) {
    return Array.from({ length: rowCount }, (_, i) => [[{ raw: overrides?.[i] ?? 100, display: "100", isBlank: false }]])
  }

  it("1. draws a single row when the only child is a terminal leaf with the same caption and values", () => {
    const axis = raggedAxis()
    const rows = buildCompactRows(axis, new Set(), cellsFor(axis.length))

    expect(shape(rows)).toEqual(["Grand Total", "ALL", "  AMORTIZED", "    1509000"])

    // The surviving row keeps the LEAF's identity -- the more specific member, so a future
    // row-level context action would act on the right one -- at the PARENT's depth, so the
    // branch gains no artificial indent.
    const survivor = rows[rows.length - 1]
    expect(survivor.originalIndex).toBe(5)
    expect(survivor.collapseKey).toBe(key("ALL", "AMORTIZED", "1509000", null, "1509000"))
    expect(survivor.depth).toBe(2)
    expect(survivor.hasChildren).toBe(false)
  })

  it("2. keeps both rows when the captions match but a measure value differs", () => {
    const axis = raggedAxis()
    // The leaf disagrees with its parent: not provably redundant, so nothing is hidden.
    const rows = buildCompactRows(axis, new Set(), cellsFor(axis.length, { 5: 999 }))

    expect(shape(rows)).toEqual(["Grand Total", "ALL", "  AMORTIZED", "    1509000", "      1509000"])
  })

  it("2b. keeps both rows when only the blank flag differs, even with an equal raw value", () => {
    const axis = raggedAxis()
    const cells = cellsFor(axis.length) as { raw: number; display: string; isBlank: boolean }[][][]
    cells[5][0][0] = { raw: 100, display: "100", isBlank: true }

    expect(buildCompactRows(axis, new Set(), cells)).toHaveLength(5)
  })

  it("3. never compresses a parent that has more than one child", () => {
    const axis = [
      m([null, null, null], 0),
      m(["ALL", null, null], 1),
      m(["ALL", "SAME", null], 2),
      m(["ALL", "SAME", "SAME"], 3),
      m(["ALL", "SAME", "OTHER"], 3),
    ]

    expect(shape(buildCompactRows(axis, new Set(), cellsFor(axis.length)))).toEqual([
      "Grand Total",
      "ALL",
      "  SAME",
      "    SAME",
      "    OTHER",
    ])
  })

  it("4. never compresses when the child has descendants of its own", () => {
    const axis = [
      m([null, null, null, null], 0),
      m(["ALL", null, null, null], 1),
      m(["ALL", "SAME", null, null], 2),
      m(["ALL", "SAME", "SAME", null], 3),
      m(["ALL", "SAME", "SAME", "DEEP"], 4),
    ]

    // "SAME" > "SAME" repeats, but the inner one is not terminal, so both stay.
    expect(shape(buildCompactRows(axis, new Set(), cellsFor(axis.length)))).toEqual([
      "Grand Total",
      "ALL",
      "  SAME",
      "    SAME",
      "      DEEP",
    ])
  })

  it("5. never compresses a real (Blank) member", () => {
    const axis = [
      m([null, null], 0),
      // A real blank member: blank caption, no descendants, its own data.
      m([null, null], 1, { isGrandTotal: false }),
      m([null, null], 2, { isGrandTotal: false }),
    ]

    const rows = buildCompactRows(axis, new Set(), cellsFor(axis.length))
    const blanks = rows.filter((r) => r.isBlankMember)
    expect(blanks).toHaveLength(1)
    expect(blanks[0].label).toBe(BLANK_MEMBER_LABEL)
  })

  it("6. hides the compressed row when a visible ancestor is collapsed, by semantic prefix", () => {
    const axis = raggedAxis()
    const cells = cellsFor(axis.length)

    expect(shape(buildCompactRows(axis, new Set([key("ALL", "AMORTIZED")]), cells))).toEqual([
      "Grand Total",
      "ALL",
      "  AMORTIZED",
    ])
    expect(shape(buildCompactRows(axis, new Set([key("ALL")]), cells))).toEqual(["Grand Total", "ALL"])

    // The ancestor still knows it has something to expand.
    const expanded = buildCompactRows(axis, new Set(), cells)
    expect(expanded.find((r) => r.label === "AMORTIZED")!.hasChildren).toBe(true)
  })

  it("compresses nothing when the caller supplies no cells, since redundancy cannot be proven", () => {
    const axis = raggedAxis()
    expect(buildCompactRows(axis, new Set())).toHaveLength(5)
  })

  it("compares captions normalized, so padding that differs only in case or spacing still compresses", () => {
    const axis = raggedAxis()
    axis[5] = m(["ALL", "AMORTIZED", "1509000", null, "  1509000  "], 5)

    expect(buildCompactRows(axis, new Set(), cellsFor(axis.length))).toHaveLength(4)
  })
})
