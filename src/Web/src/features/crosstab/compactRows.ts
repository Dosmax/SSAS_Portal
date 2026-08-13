// Builds the visual tree that Compact row layout renders, from the flat axis SSAS returns.
//
// Three facts about the real server drive every decision here; all three were measured
// against a live SSAS Tabular instance (Account OCG Hierarchy, 6 levels, 2,242 members):
//
// 1. THE AXIS IS NOT ORDERED. `SUMMARIZECOLUMNS` + `ROLLUPADDISSUBTOTAL` without an
//    explicit ORDER BY returns rollup and detail rows interleaved arbitrarily -- observed
//    depths in arrival order: 6 4 0 2 3 1 5 1 2 4 5 3 6 ... A tree cannot be rendered by
//    walking that array, so this module arranges members into a real depth-first pre-order.
//    Sibling order is preserved as first-seen, so a server-side ORDER BY (an explicit user
//    sort) still governs the order WITHIN each parent -- the arrangement only groups.
//
// 2. RAGGED HIERARCHIES ARE PADDED WITH BLANK LEVELS. An account that really sits at L3
//    still comes back with six levels, the unused ones blank, and the leaf level repeating
//    the L3 caption: ALL ACCOUNTS / AMORTIZED REVENUE / 1509000: ... / <blank> / <blank> /
//    1509000: ... Rendering one visual row per physical level therefore produced empty rows
//    that repeated their parent's subtotal. Those padding levels are structural, not
//    members a user chose, so the visual tree omits them and promotes their descendants to
//    the nearest named ancestor. Nothing about the query, the totals, or the member keys
//    changes -- only which rows are drawn and how deep they sit.
//
// 3. A BLANK MEMBER CAN BE REAL. One member came back blank at every level and carried its
//    own data. That is a genuine SSAS unknown/blank member, not padding, and it must stay
//    visible -- it gets an explicit "(Blank)" caption instead of an empty-looking row.
//
// The discriminator between 2 and 3 is descendants, not captions: a blank node that has
// descendants in the axis is a structural level to compress; a blank node with none is a
// real leaf member to label. Distinct semantic members are never merged or deduplicated --
// every promoted descendant keeps its own full path, key, and collapse behavior.

import type { AxisMember, CellValue } from "../../api/types"
import { joinValuePrefix, subtotalBoundary } from "./drillLevels"

// Caption shown for a real (non-structural) member whose own label is blank. Kept here as
// the single definition so the renderer and its tests cannot drift apart.
export const BLANK_MEMBER_LABEL = "(Blank)"

export interface CompactRow {
  // Index into the ORIGINAL result.rowAxis / result.cells arrays. Arranging rows for
  // display never re-indexes the data: every cell is still read by this index.
  readonly originalIndex: number
  readonly label: string
  // Visible nesting depth, 0-based, counted over the rows actually drawn -- never the
  // physical level index, which a ragged hierarchy inflates with padding.
  readonly depth: number
  // The member's own semantic collapse key (joined raw `values` prefix), unchanged by any
  // visual compression, so expansion state stays keyed to member keys and not captions.
  readonly collapseKey: string
  readonly hasChildren: boolean
  // True when this is a real member whose caption is blank (rendered as BLANK_MEMBER_LABEL),
  // as opposed to a structural padding level, which is not rendered at all.
  readonly isBlankMember: boolean
}

function isBlankLabel(value: string | null | undefined): boolean {
  return value === null || value === undefined || value.trim().length === 0
}

function keyOf(member: AxisMember, boundary: number): string {
  return joinValuePrefix(member.values.slice(0, boundary))
}

// The member's own added caption: the one level it contributes beyond its parent.
function ownLabel(member: AxisMember, boundary: number): string | null {
  if (boundary === 0) return member.isGrandTotal ? "Grand Total" : "Total"
  return member.displayValues[boundary - 1] ?? null
}

// Caption comparison for the redundant-leaf check only. Trimmed and case-folded, because
// the padding a ragged model emits can differ from its parent by nothing but whitespace or
// casing. Never used as a key or an identity: two members with equal normalized captions
// stay two members.
function normalizeLabel(label: string | null): string {
  return (label ?? "").trim().toLocaleLowerCase()
}

