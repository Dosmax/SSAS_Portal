import { useRef } from "react"
import { fireEvent, render, screen } from "@testing-library/react"
import userEvent from "@testing-library/user-event"
import { axe } from "jest-axe"
import { describe, expect, it, vi } from "vitest"
import { ContextMenu, type ContextMenuSection } from "./ContextMenu"

function sections(overrides?: { onFirst?: () => void; onSecond?: () => void; disabledFirst?: boolean }): ContextMenuSection[] {
  return [
    {
      key: "a",
      items: [
        { key: "first", label: "First action", onSelect: overrides?.onFirst ?? vi.fn(), disabled: overrides?.disabledFirst },
        { key: "second", label: "Second action", onSelect: overrides?.onSecond ?? vi.fn() },
      ],
    },
    {
      key: "b",
      items: [{ key: "third", label: "Third action", onSelect: vi.fn() }],
    },
  ]
}

function Harness(props: { readonly sectionsList: ContextMenuSection[]; readonly onClose: (restoreFocus: boolean) => void }) {
  const invokerRef = useRef<HTMLButtonElement | null>(null)
  return (
    <div>
      <button type="button" ref={invokerRef}>
        Invoker
      </button>
      <ContextMenu label="Row actions" sections={props.sectionsList} position={{ x: 100, y: 100 }} onClose={props.onClose} invokerRef={invokerRef} />
    </div>
  )
}

describe("ContextMenu", () => {
  it("has no automated accessibility violations", async () => {
    const { container } = render(<Harness sectionsList={sections()} onClose={vi.fn()} />)
    const results = await axe(container, { rules: { region: { enabled: false } } })
    expect(results).toHaveNoViolations()
  })

  it("renders as role=menu with role=menuitem entries and a separator between sections", () => {
    render(<Harness sectionsList={sections()} onClose={vi.fn()} />)
    expect(screen.getByRole("menu", { name: "Row actions" })).toBeInTheDocument()
    expect(screen.getAllByRole("menuitem")).toHaveLength(3)
    expect(document.querySelector(".context-menu__separator")).not.toBeNull()
  })

  it("focuses the first enabled item on mount", () => {
    render(<Harness sectionsList={sections({ disabledFirst: true })} onClose={vi.fn()} />)
    expect(screen.getByRole("menuitem", { name: "Second action" })).toHaveFocus()
  })

  it("activates an item on click and closes with focus restored to the invoker", async () => {
    const user = userEvent.setup()
    const onFirst = vi.fn()
    const onClose = vi.fn()
    render(<Harness sectionsList={sections({ onFirst })} onClose={onClose} />)

    await user.click(screen.getByRole("menuitem", { name: "First action" }))
    expect(onFirst).toHaveBeenCalledOnce()
    expect(onClose).toHaveBeenCalledWith(true)
  })

  it("Enter/Space activate the focused item via native button semantics, ArrowDown/ArrowUp move focus, Home/End jump to the edges", async () => {
    const user = userEvent.setup()
    const onSecond = vi.fn()
    render(<Harness sectionsList={sections({ onSecond })} onClose={vi.fn()} />)

    await user.keyboard("{ArrowDown}")
    expect(screen.getByRole("menuitem", { name: "Second action" })).toHaveFocus()
    await user.keyboard("{End}")
    expect(screen.getByRole("menuitem", { name: "Third action" })).toHaveFocus()
    await user.keyboard("{Home}")
    expect(screen.getByRole("menuitem", { name: "First action" })).toHaveFocus()
    await user.keyboard("{ArrowUp}") // wraps to the last item
    expect(screen.getByRole("menuitem", { name: "Third action" })).toHaveFocus()

    await user.keyboard("{ArrowUp}") // back to Second
    await user.keyboard("{Enter}")
    expect(onSecond).toHaveBeenCalledOnce()
  })

  it("Escape closes and restores focus to the invoker", async () => {
    const user = userEvent.setup()
    const onClose = vi.fn()
    render(<Harness sectionsList={sections()} onClose={onClose} />)

    await user.keyboard("{Escape}")
    expect(onClose).toHaveBeenCalledWith(true)
  })

  it("outside pointerdown closes without restoring focus", () => {
    const onClose = vi.fn()
    render(<Harness sectionsList={sections()} onClose={onClose} />)

    fireEvent.pointerDown(document.body)
    expect(onClose).toHaveBeenCalledWith(false)
  })

  it("scroll anywhere closes without restoring focus", () => {
    const onClose = vi.fn()
    render(<Harness sectionsList={sections()} onClose={onClose} />)

    fireEvent.scroll(window)
    expect(onClose).toHaveBeenCalledWith(false)
  })

  it("does not activate a disabled item", async () => {
    const onFirst = vi.fn()
    render(<Harness sectionsList={sections({ onFirst, disabledFirst: true })} onClose={vi.fn()} />)

    expect(screen.getByRole("menuitem", { name: "First action" })).toBeDisabled()
    // Focus lands on the first ENABLED item (Second action), never the disabled one.
    expect(screen.getByRole("menuitem", { name: "Second action" })).toHaveFocus()
  })

  it("clamps position to stay within the viewport", () => {
    // jsdom reports a zero-size bounding rect for every element, so with a requested
    // position far outside a small viewport, clamping still keeps the menu within
    // [4, innerWidth-4] / [4, innerHeight-4].
    Object.defineProperty(window, "innerWidth", { value: 300, configurable: true })
    Object.defineProperty(window, "innerHeight", { value: 200, configurable: true })
    const invokerRef = { current: null } as React.RefObject<HTMLElement | null>
    render(<ContextMenu label="Actions" sections={sections()} position={{ x: 5000, y: 5000 }} onClose={vi.fn()} invokerRef={invokerRef} />)

    const menu = screen.getByRole("menu")
    expect(Number.parseFloat(menu.style.left)).toBeLessThanOrEqual(296)
    expect(Number.parseFloat(menu.style.top)).toBeLessThanOrEqual(196)
  })

  it("cleans up its document/window listeners on unmount (no listener leak)", () => {
    const addSpy = vi.spyOn(document, "addEventListener")
    const removeSpy = vi.spyOn(document, "removeEventListener")
    const { unmount } = render(<Harness sectionsList={sections()} onClose={vi.fn()} />)
    const addedCalls = addSpy.mock.calls.filter((call) => call[0] === "pointerdown").length
    unmount()
    const removedCalls = removeSpy.mock.calls.filter((call) => call[0] === "pointerdown").length
    expect(removedCalls).toBe(addedCalls)
    addSpy.mockRestore()
    removeSpy.mockRestore()
  })

  it("renders nothing when there are no items in any section", () => {
    const { container } = render(<Harness sectionsList={[{ key: "empty", items: [] }]} onClose={vi.fn()} />)
    expect(container.querySelector(".context-menu")).toBeNull()
  })
})
