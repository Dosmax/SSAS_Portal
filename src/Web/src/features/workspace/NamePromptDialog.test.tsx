import { useState } from "react"
import { render, screen } from "@testing-library/react"
import userEvent from "@testing-library/user-event"
import { axe } from "jest-axe"
import { describe, expect, it, vi } from "vitest"
import { NamePromptDialog } from "./NamePromptDialog"

function noop() {}

// Mirrors real usage: the parent conditionally mounts NamePromptDialog in response to an
// invoking button, and unmounts it again on cancel -- needed so the dialog's own mount
// effect actually observes the invoker as document.activeElement before it moves focus
// into the dialog.
function OpenableHarness() {
  const [open, setOpen] = useState(false)
  return (
    <div>
      <button onClick={() => setOpen(true)}>Invoker</button>
      {open && (
        <NamePromptDialog
          headingId="test-heading"
          title="Save as"
          label="Name"
          initialValue="x"
          confirmLabel="Save"
          onConfirm={noop}
          onCancel={() => setOpen(false)}
        />
      )}
    </div>
  )
}

describe("NamePromptDialog", () => {
  it("pre-fills the initial value and focuses/selects it", async () => {
    render(
      <NamePromptDialog
        headingId="test-heading"
        title="Save as"
        label="Name"
        initialValue="Original name"
        confirmLabel="Save"
        onConfirm={noop}
        onCancel={noop}
      />,
    )

    const input = await screen.findByLabelText("Name")
    expect(input).toHaveValue("Original name")
    expect(input).toHaveFocus()
  })

  it("confirms with the trimmed name on submit", async () => {
    const user = userEvent.setup()
    const onConfirm = vi.fn()
    render(
      <NamePromptDialog
        headingId="test-heading"
        title="Save as"
        label="Name"
        initialValue=""
        confirmLabel="Save"
        onConfirm={onConfirm}
        onCancel={noop}
      />,
    )

    await user.type(screen.getByLabelText("Name"), "  My analysis  ")
    await user.click(screen.getByRole("button", { name: "Save" }))

    expect(onConfirm).toHaveBeenCalledWith("My analysis")
  })

  it("disables confirm for a blank or whitespace-only name", async () => {
    const user = userEvent.setup()
    const onConfirm = vi.fn()
    render(
      <NamePromptDialog
        headingId="test-heading"
        title="Save as"
        label="Name"
        initialValue="x"
        confirmLabel="Save"
        onConfirm={onConfirm}
        onCancel={noop}
      />,
    )

    const input = screen.getByLabelText("Name")
    await user.clear(input)
    await user.type(input, "   ")

    expect(screen.getByRole("button", { name: "Save" })).toBeDisabled()
  })

  it("closes on Escape without confirming", async () => {
    const user = userEvent.setup()
    const onCancel = vi.fn()
    const onConfirm = vi.fn()
    render(
      <NamePromptDialog
        headingId="test-heading"
        title="Save as"
        label="Name"
        initialValue="x"
        confirmLabel="Save"
        onConfirm={onConfirm}
        onCancel={onCancel}
      />,
    )

    await user.keyboard("{Escape}")
    expect(onCancel).toHaveBeenCalled()
    expect(onConfirm).not.toHaveBeenCalled()
  })

  // TASK-0014 independent review finding 7: this dialog correctly moved initial focus
  // INTO itself on mount, but never restored focus to the invoking element on close.
  it("restores focus to the invoking element on Escape", async () => {
    const user = userEvent.setup()
    render(<OpenableHarness />)

    const invoker = screen.getByRole("button", { name: "Invoker" })
    invoker.focus()
    expect(invoker).toHaveFocus()

    await user.click(invoker)
    expect(await screen.findByLabelText("Name")).toHaveFocus()

    await user.keyboard("{Escape}")

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument()
    expect(invoker).toHaveFocus()
  })

  it("restores focus to the invoking element on Cancel", async () => {
    const user = userEvent.setup()
    render(<OpenableHarness />)

    const invoker = screen.getByRole("button", { name: "Invoker" })
    invoker.focus()
    await user.click(invoker)
    await screen.findByLabelText("Name")

    await user.click(screen.getByRole("button", { name: "Cancel" }))

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument()
    expect(invoker).toHaveFocus()
  })

  it("shows a busy state and disables the form while saving", () => {
    render(
      <NamePromptDialog
        headingId="test-heading"
        title="Save as"
        label="Name"
        initialValue="x"
        confirmLabel="Save"
        busy
        onConfirm={noop}
        onCancel={noop}
      />,
    )

    expect(screen.getByRole("button", { name: "Working…" })).toBeDisabled()
    expect(screen.getByLabelText("Name")).toBeDisabled()
  })

  it("shows an error message when provided", () => {
    render(
      <NamePromptDialog
        headingId="test-heading"
        title="Save as"
        label="Name"
        initialValue="x"
        confirmLabel="Save"
        errorMessage="This analysis changed since it was listed. Try again."
        onConfirm={noop}
        onCancel={noop}
      />,
    )

    expect(screen.getByRole("alert")).toHaveTextContent("This analysis changed since it was listed. Try again.")
  })

  it("has no automated accessibility violations", async () => {
    const { container } = render(
      <NamePromptDialog
        headingId="test-heading"
        title="Save as"
        label="Name"
        initialValue="x"
        confirmLabel="Save"
        onConfirm={noop}
        onCancel={noop}
      />,
    )
    const results = await axe(container)
    expect(results).toHaveNoViolations()
  })
})