// True when two rows display the same thing in every measure cell, across every column.
// Compares the raw value AND the blank flag rather than the formatted string: two different
// numbers can format identically, and "compress only when provably redundant" has to mean
// the underlying values, not their rendering.
function sameDisplayedMeasures(
  cells: readonly (readonly (readonly CellValue[])[])[],
  a: number,
  b: number,
): boolean {
  const rowA = cells[a]
  const rowB = cells[b]
  if (!rowA || !rowB || rowA.length !== rowB.length) return false
  for (let column = 0; column < rowA.length; column += 1) {
    const columnA = rowA[column]
    const columnB = rowB[column]
    if (!columnA || !columnB || columnA.length !== columnB.length) return false
    for (let measure = 0; measure < columnA.length; measure += 1) {
      if (!Object.is(columnA[measure].raw, columnB[measure].raw)) return false
      if (columnA[measure].isBlank !== columnB[measure].isBlank) return false
    }
  }
  return true
}

/**
 * Arranges the row axis into the ordered, blank-compressed tree Compact layout draws.
 *
 * `collapsedKeys` hides descendants exactly as the per-member drill already does, by value
 * prefix -- which means a collapsed VISIBLE parent also hides descendants reached through
 * skipped structural levels, because those levels are still part of the semantic prefix.
 */
