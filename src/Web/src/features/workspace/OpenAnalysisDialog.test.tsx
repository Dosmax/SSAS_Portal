import { useState } from "react"
import { render, screen, waitFor, within } from "@testing-library/react"
import userEvent from "@testing-library/user-event"
import { axe } from "jest-axe"
import { beforeEach, describe, expect, it, vi } from "vitest"
import { OpenAnalysisDialog } from "./OpenAnalysisDialog"
import { createEmptyDefinition } from "../../state/analysisState"
import type { SavedAnalysis, SavedAnalysisSummary } from "../../api/types"

vi.mock("../../api/client", () => ({
  ApiError: class ApiError extends Error {
    status: number
    problem: unknown
    constructor(status: number, problem: unknown) {
      super("ApiError")
      this.status = status
      this.problem = problem
    }
  },
  listSavedAnalyses: vi.fn(),
  getSavedAnalysis: vi.fn(),
  updateSavedAnalysis: vi.fn(),
  duplicateSavedAnalysis: vi.fn(),
  deleteSavedAnalysis: vi.fn(),
}))

import {
  deleteSavedAnalysis,
  duplicateSavedAnalysis,
  getSavedAnalysis,
  listSavedAnalyses,
  updateSavedAnalysis,
} from "../../api/client"

const mockedList = vi.mocked(listSavedAnalyses)
const mockedGet = vi.mocked(getSavedAnalysis)
const mockedUpdate = vi.mocked(updateSavedAnalysis)
const mockedDuplicate = vi.mocked(duplicateSavedAnalysis)
const mockedDelete = vi.mocked(deleteSavedAnalysis)

function summary(overrides?: Partial<SavedAnalysisSummary>): SavedAnalysisSummary {
  return {
    id: "11111111-1111-1111-1111-111111111111",
    name: "Sales by category",
    modelId: "model-1",
    createdAtUtc: "2026-01-01T00:00:00Z",
    updatedAtUtc: "2026-01-02T00:00:00Z",
    eTag: '"etag-1"',
    ...overrides,
  }
}

function fullAnalysis(overrides?: Partial<SavedAnalysis>): SavedAnalysis {
  return {
    id: "11111111-1111-1111-1111-111111111111",
    name: "Sales by category",
    analysis: createEmptyDefinition("model-1"),
    createdAtUtc: "2026-01-01T00:00:00Z",
    updatedAtUtc: "2026-01-02T00:00:00Z",
    eTag: '"etag-1"',
    ...overrides,
  }
}

function noop() {}

// Mirrors real usage (AppShell.tsx conditionally mounts OpenAnalysisDialog): needed so the
// dialog's own mount effect actually observes the invoker as document.activeElement before
// it moves focus into the dialog.
function OpenableHarness() {
  const [open, setOpen] = useState(false)
  return (
    <div>
      <button onClick={() => setOpen(true)}>Invoker</button>
      {open && <OpenAnalysisDialog onOpen={noop} onClose={() => setOpen(false)} />}
    </div>
  )
}

beforeEach(() => {
  mockedList.mockReset()
  mockedGet.mockReset()
  mockedUpdate.mockReset()
  mockedDuplicate.mockReset()
  mockedDelete.mockReset()
  mockedList.mockResolvedValue([summary()])
})

