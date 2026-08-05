import { render, screen } from "@testing-library/react"
import userEvent from "@testing-library/user-event"
import { axe } from "jest-axe"
import { describe, expect, it, vi } from "vitest"
import { ActionMenu } from "./ActionMenu"

function renderMenu(onSelectFirst = vi.fn(), onSelectSecond = vi.fn()) {
  render(
    <ActionMenu
      label="Actions for CalendarYear"
      items={[
        { key: "rows", label: "Add to Rows", onSelect: onSelectFirst },
        { key: "columns", label: "Add to Columns", onSelect: onSelectSecond },
      ]}
    />,
  )
  return { onSelectFirst, onSelectSecond }
}

describe("ActionMenu", () => {
  it("has no automated accessibility violations when open", async () => {
    const user = userEvent.setup()
    renderMenu()
    await user.click(screen.getByRole("button", { name: "Actions for CalendarYear" }))
    // Landmark-region coverage is verified at the AppShell integration level;
    // isolated component renders legitimately lack a surrounding landmark.
    const results = await axe(document.body, { rules: { region: { enabled: false } } })
    expect(results).toHaveNoViolations()
  })

  it("opens on click, activates an item on Enter, and closes", async () => {
    const user = userEvent.setup()
    const { onSelectSecond } = renderMenu()
    await user.click(screen.getByRole("button", { name: "Actions for CalendarYear" }))
    expect(screen.getByRole("menu")).toBeInTheDocument()

    await user.keyboard("{ArrowDown}")
    await user.keyboard("{Enter}")

    expect(onSelectSecond).toHaveBeenCalledOnce()
    expect(screen.queryByRole("menu")).not.toBeInTheDocument()
  })

  it("closes on Escape and returns focus to the trigger", async () => {
    const user = userEvent.setup()
    renderMenu()
    const trigger = screen.getByRole("button", { name: "Actions for CalendarYear" })
    await user.click(trigger)
    await user.keyboard("{Escape}")

    expect(screen.queryByRole("menu")).not.toBeInTheDocument()
    expect(trigger).toHaveFocus()
  })
})