export function buildCompactRows(
  axis: readonly AxisMember[],
  collapsedKeys: ReadonlySet<string>,
  // The result's own cells, indexed [row][column][measure]. Only needed to prove that a
  // parent/leaf pair really is redundant before drawing it as one row; omit it and no
  // compression happens, which is the safe direction.
  cells?: readonly (readonly (readonly CellValue[])[])[],
): readonly CompactRow[] {
  const n = axis.length
  if (n === 0) return []

  const boundaries = new Array<number>(n)
  const keys = new Array<string>(n)
  // Every prefix any member sits under. A member is a parent exactly when its own key
  // appears here. Derived by prefix rather than by "the next row is deeper", precisely
  // because arrival order carries no structure (fact 1 above).
  const parentKeys = new Set<string>()

  for (let i = 0; i < n; i += 1) {
    const boundary = subtotalBoundary(axis[i])
    boundaries[i] = boundary
    keys[i] = keyOf(axis[i], boundary)
    for (let len = 1; len < boundary; len += 1) {
      parentKeys.add(joinValuePrefix(axis[i].values.slice(0, len)))
    }
  }

  // Fastest lookup from a prefix key back to the member that owns it, so a node can find
  // its nearest VISIBLE ancestor without scanning. A duplicate key would mean two members
  // with the same path, which the server does not produce; first wins, deterministically.
  const indexByKey = new Map<string, number>()
  for (let i = 0; i < n; i += 1) {
    if (!indexByKey.has(keys[i])) indexByKey.set(keys[i], i)
  }

  // A structural padding level: blank caption AND has descendants. A blank node WITHOUT
  // descendants is a real member (fact 3) and stays.
  const isStructural = new Array<boolean>(n)
  for (let i = 0; i < n; i += 1) {
    isStructural[i] = boundaries[i] >= 1 && isBlankLabel(ownLabel(axis[i], boundaries[i])) && parentKeys.has(keys[i])
  }

  // Group each visible node under its nearest visible ancestor, keeping first-seen order
  // among siblings so an explicit server-side sort still decides sibling order.
  const childrenOf = new Map<string, number[]>()
  const roots: number[] = []
  const grandTotals: number[] = []

  for (let i = 0; i < n; i += 1) {
    if (isStructural[i]) continue
    const boundary = boundaries[i]
    if (boundary === 0) {
      grandTotals.push(i)
      continue
    }
    let parentIndex = -1
    for (let len = boundary - 1; len >= 1; len -= 1) {
      const candidate = indexByKey.get(joinValuePrefix(axis[i].values.slice(0, len)))
      if (candidate !== undefined && !isStructural[candidate]) {
        parentIndex = candidate
        break
      }
    }
    if (parentIndex === -1) {
      roots.push(i)
    } else {
      const bucket = childrenOf.get(keys[parentIndex])
      if (bucket) bucket.push(i)
      else childrenOf.set(keys[parentIndex], [i])
    }
  }

  // VISUAL COMPRESSION OF A REDUNDANT RAGGED LEAF -- explicitly NOT semantic deduplication.
  //
  // A ragged model can end a branch with a leaf that repeats its parent's caption and its
  // parent's values exactly (measured: "... / 1509000: DefCap Amort MOH Other / <blank> /
  // 1509000: DefCap Amort MOH Other"), which draws the same caption twice, nested, for what
  // the user reads as one thing. Where that is provably redundant, the pair is drawn as ONE
  // row: the LEAF, at the parent's depth.
  //
  // Nothing is merged, deduplicated, or dropped from the model. Both members still exist,
  // keep their own keys and paths, and are still reachable by prefix; the surviving row
  // carries the LEAF's identity because the leaf is the more specific member -- so any
  // future row-level context action acts on the right one. Tabular layout and exports are
  // untouched, and no DAX, total, subtotal, or payload changes to achieve this.
  //
  // The conditions are deliberately narrow, and every one of them must hold:
  //   - the parent has exactly ONE visible child (after structural levels are removed);
  //   - that child is terminal -- it has no visible descendants of its own;
  //   - both captions are equal once normalized (trimmed, case-folded);
  //   - every displayed measure value is equivalent, cell for cell;
  //   - neither is a real "(Blank)" member.
  // Anything else renders both rows, unchanged.
  const compressedInto = new Map<number, number>()
  if (cells) {
    for (let parent = 0; parent < n; parent += 1) {
      if (isStructural[parent]) continue
      const children = childrenOf.get(keys[parent])
      if (!children || children.length !== 1) continue
      const child = children[0]
      if ((childrenOf.get(keys[child])?.length ?? 0) > 0) continue

      const parentBoundary = boundaries[parent]
      const childBoundary = boundaries[child]
      if (parentBoundary < 1 || childBoundary < 1) continue

      const parentLabel = ownLabel(axis[parent], parentBoundary)
      const childLabel = ownLabel(axis[child], childBoundary)
      if (isBlankLabel(parentLabel) || isBlankLabel(childLabel)) continue
      if (normalizeLabel(parentLabel) !== normalizeLabel(childLabel)) continue

      if (!sameDisplayedMeasures(cells, parent, child)) continue

      compressedInto.set(parent, child)
    }
  }

  // Depth-first emission. Iterative rather than recursive: a deep hierarchy over tens of
  // thousands of members must not risk the call stack.
  const rows: CompactRow[] = []

  const push = (index: number, depth: number) => {
    const boundary = boundaries[index]
    const own = ownLabel(axis[index], boundary)
    const blank = boundary >= 1 && isBlankLabel(own)
    rows.push({
      originalIndex: index,
      label: blank ? BLANK_MEMBER_LABEL : (own ?? ""),
      depth,
      collapseKey: keys[index],
      hasChildren: (childrenOf.get(keys[index])?.length ?? 0) > 0,
      isBlankMember: blank,
    })
  }

  // Grand totals sit at the top at depth 0: they belong to no branch, and a total that
  // scrolled away with its branch would read as just another row.
  for (const index of grandTotals) push(index, 0)

  const stack: { readonly index: number; readonly depth: number }[] = []
  for (let i = roots.length - 1; i >= 0; i -= 1) stack.push({ index: roots[i], depth: 0 })

  while (stack.length > 0) {
    const { index, depth } = stack.pop()!

    // A redundant parent/leaf pair draws as the LEAF, at the PARENT's depth -- so the
    // branch gains no artificial indent level for a row the user never sees as separate.
    const promoted = compressedInto.get(index)
    if (promoted !== undefined) {
      // Always emitted: collapsing a node hides its DESCENDANTS, never the node itself, and
      // this single row is the pair. Collapsing the visible ancestor still hides it, because
      // the walk never reaches here in that case -- the row's own key is still the leaf's
      // full semantic prefix, so prefix-based hiding stays correct either way.
      push(promoted, depth)
      continue
    }

    push(index, depth)
    // A collapsed node keeps its own row and drops its whole subtree -- including anything
    // reached through the structural levels compressed out of the view.
    if (collapsedKeys.has(keys[index])) continue
    const children = childrenOf.get(keys[index])
    if (!children) continue
    for (let c = children.length - 1; c >= 0; c -= 1) stack.push({ index: children[c], depth: depth + 1 })
  }

  return rows
}
