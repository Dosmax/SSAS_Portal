import { render, screen, waitFor } from "@testing-library/react"
import userEvent from "@testing-library/user-event"
import { axe } from "jest-axe"
import { beforeEach, describe, expect, it, vi } from "vitest"
import { MemberPicker } from "./MemberPicker"
import type { MemberSearchResponse } from "../../api/types"

vi.mock("../../api/client", () => ({
  searchMembers: vi.fn(),
  ApiError: class ApiError extends Error {},
}))

import { searchMembers } from "../../api/client"

const mockedSearchMembers = vi.mocked(searchMembers)

function response(overrides?: Partial<MemberSearchResponse>): MemberSearchResponse {
  return {
    dataType: "string",
    members: [
      { key: "Bikes", caption: "Bikes" },
      { key: "Clothing", caption: "Clothing" },
    ],
    hasMore: false,
    ...overrides,
  }
}

function noop() {}

beforeEach(() => {
  mockedSearchMembers.mockReset()
  mockedSearchMembers.mockResolvedValue(response())
})

describe("MemberPicker", () => {
  it("loads and renders member values as checkboxes", async () => {
    render(
      <MemberPicker
        modelId="model-1"
        objectId="column::Product::Category"
        caption="Category"
        initialMode="include"
        initialValues={[]}
        onApply={noop}
        onClear={noop}
        onClose={noop}
      />,
    )

    expect(await screen.findByRole("checkbox", { name: "Bikes" })).toBeInTheDocument()
    expect(screen.getByRole("checkbox", { name: "Clothing" })).toBeInTheDocument()
  })

  it("pre-selects values from initialValues", async () => {
    render(
      <MemberPicker
        modelId="model-1"
        objectId="column::Product::Category"
        caption="Category"
        initialMode="include"
        initialValues={[{ type: "string", key: "Bikes", caption: "Bikes" }]}
        onApply={noop}
        onClear={noop}
        onClose={noop}
      />,
    )

    const checkbox = await screen.findByRole("checkbox", { name: "Bikes" })
    expect(checkbox).toBeChecked()
  })

  it("calls onApply with the selected mode and values", async () => {
    const user = userEvent.setup()
    const onApply = vi.fn()
    render(
      <MemberPicker
        modelId="model-1"
        objectId="column::Product::Category"
        caption="Category"
        initialMode="include"
        initialValues={[]}
        onApply={onApply}
        onClear={noop}
        onClose={noop}
      />,
    )

    await user.click(await screen.findByRole("checkbox", { name: "Bikes" }))
    await user.click(screen.getByRole("radio", { name: "Exclude selected" }))
    await user.click(screen.getByRole("button", { name: "Apply" }))

    expect(onApply).toHaveBeenCalledWith("exclude", [{ type: "string", key: "Bikes", caption: "Bikes" }])
  })

  it("calls onClear when Clear filter is activated", async () => {
    const user = userEvent.setup()
    const onClear = vi.fn()
    render(
      <MemberPicker
        modelId="model-1"
        objectId="column::Product::Category"
        caption="Category"
        initialMode="include"
        initialValues={[{ type: "string", key: "Bikes", caption: "Bikes" }]}
        onApply={noop}
        onClear={onClear}
        onClose={noop}
      />,
    )

    await screen.findByRole("checkbox", { name: "Bikes" })
    await user.click(screen.getByRole("button", { name: "Clear filter" }))
    expect(onClear).toHaveBeenCalled()
  })

  it("closes on Escape without applying changes", async () => {
    const user = userEvent.setup()
    const onClose = vi.fn()
    const onApply = vi.fn()
    render(
      <MemberPicker
        modelId="model-1"
        objectId="column::Product::Category"
        caption="Category"
        initialMode="include"
        initialValues={[]}
        onApply={onApply}
        onClear={noop}
        onClose={onClose}
      />,
    )

    await screen.findByRole("checkbox", { name: "Bikes" })
    await user.keyboard("{Escape}")
    expect(onClose).toHaveBeenCalled()
    expect(onApply).not.toHaveBeenCalled()
  })

  it("focuses the search input on open", async () => {
    render(
      <MemberPicker
        modelId="model-1"
        objectId="column::Product::Category"
        caption="Category"
        initialMode="include"
        initialValues={[]}
        onApply={noop}
        onClear={noop}
        onClose={noop}
      />,
    )

    await waitFor(() => expect(screen.getByLabelText("Search values")).toHaveFocus())
  })

  it("traps focus: Tab wraps from the last to the first focusable element, and Shift+Tab wraps back", async () => {
    const user = userEvent.setup()
    render(
      <MemberPicker
        modelId="model-1"
        objectId="column::Product::Category"
        caption="Category"
        initialMode="include"
        initialValues={[]}
        onApply={noop}
        onClear={noop}
        onClose={noop}
      />,
    )

    // Select a value so the "Apply" button (the last focusable element) is enabled.
    await user.click(await screen.findByRole("checkbox", { name: "Bikes" }))

    const first = screen.getByRole("radio", { name: "Include selected" })
    const last = screen.getByRole("button", { name: "Apply" })

    last.focus()
    expect(last).toHaveFocus()
    await user.keyboard("{Tab}")
    expect(first).toHaveFocus()

    first.focus()
    expect(first).toHaveFocus()
    await user.keyboard("{Shift>}{Tab}{/Shift}")
    expect(last).toHaveFocus()
  })

  it("has no automated accessibility violations", async () => {
    const { container } = render(
      <MemberPicker
        modelId="model-1"
        objectId="column::Product::Category"
        caption="Category"
        initialMode="include"
        initialValues={[]}
        onApply={noop}
        onClear={noop}
        onClose={noop}
      />,
    )
    await screen.findByRole("checkbox", { name: "Bikes" })
    const results = await axe(container)
    expect(results).toHaveNoViolations()
  })
})