describe("OpenAnalysisDialog", () => {
  it("loads and lists the caller's own saved analyses", async () => {
    render(<OpenAnalysisDialog onOpen={noop} onClose={noop} />)

    expect(await screen.findByText("Sales by category")).toBeInTheDocument()
    expect(mockedList).toHaveBeenCalledTimes(1)
  })

  it("shows an empty-state message when there are no saved analyses", async () => {
    mockedList.mockResolvedValue([])
    render(<OpenAnalysisDialog onOpen={noop} onClose={noop} />)

    expect(await screen.findByText("No saved analyses yet.")).toBeInTheDocument()
  })

  it("Open fetches the full definition and calls onOpen", async () => {
    const user = userEvent.setup()
    const onOpen = vi.fn()
    mockedGet.mockResolvedValue(fullAnalysis())
    render(<OpenAnalysisDialog onOpen={onOpen} onClose={noop} />)

    await user.click(await screen.findByRole("button", { name: "Open" }))

    await waitFor(() => expect(onOpen).toHaveBeenCalledWith(fullAnalysis()))
    expect(mockedGet).toHaveBeenCalledWith("11111111-1111-1111-1111-111111111111")
  })

  it("Rename fetches the current definition/ETag, then PUTs the new name over it", async () => {
    const user = userEvent.setup()
    mockedGet.mockResolvedValue(fullAnalysis())
    mockedUpdate.mockResolvedValue(fullAnalysis({ name: "Renamed" }))
    render(<OpenAnalysisDialog onOpen={noop} onClose={noop} />)

    await user.click(await screen.findByRole("button", { name: "Rename" }))
    const input = await screen.findByLabelText("Name")
    await user.clear(input)
    await user.type(input, "Renamed")
    const renameDialog = screen.getByRole("dialog", { name: "Rename analysis" })
    await user.click(within(renameDialog).getByRole("button", { name: "Rename" }))

    await waitFor(() =>
      expect(mockedUpdate).toHaveBeenCalledWith(
        "11111111-1111-1111-1111-111111111111",
        "Renamed",
        fullAnalysis().analysis,
        '"etag-1"',
      ),
    )
    // Refreshes the list after a successful rename.
    await waitFor(() => expect(mockedList).toHaveBeenCalledTimes(2))
  })

  it("Duplicate defaults the new name to 'Copy of <original>' and calls duplicateSavedAnalysis", async () => {
    const user = userEvent.setup()
    mockedDuplicate.mockResolvedValue(fullAnalysis({ id: "22222222-2222-2222-2222-222222222222", name: "Copy of Sales by category" }))
    render(<OpenAnalysisDialog onOpen={noop} onClose={noop} />)

    await user.click(await screen.findByRole("button", { name: "Duplicate" }))
    expect(await screen.findByLabelText("New name")).toHaveValue("Copy of Sales by category")
    const duplicateDialog = screen.getByRole("dialog", { name: "Duplicate analysis" })
    await user.click(within(duplicateDialog).getByRole("button", { name: "Duplicate" }))

    await waitFor(() =>
      expect(mockedDuplicate).toHaveBeenCalledWith("11111111-1111-1111-1111-111111111111", "Copy of Sales by category"),
    )
  })

  it("Delete requires an inline confirmation before calling deleteSavedAnalysis", async () => {
    const user = userEvent.setup()
    mockedDelete.mockResolvedValue(undefined)
    render(<OpenAnalysisDialog onOpen={noop} onClose={noop} />)

    await user.click(await screen.findByRole("button", { name: "Delete" }))
    expect(mockedDelete).not.toHaveBeenCalled()

    await user.click(screen.getByRole("button", { name: "Yes, delete" }))
    await waitFor(() => expect(mockedDelete).toHaveBeenCalledWith("11111111-1111-1111-1111-111111111111", '"etag-1"'))
  })

  it("Delete Cancel leaves the row untouched", async () => {
    const user = userEvent.setup()
    render(<OpenAnalysisDialog onOpen={noop} onClose={noop} />)

    await user.click(await screen.findByRole("button", { name: "Delete" }))
    await user.click(screen.getByRole("button", { name: "Cancel" }))

    expect(mockedDelete).not.toHaveBeenCalled()
    expect(screen.getByText("Sales by category")).toBeInTheDocument()
  })

  it("closes on Escape", async () => {
    const user = userEvent.setup()
    const onClose = vi.fn()
    render(<OpenAnalysisDialog onOpen={noop} onClose={onClose} />)

    await screen.findByText("Sales by category")
    await user.keyboard("{Escape}")

    expect(onClose).toHaveBeenCalled()
  })

  // TASK-0014 independent review finding 7: this dialog correctly moved initial focus
  // INTO itself on mount, but never restored focus to the invoking element on close.
  it("restores focus to the invoking element on Escape", async () => {
    const user = userEvent.setup()
    render(<OpenableHarness />)

    const invoker = screen.getByRole("button", { name: "Invoker" })
    invoker.focus()
    await user.click(invoker)
    await screen.findByText("Sales by category")

    await user.keyboard("{Escape}")

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument()
    expect(invoker).toHaveFocus()
  })

  it("restores focus to the invoking element after Close is clicked", async () => {
    const user = userEvent.setup()
    render(<OpenableHarness />)

    const invoker = screen.getByRole("button", { name: "Invoker" })
    invoker.focus()
    await user.click(invoker)
    await screen.findByText("Sales by category")

    await user.click(screen.getByRole("button", { name: "Close" }))

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument()
    expect(invoker).toHaveFocus()
  })

  it("has no automated accessibility violations", async () => {
    const { container } = render(<OpenAnalysisDialog onOpen={noop} onClose={noop} />)
    await screen.findByText("Sales by category")
    const results = await axe(container)
    expect(results).toHaveNoViolations()
  })
})
