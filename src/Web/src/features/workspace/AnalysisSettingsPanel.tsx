// Analysis settings: totals/subtotals, blank/zero suppression, sort (any axis by any
// field or measure), overall Top/Bottom N, and swap axes. Contract: docs/ux/
// INTERACTIONS.md "Settings" (suppression, visible items, totals/subtotals) and "Crosstab"
// ("Sorting, overall Top/Bottom N, ... swap axes, totals, blank/zero suppression ... are
// reversible commands"), docs/architecture/ANALYSIS_STATE.md commands
// (ChangeSort/ClearSort/SetTopBottom/ClearTopBottom/ToggleTotals/ToggleSuppression/
// SwapAxes). Fills the workspace previously-placeholder Properties pane region
// (docs/ux/WORKSPACE.md), per docs/STATE.md "Properties pane placeholder ... arrive in a
// later phase."
//
// A quick single-field label sort is also available directly from a Rows/Columns chip
// action menu (AxisShelves.tsx); this panel is the one place that can sort either axis by
// any measure (not just fields already visible as a chip own label) and the only place
// Top/Bottom N and totals/suppression/swap live, matching docs/ux/INTERACTIONS.md
// "Settings" grouping them together.

import { useId, useState } from "react"
import type { AnalysisCommand, AnalysisDefinition, SortableAxis } from "../../state/analysisState"
import type { ExplorerLeaf } from "../../state/metadataIndex"

export interface AnalysisSettingsPanelProps {
  readonly definition: AnalysisDefinition
  readonly describe: (objectId: string) => ExplorerLeaf | undefined
  readonly dispatchCommand: (command: AnalysisCommand) => void
}

function captionFor(describe: (objectId: string) => ExplorerLeaf | undefined, objectId: string): string {
  return describe(objectId)?.caption ?? objectId
}

function axisLabel(axis: SortableAxis): string {
  return axis === "rows" ? "Rows" : "Columns"
}

