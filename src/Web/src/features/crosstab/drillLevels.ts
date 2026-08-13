// Level-wise expand/collapse over the crosstab's multi-field axis nesting -- the
// "show detail level N" behavior of a spreadsheet pivot table, expressed over the drill
// state CrosstabGrid already renders per member (docs/architecture/ANALYSIS_STATE.md
// "DrillDown/DrillUp").
//
// Everything here is pure and derived from the CURRENT result plus the current collapsed
// key set. Nothing in this module changes the compiled DAX: SSAS has already returned
// every subtotal row (ROLLUPADDISSUBTOTAL) by the time these run, so collapsing is a
// rendering decision over an already-authorized result. That also means it does NOT make
// the query cheaper -- a deep hierarchy costs the same to fetch whether or not it lands
// collapsed.
//
// Requires subtotals: a collapsed parent is REPRESENTED by its own subtotal row, so with
// totals.subtotals off an axis has only full-detail members and there is nothing to
// collapse to. Callers must check hasCollapsibleLevels before offering the controls,
// rather than silently rendering buttons that cannot do anything.

import type { AxisMember } from "../../api/types"

// U+0001, written as a call rather than a string literal so the non-printable character
// never has to survive a copy/paste or an editor's whitespace normalization. Non-printable
// so a joined values prefix can never collide with a real member caption that happens to
// contain the separator character. This module is the single definition; CrosstabGrid
// imports it rather than repeating the constant.
export const DRILL_KEY_SEPARATOR = String.fromCharCode(1)

// Count of a member's own leading not-rolled-up fields: for a full detail member this
// equals its field count; for a subtotal it is the index of the first rolled-up field;
// for the grand total it is 0. Derived from member.rolledUpFields (explicit per-field
// server signal), NOT from value nullness -- a genuinely-null detail-level value must not
// be mistaken for a subtotal-rollup boundary.
export function subtotalBoundary(member: AxisMember): number {
  const idx = member.rolledUpFields.findIndex((rolledUp) => rolledUp)
  return idx === -1 ? member.values.length : idx
}

// A null member value is a REAL key ("the blank/unknown member"), and it must not encode
// to the same string as "no value at all". Joining raw values made `[null]` collapse to
// "", which is byte-for-byte the grand total's own empty key -- so a model with a genuine
// blank member (measured on the real server: accounts with no OCG mapping) produced two
// different members sharing one collapse key. Encoding null as its own sentinel keeps them
// distinct. U+0000, like the separator, cannot occur inside a real caption or key.
const NULL_VALUE_SENTINEL = String.fromCharCode(0)

function encodeValue(value: string | null | undefined): string {
  return value === null || value === undefined ? NULL_VALUE_SENTINEL : String(value)
}

// The joined key for an arbitrary values prefix. The single definition of the encoding,
// shared by collapse keys, prefix/descendant tests, and the compact tree builder -- if
// these ever disagreed, a collapsed parent would stop matching its own descendants.
export function joinValuePrefix(values: readonly (string | null)[]): string {
  return values.map(encodeValue).join(DRILL_KEY_SEPARATOR)
}

export function collapseKeyFor(member: AxisMember): string {
  return joinValuePrefix(member.values.slice(0, subtotalBoundary(member)))
}

export function isHiddenByCollapse(member: AxisMember, collapsedKeys: ReadonlySet<string>): boolean {
  if (collapsedKeys.size === 0) return false
  const boundary = subtotalBoundary(member)
  for (let len = 1; len < boundary; len += 1) {
    const prefix = member.values.slice(0, len)
    if (collapsedKeys.has(joinValuePrefix(prefix))) return true
  }
  return false
}

// True when this axis actually carries intermediate rollup members, i.e. subtotals are on
// AND the axis nests more than one field. Only then can a level be collapsed to something
// the user can still see and re-expand.
export function hasCollapsibleLevels(members: readonly AxisMember[], fieldCount: number): boolean {
  if (fieldCount < 2) return false
  return members.some((member) => {
    const boundary = subtotalBoundary(member)
    return boundary > 0 && boundary < fieldCount
  })
}

// The collapsed-key set that shows exactly `level` nesting levels: collapse every member
// whose own boundary is that level, which hides everything deeper beneath it. `level` at
// or beyond fieldCount means "fully expanded" (no collapsed keys).
export function collapseKeysForLevel(
  members: readonly AxisMember[],
  fieldCount: number,
  level: number,
): readonly string[] {
  if (level >= fieldCount) return []
  const target = Math.max(1, level)
  const keys = new Set<string>()
  for (const member of members) {
    if (subtotalBoundary(member) === target) keys.add(collapseKeyFor(member))
  }
  return [...keys]
}

// How many nesting levels are currently visible: the deepest boundary among members that
// are not hidden by the current collapse set. Always at least 1 so the controls have a
// well-defined floor even for a result that is nothing but a grand total.
export function visibleLevel(
  members: readonly AxisMember[],
  fieldCount: number,
  collapsedKeys: ReadonlySet<string>,
): number {
  if (collapsedKeys.size === 0) return fieldCount
  let deepest = 1
  for (const member of members) {
    if (isHiddenByCollapse(member, collapsedKeys)) continue
    const boundary = subtotalBoundary(member)
    if (boundary > deepest) deepest = boundary
  }
  return Math.min(deepest, fieldCount)
}

// Members whose own key sits strictly beneath `ancestor`'s own key: same leading values
// prefix (up to the ancestor's own boundary), and a deeper boundary. Powers the context
// menu's per-member "Expand/Collapse entire branch" and "Expand one level below" actions,
// which act on ONE member's own subtree, unlike collapseKeysForLevel (a whole axis level)
// or DrillDown/DrillUp (one member's own key only). Compares by VALUES, not by string
// key-prefix, for the same reason isHiddenByCollapse does: a member's own encoded key can
// legitimately be a value-content prefix of an unrelated sibling's key without actually
// being its ancestor.
export function branchDescendants(
  members: readonly AxisMember[],
  ancestor: AxisMember,
): readonly AxisMember[] {
  const ancestorBoundary = subtotalBoundary(ancestor)
  if (ancestorBoundary === 0) return [] // The grand total has no "branch" of its own.
  const ancestorPrefix = ancestor.values.slice(0, ancestorBoundary)
  return members.filter((candidate) => {
    const boundary = subtotalBoundary(candidate)
    if (boundary <= ancestorBoundary) return false
    for (let i = 0; i < ancestorBoundary; i += 1) {
      if (candidate.values[i] !== ancestorPrefix[i]) return false
    }
    return true
  })
}

// Direct children only: descendants whose own boundary is exactly one deeper than the
// ancestor's. Powers "Expand one level below this member".
export function directChildren(
  members: readonly AxisMember[],
  ancestor: AxisMember,
): readonly AxisMember[] {
  const ancestorBoundary = subtotalBoundary(ancestor)
  return branchDescendants(members, ancestor).filter(
    (candidate) => subtotalBoundary(candidate) === ancestorBoundary + 1,
  )
}
