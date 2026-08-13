import { render, screen } from "@testing-library/react"
import userEvent from "@testing-library/user-event"
import { describe, expect, it, vi } from "vitest"
import { DrillLevelControls } from "./DrillLevelControls"
import { collapseKeysForLevel } from "./drillLevels"
import type { AxisMember } from "../../api/types"

function member(values: (string | null)[]): AxisMember {
  return {
    values,
    displayValues: values,
    isSubtotal: values.some((v) => v === null),
    isGrandTotal: values.every((v) => v === null),
    rolledUpFields: values.map((v) => v === null),
  }
}

// Country > State > City with subtotals on, as SSAS returns it.
const NESTED_AXIS: readonly AxisMember[] = [
  member([null, null, null]),
  member(["Canada", null, null]),
  member(["Canada", "BC", null]),
  member(["Canada", "BC", "Vancouver"]),
  member(["USA", null, null]),
  member(["USA", "WA", null]),
  member(["USA", "WA", "Seattle"]),
]

// The same axis with subtotals off: only full-detail members, no rollups to collapse into.
const FLAT_AXIS: readonly AxisMember[] = [
  member(["Canada", "BC", "Vancouver"]),
  member(["USA", "WA", "Seattle"]),
]

function renderControls(props?: Partial<React.ComponentProps<typeof DrillLevelControls>>) {
  const onSetLevel = vi.fn()
  render(
    <DrillLevelControls
      axis="rows"
      members={NESTED_AXIS}
      fieldCount={3}
      collapsedKeys={[]}
      onSetLevel={onSetLevel}
      {...props}
    />,
  )
  return { onSetLevel, user: userEvent.setup() }
}

describe("DrillLevelControls", () => {
  it("renders nothing for an axis that does not nest", () => {
    const { container } = render(
      <DrillLevelControls axis="rows" members={[member(["Canada"])]} fieldCount={1} collapsedKeys={[]} onSetLevel={vi.fn()} />,
    )
    expect(container).toBeEmptyDOMElement()
  })

  it("reports the current level out of the total", () => {
    renderControls()
    expect(screen.getByText("Level 3 of 3")).toBeInTheDocument()
  })

  it("collapses the whole axis to its top level", async () => {
    const { onSetLevel, user } = renderControls()

    await user.click(screen.getByRole("button", { name: "Collapse all rows levels" }))

    expect(onSetLevel).toHaveBeenCalledWith("rows", collapseKeysForLevel(NESTED_AXIS, 3, 1))
    expect(onSetLevel.mock.calls[0][1].slice().sort()).toEqual(["Canada", "USA"])
  })

  it("steps out one level at a time from the current level", async () => {
    const { onSetLevel, user } = renderControls()

    await user.click(screen.getByRole("button", { name: "Show one level less on rows" }))

    expect(onSetLevel).toHaveBeenCalledWith("rows", collapseKeysForLevel(NESTED_AXIS, 3, 2))
  })

  it("steps back in one level at a time from a collapsed state", async () => {
    const { onSetLevel, user } = renderControls({ collapsedKeys: collapseKeysForLevel(NESTED_AXIS, 3, 1) })

    expect(screen.getByText("Level 1 of 3")).toBeInTheDocument()
    await user.click(screen.getByRole("button", { name: "Show one level more on rows" }))

    expect(onSetLevel).toHaveBeenCalledWith("rows", collapseKeysForLevel(NESTED_AXIS, 3, 2))
  })

  it("expands everything with an empty key set", async () => {
    const { onSetLevel, user } = renderControls({ collapsedKeys: collapseKeysForLevel(NESTED_AXIS, 3, 1) })

    await user.click(screen.getByRole("button", { name: "Expand all rows levels" }))

    expect(onSetLevel).toHaveBeenCalledWith("rows", [])
  })

  it("disables the step-in controls at full depth and the step-out controls at the top", () => {
    const { unmount } = render(
      <DrillLevelControls axis="rows" members={NESTED_AXIS} fieldCount={3} collapsedKeys={[]} onSetLevel={vi.fn()} />,
    )
    expect(screen.getByRole("button", { name: "Expand all rows levels" })).toBeDisabled()
    expect(screen.getByRole("button", { name: "Collapse all rows levels" })).toBeEnabled()
    unmount()

    render(
      <DrillLevelControls
        axis="rows"
        members={NESTED_AXIS}
        fieldCount={3}
        collapsedKeys={collapseKeysForLevel(NESTED_AXIS, 3, 1)}
        onSetLevel={vi.fn()}
      />,
    )
    expect(screen.getByRole("button", { name: "Collapse all rows levels" })).toBeDisabled()
    expect(screen.getByRole("button", { name: "Expand all rows levels" })).toBeEnabled()
  })

  // Without subtotals SSAS returns no intermediate rollup members, so there is no parent
  // row to collapse into. Stating that beats rendering buttons that quietly do nothing.
  it("disables itself and says why when the axis has no subtotals to collapse into", () => {
    render(
      <DrillLevelControls axis="columns" members={FLAT_AXIS} fieldCount={3} collapsedKeys={[]} onSetLevel={vi.fn()} />,
    )

    expect(screen.getByRole("button", { name: "Collapse all columns levels" })).toBeDisabled()
    expect(screen.getByRole("button", { name: "Expand all columns levels" })).toBeDisabled()
    expect(screen.getByText("Turn on subtotals to expand level by level.")).toBeInTheDocument()
  })

  it("groups its controls under the axis name for assistive tech", () => {
    renderControls({ axis: "columns", members: NESTED_AXIS })
    expect(screen.getByRole("group", { name: "Columns levels" })).toBeInTheDocument()
  })
})
