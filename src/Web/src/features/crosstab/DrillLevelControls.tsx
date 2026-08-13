// Level-wise expand/collapse for one axis, the spreadsheet-pivot "show detail level N"
// affordance: collapse everything to the top level, step one level in or out, or expand
// the whole axis. Complements (never replaces) CrosstabGrid's per-member +/- toggles --
// those drill one branch, these move the whole axis at once.
//
// Every action is expressed as ONE SetDrillCollapse command carrying the complete
// collapsed-key set for the requested level (state/analysisState.ts), so a level change is
// a single undo step no matter how many members it collapses.
//
// Renders nothing at all for an axis that cannot be collapsed (fewer than two fields).
// When the axis IS nested but subtotals are off, the controls render disabled with the
// reason stated in text, rather than silently omitting them: without subtotals SSAS
// returns no intermediate rollup members, so there is no parent row to collapse into.

import { useMemo } from "react"
import type { AxisMember } from "../../api/types"
import type { SortableAxis } from "../../state/analysisState"
import { collapseKeysForLevel, hasCollapsibleLevels, visibleLevel } from "./drillLevels"

export interface DrillLevelControlsProps {
  readonly axis: SortableAxis
  readonly members: readonly AxisMember[]
  readonly fieldCount: number
  readonly collapsedKeys: readonly string[]
  readonly onSetLevel: (axis: SortableAxis, keys: readonly string[]) => void
}

function axisLabel(axis: SortableAxis): string {
  return axis === "rows" ? "Rows" : "Columns"
}

export function DrillLevelControls(props: DrillLevelControlsProps) {
  const { axis, members, fieldCount, collapsedKeys, onSetLevel } = props

  const collapsedSet = useMemo(() => new Set(collapsedKeys), [collapsedKeys])
  const level = useMemo(
    () => visibleLevel(members, fieldCount, collapsedSet),
    [members, fieldCount, collapsedSet],
  )
  const collapsible = useMemo(
    () => hasCollapsibleLevels(members, fieldCount),
    [members, fieldCount],
  )

  if (fieldCount < 2) return null

  const goToLevel = (target: number) => {
    onSetLevel(axis, collapseKeysForLevel(members, fieldCount, target))
  }

  const label = axisLabel(axis)
  const atTop = level <= 1
  const atBottom = level >= fieldCount

  return (
    <div className="drill-levels" role="group" aria-label={`${label} levels`}>
      <span className="drill-levels__title">{label} levels</span>
      <button
        type="button"
        className="button--ghost drill-levels__button"
        disabled={!collapsible || atTop}
        aria-label={`Collapse all ${label.toLowerCase()} levels`}
        onClick={() => goToLevel(1)}
      >
        <span aria-hidden="true">⤒</span> Collapse all
      </button>
      <button
        type="button"
        className="button--ghost drill-levels__button"
        disabled={!collapsible || atTop}
        aria-label={`Show one level less on ${label.toLowerCase()}`}
        onClick={() => goToLevel(level - 1)}
      >
        <span aria-hidden="true">−</span> Level
      </button>
      <span className="drill-levels__status">
        {collapsible ? `Level ${level} of ${fieldCount}` : `${fieldCount} levels`}
      </span>
      <button
        type="button"
        className="button--ghost drill-levels__button"
        disabled={!collapsible || atBottom}
        aria-label={`Show one level more on ${label.toLowerCase()}`}
        onClick={() => goToLevel(level + 1)}
      >
        <span aria-hidden="true">+</span> Level
      </button>
      <button
        type="button"
        className="button--ghost drill-levels__button"
        disabled={!collapsible || atBottom}
        aria-label={`Expand all ${label.toLowerCase()} levels`}
        onClick={() => goToLevel(fieldCount)}
      >
        <span aria-hidden="true">⤓</span> Expand all
      </button>
      {!collapsible && (
        <span className="drill-levels__hint">Turn on subtotals to expand level by level.</span>
      )}
    </div>
  )
}
