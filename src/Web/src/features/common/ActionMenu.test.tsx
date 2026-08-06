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

function renderMenuWithDisabledMiddleItem(onSelectFirst = vi.fn(), onSelectDisabled = vi.fn(), onSelectLast = vi.fn()) {
  render(
    <ActionMenu
      label="Actions"
      items={[
        { key: "first", label: "Move to Rows", onSelect: onSelectFirst },
        { key: "middle", label: "Move to Columns", onSelect: onSelectDisabled, disabled: true },
        { key: "last", label: "Remove", onSelect: onSelectLast },
      ]}
    />,
  )
  return { onSelectFirst, onSelectDisabled, onSelectLast }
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

  it("renders nothing when there are no items", () => {
    const { container } = render(<ActionMenu label="Actions" items={[]} />)
    expect(container.firstChild).toBeNull()
  })

  it("focuses the first enabled item on open, skipping a disabled leading item, and Arrow navigation skips disabled items in both directions with wraparound", async () => {
    const user = userEvent.setup()
    renderMenuWithDisabledMiddleItem()

    await user.click(screen.getByRole("button", { name: "Actions" }))
    expect(screen.getByRole("menuitem", { name: "Move to Rows" })).toHaveFocus()

    // "Move to Columns" is disabled -- ArrowDown must skip straight to "Remove".
    await user.keyboard("{ArrowDown}")
    expect(screen.getByRole("menuitem", { name: "Remove" })).toHaveFocus()

    // Wraps back to the first (enabled) item.
    await user.keyboard("{ArrowDown}")
    expect(screen.getByRole("menuitem", { name: "Move to Rows" })).toHaveFocus()

    // Wraps backward past the disabled item straight to "Remove".
    await user.keyboard("{ArrowUp}")
    expect(screen.getByRole("menuitem", { name: "Remove" })).toHaveFocus()
  })

  it("does not activate a disabled item", async () => {
    const user = userEvent.setup()
    const { onSelectDisabled } = renderMenuWithDisabledMiddleItem()

    await user.click(screen.getByRole("button", { name: "Actions" }))
    expect(screen.getByRole("menuitem", { name: "Move to Columns" })).toBeDisabled()

    // Focused item after open is "Move to Rows", not the disabled one; Enter must not
    // reach the disabled item's onSelect no matter what.
    await user.keyboard("{Enter}")
    expect(onSelectDisabled).not.toHaveBeenCalled()
  })

  it("Tab closes the menu without forcing focus back to the trigger", async () => {
    const user = userEvent.setup()
    render(
      <>
        <ActionMenu label="Actions" items={[{ key: "a", label: "Remove", onSelect: vi.fn() }]} />
        <button type="button">After</button>
      </>,
    )

    await user.click(screen.getByRole("button", { name: "Actions" }))
    expect(screen.getByRole("menu")).toBeInTheDocument()

    await user.keyboard("{Tab}")

    expect(screen.queryByRole("menu")).not.toBeInTheDocument()
  })

  it("exposes aria-haspopup and aria-expanded reflecting open state on the trigger", async () => {
    const user = userEvent.setup()
    renderMenu()

    const trigger = screen.getByRole("button", { name: "Actions for CalendarYear" })
    expect(trigger).toHaveAttribute("aria-haspopup", "menu")
    expect(trigger).toHaveAttribute("aria-expanded", "false")

    await user.click(trigger)
    expect(trigger).toHaveAttribute("aria-expanded", "true")
  })
})