export function AnalysisSettingsPanel(props: AnalysisSettingsPanelProps) {
  const { definition, describe, dispatchCommand } = props
  const idPrefix = useId()

  const sortableFieldsFor = (axis: SortableAxis) => (axis === "rows" ? definition.rows : definition.columns)

  const [sortAxis, setSortAxis] = useState<SortableAxis>("rows")
  const [sortBy, setSortBy] = useState<string>("")
  const [sortDirection, setSortDirection] = useState<"asc" | "desc">("asc")

  const [topBottomAxis, setTopBottomAxis] = useState<SortableAxis>("rows")
  const [topBottomBy, setTopBottomBy] = useState<string>("")
  const [topBottomDirection, setTopBottomDirection] = useState<"top" | "bottom">("top")
  const [topBottomCount, setTopBottomCount] = useState<number>(10)

  const sortByOptions = [
    ...sortableFieldsFor(sortAxis).map((f) => ({ objectId: f.objectId, label: captionFor(describe, f.objectId) })),
    ...definition.measures.map((m) => ({ objectId: m.objectId, label: captionFor(describe, m.objectId) + " (measure)" })),
  ]

  const handleApplySort = (event: React.FormEvent) => {
    event.preventDefault()
    if (!sortBy) return
    dispatchCommand({ type: "ChangeSort", target: sortAxis, by: sortBy, direction: sortDirection })
  }

  const handleApplyTopBottom = (event: React.FormEvent) => {
    event.preventDefault()
    if (!topBottomBy || !Number.isFinite(topBottomCount) || topBottomCount < 1) return
    dispatchCommand({
      type: "SetTopBottom",
      target: topBottomAxis,
      by: topBottomBy,
      direction: topBottomDirection,
      count: Math.floor(topBottomCount),
    })
  }

  return (
    <div className="analysis-settings">
      <section aria-labelledby={idPrefix + "-totals-heading"}>
        <h3 id={idPrefix + "-totals-heading"}>Totals</h3>
        <label>
          <input
            type="checkbox"
            checked={definition.totals.rows}
            onChange={() => dispatchCommand({ type: "ToggleTotals", field: "rows" })}
          />
          Row totals
        </label>
        <label>
          <input
            type="checkbox"
            checked={definition.totals.columns}
            onChange={() => dispatchCommand({ type: "ToggleTotals", field: "columns" })}
          />
          Column totals
        </label>
        <label>
          <input
            type="checkbox"
            checked={definition.totals.subtotals}
            onChange={() => dispatchCommand({ type: "ToggleTotals", field: "subtotals" })}
          />
          Show subtotals
        </label>
      </section>

      <section aria-labelledby={idPrefix + "-suppression-heading"}>
        <h3 id={idPrefix + "-suppression-heading"}>Suppression</h3>
        <label title="Hides a row whose value is missing (no data at all) across every visible measure.">
          <input
            type="checkbox"
            checked={definition.suppression.blankRows}
            onChange={() => dispatchCommand({ type: "ToggleSuppression", field: "blankRows" })}
          />
          Suppress blank rows
        </label>
        <label title="Hides a column whose value is missing (no data at all) across every visible measure.">
          <input
            type="checkbox"
            checked={definition.suppression.blankColumns}
            onChange={() => dispatchCommand({ type: "ToggleSuppression", field: "blankColumns" })}
          />
          Suppress blank columns
        </label>
        <label title="Hides a row that is blank or exactly 0 across every visible measure, with at least one measure genuinely 0 (not just blank).">
          <input
            type="checkbox"
            checked={definition.suppression.zeroRows}
            onChange={() => dispatchCommand({ type: "ToggleSuppression", field: "zeroRows" })}
          />
          Suppress zero rows
        </label>
        <label title="Hides a column that is blank or exactly 0 across every visible measure, with at least one measure genuinely 0 (not just blank).">
          <input
            type="checkbox"
            checked={definition.suppression.zeroColumns}
            onChange={() => dispatchCommand({ type: "ToggleSuppression", field: "zeroColumns" })}
          />
          Suppress zero columns
        </label>
      </section>

      <section aria-labelledby={idPrefix + "-sort-heading"}>
        <h3 id={idPrefix + "-sort-heading"}>Sort</h3>
        <ul className="analysis-settings__active-list">
          {definition.sorts.length === 0 && <li>No active sort.</li>}
          {definition.sorts.map((sort) => (
            <li key={sort.target}>
              {axisLabel(sort.target)} sorted by {captionFor(describe, sort.by)} ({sort.direction === "asc" ? "ascending" : "descending"})
              <button type="button" onClick={() => dispatchCommand({ type: "ClearSort", target: sort.target })}>
                Clear
              </button>
            </li>
          ))}
        </ul>
        <form onSubmit={handleApplySort}>
          <label htmlFor={idPrefix + "-sort-axis"}>Axis</label>
          <select
            id={idPrefix + "-sort-axis"}
            value={sortAxis}
            onChange={(event) => {
              setSortAxis(event.target.value as SortableAxis)
              setSortBy("")
            }}
          >
            <option value="rows">Rows</option>
            <option value="columns">Columns</option>
          </select>

          <label htmlFor={idPrefix + "-sort-by"}>By</label>
          <select id={idPrefix + "-sort-by"} value={sortBy} onChange={(event) => setSortBy(event.target.value)}>
            <option value="">Choose a field or measure</option>
            {sortByOptions.map((option) => (
              <option key={option.objectId} value={option.objectId}>
                {option.label}
              </option>
            ))}
          </select>

          <label htmlFor={idPrefix + "-sort-direction"}>Direction</label>
          <select
            id={idPrefix + "-sort-direction"}
            value={sortDirection}
            onChange={(event) => setSortDirection(event.target.value as "asc" | "desc")}
          >
            <option value="asc">Ascending</option>
            <option value="desc">Descending</option>
          </select>

          <button type="submit" disabled={!sortBy}>
            Apply sort
          </button>
        </form>
      </section>

      <section aria-labelledby={idPrefix + "-topbottom-heading"}>
        <h3 id={idPrefix + "-topbottom-heading"}>Top/Bottom N</h3>
        {definition.topBottom ? (
          <p>
            {definition.topBottom.direction === "top" ? "Top" : "Bottom"} {definition.topBottom.count} {axisLabel(definition.topBottom.target)} by{" "}
            {captionFor(describe, definition.topBottom.by)}
            <button type="button" onClick={() => dispatchCommand({ type: "ClearTopBottom" })}>
              Clear
            </button>
          </p>
        ) : (
          <p>No active Top/Bottom N.</p>
        )}
        <form onSubmit={handleApplyTopBottom}>
          <label htmlFor={idPrefix + "-topbottom-axis"}>Axis</label>
          <select
            id={idPrefix + "-topbottom-axis"}
            value={topBottomAxis}
            onChange={(event) => setTopBottomAxis(event.target.value as SortableAxis)}
          >
            <option value="rows">Rows</option>
            <option value="columns">Columns</option>
          </select>

          <label htmlFor={idPrefix + "-topbottom-by"}>By measure</label>
          <select id={idPrefix + "-topbottom-by"} value={topBottomBy} onChange={(event) => setTopBottomBy(event.target.value)}>
            <option value="">Choose a measure</option>
            {definition.measures.map((measure) => (
              <option key={measure.objectId} value={measure.objectId}>
                {captionFor(describe, measure.objectId)}
              </option>
            ))}
          </select>

          <label htmlFor={idPrefix + "-topbottom-direction"}>Direction</label>
          <select
            id={idPrefix + "-topbottom-direction"}
            value={topBottomDirection}
            onChange={(event) => setTopBottomDirection(event.target.value as "top" | "bottom")}
          >
            <option value="top">Top</option>
            <option value="bottom">Bottom</option>
          </select>

          <label htmlFor={idPrefix + "-topbottom-count"}>Count</label>
          <input
            id={idPrefix + "-topbottom-count"}
            type="number"
            min={1}
            max={1000}
            value={topBottomCount}
            onChange={(event) => setTopBottomCount(Number(event.target.value))}
          />

          <button type="submit" disabled={!topBottomBy}>
            Apply Top/Bottom N
          </button>
        </form>
      </section>

      <section aria-labelledby={idPrefix + "-swap-heading"}>
        <h3 id={idPrefix + "-swap-heading"}>Layout</h3>
        <button type="button" onClick={() => dispatchCommand({ type: "SwapAxes" })}>
          Swap Rows and Columns
        </button>
      </section>
    </div>
  )
}
