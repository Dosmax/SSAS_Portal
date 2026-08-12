import { render, screen, waitFor, within } from "@testing-library/react"
import userEvent from "@testing-library/user-event"
import { axe } from "jest-axe"
import { beforeEach, describe, expect, it, vi } from "vitest"
import { AppShell } from "./AppShell"
import type { ConnectionProfile, ModelMetadata, QueryResult } from "../../api/types"

vi.mock("../../api/client", () => ({
  getConnections: vi.fn(),
  getModelMetadata: vi.fn(),
  runReferenceQuery: vi.fn(),
  runQuery: vi.fn(),
  cancelQuery: vi.fn().mockResolvedValue(undefined),
  searchMembers: vi.fn(),
  listSavedAnalyses: vi.fn(),
  getSavedAnalysis: vi.fn(),
  createSavedAnalysis: vi.fn(),
  updateSavedAnalysis: vi.fn(),
  duplicateSavedAnalysis: vi.fn(),
  deleteSavedAnalysis: vi.fn(),
  createExport: vi.fn(),
  downloadExport: vi.fn(),
  ApiError: class ApiError extends Error {
    status: number
    problem: unknown
    constructor(status: number, problem?: unknown) {
      super("ApiError")
      this.status = status
      this.problem = problem
    }
  },
}))

import {
  cancelQuery,
  createExport,
  createSavedAnalysis,
  downloadExport,
  getConnections,
  getModelMetadata,
  getSavedAnalysis,
  listSavedAnalyses,
  runQuery,
  searchMembers,
  updateSavedAnalysis,
} from "../../api/client"

const mockedGetConnections = vi.mocked(getConnections)
const mockedGetModelMetadata = vi.mocked(getModelMetadata)
const mockedRunQuery = vi.mocked(runQuery)
const mockedCancelQuery = vi.mocked(cancelQuery)
const mockedSearchMembers = vi.mocked(searchMembers)
const mockedListSavedAnalyses = vi.mocked(listSavedAnalyses)
const mockedGetSavedAnalysis = vi.mocked(getSavedAnalysis)
const mockedCreateSavedAnalysis = vi.mocked(createSavedAnalysis)
const mockedUpdateSavedAnalysis = vi.mocked(updateSavedAnalysis)
const mockedCreateExport = vi.mocked(createExport)
const mockedDownloadExport = vi.mocked(downloadExport)

function connection(id: string): ConnectionProfile {
  return { id, displayName: `Adventure Works (${id})`, server: "local", catalog: id, authenticationMode: "Windows" }
}

function metadata(modelId: string): ModelMetadata {
  return {
    modelId,
    cubeName: "Model",
    retrievedAtUtc: "2026-08-02T00:00:00Z",
    tables: [
      {
        name: "Date",
        isVisible: true,
        columns: [{ name: "CalendarYear", dataType: "Int64", isVisible: true }],
        measures: [],
      },
      { name: "Sales", isVisible: true, columns: [], measures: [{ name: "Amount", isVisible: true }] },
    ],
  }
}

function queryResult(modelId: string): QueryResult {
  return {
    stateRevision: 1,
    correlationId: "corr-1",
    modelId,
    fingerprint: "fp",
    elapsed: "00:00:00.0100000",
    rowFields: [{ objectId: "column::Date::CalendarYear", caption: "CalendarYear", dataType: "int64" }],
    columnFields: [],
    measures: [{ objectId: "measure::Sales::Amount", caption: "Amount", dataType: "double", formatString: null }],
    rowAxis: [{ values: ["2012"], displayValues: ["2012"], isSubtotal: false, isGrandTotal: false, rolledUpFields: [false] }],
    columnAxis: [],
    cells: [[[{ raw: 42, display: "42", isBlank: false }]]],
    warnings: [],
    truncatedByRowLimit: false,
    truncatedByCellLimit: false,
  }
}

beforeEach(() => {
  mockedGetConnections.mockReset()
  mockedGetModelMetadata.mockReset()
  mockedRunQuery.mockReset()
  mockedCancelQuery.mockReset().mockResolvedValue(undefined)
  mockedSearchMembers.mockReset()
  mockedListSavedAnalyses.mockReset().mockResolvedValue([])
  mockedGetSavedAnalysis.mockReset()
  mockedCreateSavedAnalysis.mockReset()
  mockedUpdateSavedAnalysis.mockReset()
  mockedCreateExport.mockReset()
  mockedDownloadExport.mockReset()
})

describe("AppShell", () => {
  it("prompts for a connection before one is selected, then loads metadata", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))

    render(<AppShell />)

    await waitFor(() => expect(screen.getByRole("combobox", { name: "Connection" })).toBeInTheDocument())
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())
    expect(screen.getByText(/Add at least one measure/)).toBeInTheDocument()
  })

  it("shows the empty-state grid instruction until a measure and a row/column exist", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Sales/ })).toBeInTheDocument())
    expect(screen.getByText(/Add at least one measure/)).toBeInTheDocument()

    await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
    const amount = await screen.findByRole("treeitem", { name: /Amount, measure, Sales/ })
    amount.focus()
    await user.keyboard("{Enter}")

    // A measure alone is not queryable (AnalysisValidator.NoRowsOrColumns): the empty-
    // state instruction must still be showing, and no query should have been submitted.
    expect(screen.getByText(/Add at least one measure/)).toBeInTheDocument()
    const measuresShelf = screen.getByRole("list", { name: "Measures" })
    expect(within(measuresShelf).getByText("Amount")).toBeInTheDocument()
    expect(mockedRunQuery).not.toHaveBeenCalled()
  })

  it("runs a query and renders the crosstab grid once a measure and a row/column both exist", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedRunQuery.mockResolvedValue(queryResult("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    const dateNode = screen.getByRole("treeitem", { name: /Date/ })
    dateNode.focus()
    await user.keyboard("{Enter}")
    const calendarYear = await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })
    calendarYear.focus()
    await user.keyboard("{Enter}")

    await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
    const amount = await screen.findByRole("treeitem", { name: /Amount, measure, Sales/ })
    amount.focus()
    await user.keyboard("{Enter}")

    await waitFor(() => expect(mockedRunQuery).toHaveBeenCalledTimes(1), { timeout: 2000 })
    await waitFor(() => expect(screen.getByRole("group", { name: "Crosstab result grid" })).toBeInTheDocument())
    expect(screen.queryByText(/Add at least one measure/)).not.toBeInTheDocument()
  })

  // TASK-0017: explicit "Run Query" button, wired to useAnalysisQuery's runNow().
  it("the Run Query button is disabled until a measure and a row/column both exist, then becomes enabled", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    const runButton = screen.getByRole("button", { name: "Run Query" })
    expect(runButton).toBeDisabled()

    await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
    const amount = await screen.findByRole("treeitem", { name: /Amount, measure, Sales/ })
    amount.focus()
    await user.keyboard("{Enter}")

    // A measure alone is still not queryable (AnalysisValidator.NoRowsOrColumns).
    expect(runButton).toBeDisabled()

    const dateNode = screen.getByRole("treeitem", { name: /Date/ })
    dateNode.focus()
    await user.keyboard("{Enter}")
    const calendarYear = await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })
    calendarYear.focus()
    await user.keyboard("{Enter}")

    expect(runButton).toBeEnabled()
  })

  it("clicking Run Query runs the query and renders the crosstab grid", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedRunQuery.mockResolvedValue(queryResult("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    const dateNode = screen.getByRole("treeitem", { name: /Date/ })
    dateNode.focus()
    await user.keyboard("{Enter}")
    const calendarYear = await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })
    calendarYear.focus()
    await user.keyboard("{Enter}")

    await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
    const amount = await screen.findByRole("treeitem", { name: /Amount, measure, Sales/ })
    amount.focus()
    await user.keyboard("{Enter}")

    const runButton = screen.getByRole("button", { name: "Run Query" })
    expect(runButton).toBeEnabled()
    await user.click(runButton)

    await waitFor(() => expect(mockedRunQuery).toHaveBeenCalled())
    await waitFor(() => expect(screen.getByRole("group", { name: "Crosstab result grid" })).toBeInTheDocument())
  })

  it("unchecking Auto-run stops automatic query execution on change, but the Run Query button still runs it", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedRunQuery.mockResolvedValue(queryResult("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    await user.click(screen.getByRole("checkbox", { name: "Auto-run" }))
    expect(screen.getByRole("checkbox", { name: "Auto-run" })).not.toBeChecked()

    const dateNode = screen.getByRole("treeitem", { name: /Date/ })
    dateNode.focus()
    await user.keyboard("{Enter}")
    const calendarYear = await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })
    calendarYear.focus()
    await user.keyboard("{Enter}")

    await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
    const amount = await screen.findByRole("treeitem", { name: /Amount, measure, Sales/ })
    amount.focus()
    await user.keyboard("{Enter}")

    // A valid analysis now exists (measure + row field), but with auto-run off the query
    // must NOT have been submitted automatically.
    await new Promise((resolve) => setTimeout(resolve, 500))
    expect(mockedRunQuery).not.toHaveBeenCalled()

    const runButton = screen.getByRole("button", { name: "Run Query" })
    expect(runButton).toBeEnabled()
    await user.click(runButton)

    await waitFor(() => expect(mockedRunQuery).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(screen.getByRole("group", { name: "Crosstab result grid" })).toBeInTheDocument())
  })

  it("hides and re-shows the shelves panel independently of the Properties panel", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    expect(screen.getByRole("heading", { name: "Rows" })).toBeInTheDocument()
    expect(screen.getByRole("heading", { name: "Totals" })).toBeInTheDocument()

    await user.click(screen.getByRole("button", { name: "▾ Hide shelves" }))

    expect(screen.queryByRole("heading", { name: "Rows" })).not.toBeInTheDocument()
    // Properties panel is untouched by the shelves toggle.
    expect(screen.getByRole("heading", { name: "Totals" })).toBeInTheDocument()

    await user.click(screen.getByRole("button", { name: "▸ Show shelves" }))
    expect(screen.getByRole("heading", { name: "Rows" })).toBeInTheDocument()
  })

  it("hides and re-shows the Properties panel independently of the shelves panel", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    expect(screen.getByRole("heading", { name: "Totals" })).toBeInTheDocument()

    await user.click(screen.getByRole("button", { name: "Hide Properties panel" }))

    expect(screen.queryByRole("heading", { name: "Totals" })).not.toBeInTheDocument()
    // Shelves panel is untouched by the Properties toggle.
    expect(screen.getByRole("heading", { name: "Rows" })).toBeInTheDocument()

    await user.click(screen.getByRole("button", { name: "Show Properties panel" }))
    expect(screen.getByRole("heading", { name: "Totals" })).toBeInTheDocument()
  })

  // QA finding: a structurally valid result with genuinely zero matching rows (e.g. every
  // fact row excluded by the active Context Filters) rendered as just the sticky header
  // rows with a totally blank body -- indistinguishable from a stuck/broken query.
  it("shows a 'No results' message instead of a blank grid when the query result has a row field but zero matching rows", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedRunQuery.mockResolvedValue({ ...queryResult("model-1"), rowAxis: [], cells: [] })
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    const dateNode = screen.getByRole("treeitem", { name: /Date/ })
    dateNode.focus()
    await user.keyboard("{Enter}")
    const calendarYear = await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })
    calendarYear.focus()
    await user.keyboard("{Enter}")

    await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
    const amount = await screen.findByRole("treeitem", { name: /Amount, measure, Sales/ })
    amount.focus()
    await user.keyboard("{Enter}")

    await waitFor(() => expect(mockedRunQuery).toHaveBeenCalled())
    expect(await screen.findByText("No results for the current filters.")).toBeInTheDocument()
    expect(screen.queryByRole("group", { name: "Crosstab result grid" })).not.toBeInTheDocument()
  })

  it("opens the member picker from a Context Filters chip, applies a selection, and shows the filter summary", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedSearchMembers.mockResolvedValue({
      dataType: "int64",
      members: [{ key: "2012", caption: "2012" }],
      hasMore: false,
    })
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    await user.click(screen.getByRole("treeitem", { name: /Date/ }))
    await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })

    await user.click(screen.getByRole("button", { name: "Actions for CalendarYear" }))
    await user.click(screen.getByRole("menuitem", { name: "Add to Context Filters" }))

    const filtersShelf = screen.getByRole("list", { name: "Context Filters" })
    const filterChip = within(filtersShelf).getByRole("listitem", { name: /CalendarYear/ })

    await user.click(within(filterChip).getByRole("button", { name: /More actions for CalendarYear/ }))
    await user.click(screen.getByRole("menuitem", { name: "Edit filter…" }))

    const dialog = await screen.findByRole("dialog", { name: /Filter: CalendarYear/ })
    const checkbox = await within(dialog).findByRole("checkbox", { name: "2012" })
    await user.click(checkbox)
    await user.click(within(dialog).getByRole("button", { name: "Apply" }))

    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument())
    expect(within(filtersShelf).getByText("2012")).toBeInTheDocument()

    // Focus returns to the Context Filters chip that opened the editor
    // (docs/ux/ACCESSIBILITY.md "Dialog close returns focus").
    expect(filterChip).toHaveFocus()
  })

  it("expanding a column's members in the tree and double-clicking one adds it to Context Filters", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedSearchMembers.mockResolvedValue({
      dataType: "int64",
      members: [{ key: "2012", caption: "2012" }, { key: "2013", caption: "2013" }],
      hasMore: false,
    })
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    await user.click(screen.getByRole("treeitem", { name: /Date/ }))
    await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })

    await user.click(screen.getByRole("button", { name: /Expand CalendarYear values/ }))
    const member2012 = await screen.findByRole("treeitem", { name: /^2012/ })
    await user.dblClick(member2012)

    const filtersShelf = screen.getByRole("list", { name: "Context Filters" })
    const filterChip = await within(filtersShelf).findByRole("listitem", { name: /CalendarYear/ })
    expect(within(filterChip).getByText("2012")).toBeInTheDocument()
    expect(screen.getByText("2012 added to CalendarYear filter.")).toBeInTheDocument()
  })

  it("selecting a member already on the filter from the tree does not duplicate it", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedSearchMembers.mockResolvedValue({
      dataType: "int64",
      members: [{ key: "2012", caption: "2012" }, { key: "2013", caption: "2013" }],
      hasMore: false,
    })
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    await user.click(screen.getByRole("treeitem", { name: /Date/ }))
    await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })
    await user.click(screen.getByRole("button", { name: /Expand CalendarYear values/ }))

    const member2012 = await screen.findByRole("treeitem", { name: /^2012/ })
    await user.dblClick(member2012)

    const filtersShelf = screen.getByRole("list", { name: "Context Filters" })
    const filterChip = await within(filtersShelf).findByRole("listitem", { name: /CalendarYear/ })
    expect(within(filterChip).getByText("2012")).toBeInTheDocument()

    // Selecting the same member again is a no-op: still exactly one value, not "2 selected".
    await user.dblClick(screen.getByRole("treeitem", { name: /^2012/ }))
    expect(within(filterChip).getByText("2012")).toBeInTheDocument()
    expect(within(filterChip).queryByText(/selected$/)).not.toBeInTheDocument()
  })

  it("selecting a second member from the tree for a column already on the filter appends rather than replaces", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedSearchMembers.mockResolvedValue({
      dataType: "int64",
      members: [{ key: "2012", caption: "2012" }, { key: "2013", caption: "2013" }],
      hasMore: false,
    })
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    await user.click(screen.getByRole("treeitem", { name: /Date/ }))
    await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })
    await user.click(screen.getByRole("button", { name: /Expand CalendarYear values/ }))

    await user.dblClick(await screen.findByRole("treeitem", { name: /^2012/ }))
    await user.dblClick(screen.getByRole("treeitem", { name: /^2013/ }))

    const filtersShelf = screen.getByRole("list", { name: "Context Filters" })
    const filterChip = await within(filtersShelf).findByRole("listitem", { name: /CalendarYear/ })
    expect(within(filterChip).getByText("2 selected")).toBeInTheDocument()
  })

  it("Save/Save As are disabled until the workspace has content, then Save As creates a new saved analysis", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    expect(screen.getByRole("button", { name: "Save" })).toBeDisabled()
    expect(screen.getByRole("button", { name: "Save As" })).toBeDisabled()

    await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
    const amount = await screen.findByRole("treeitem", { name: /Amount, measure, Sales/ })
    amount.focus()
    await user.keyboard("{Enter}")

    expect(screen.getByRole("button", { name: "Save As" })).toBeEnabled()

    mockedCreateSavedAnalysis.mockResolvedValue({
      id: "11111111-1111-1111-1111-111111111111",
      name: "My analysis",
      analysis: { ...(await import("../../state/analysisState")).createEmptyDefinition("model-1") },
      createdAtUtc: "2026-01-01T00:00:00Z",
      updatedAtUtc: "2026-01-01T00:00:00Z",
      eTag: '"etag-1"',
    })

    await user.click(screen.getByRole("button", { name: "Save As" }))
    const dialog = await screen.findByRole("dialog", { name: "Save as" })
    await user.type(within(dialog).getByLabelText("Name"), "My analysis")
    await user.click(within(dialog).getByRole("button", { name: "Save" }))

    await waitFor(() => expect(mockedCreateSavedAnalysis).toHaveBeenCalledTimes(1))
    expect(mockedCreateSavedAnalysis.mock.calls[0][0]).toBe("My analysis")
    await waitFor(() => expect(screen.getByRole("button", { name: /Save “My analysis”/ })).toBeInTheDocument())
  })

  it("Save (after Save As) updates the same saved analysis using its tracked ETag", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())
    await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
    const amount = await screen.findByRole("treeitem", { name: /Amount, measure, Sales/ })
    amount.focus()
    await user.keyboard("{Enter}")

    const { createEmptyDefinition } = await import("../../state/analysisState")
    mockedCreateSavedAnalysis.mockResolvedValue({
      id: "11111111-1111-1111-1111-111111111111",
      name: "My analysis",
      analysis: createEmptyDefinition("model-1"),
      createdAtUtc: "2026-01-01T00:00:00Z",
      updatedAtUtc: "2026-01-01T00:00:00Z",
      eTag: '"etag-1"',
    })
    await user.click(screen.getByRole("button", { name: "Save As" }))
    const saveAsDialog = await screen.findByRole("dialog", { name: "Save as" })
    await user.type(within(saveAsDialog).getByLabelText("Name"), "My analysis")
    await user.click(within(saveAsDialog).getByRole("button", { name: "Save" }))
    await waitFor(() => expect(mockedCreateSavedAnalysis).toHaveBeenCalledTimes(1))

    mockedUpdateSavedAnalysis.mockResolvedValue({
      id: "11111111-1111-1111-1111-111111111111",
      name: "My analysis",
      analysis: createEmptyDefinition("model-1"),
      createdAtUtc: "2026-01-01T00:00:00Z",
      updatedAtUtc: "2026-01-02T00:00:00Z",
      eTag: '"etag-2"',
    })
    await user.click(screen.getByRole("button", { name: /Save “My analysis”/ }))

    await waitFor(() => expect(mockedUpdateSavedAnalysis).toHaveBeenCalledTimes(1))
    expect(mockedUpdateSavedAnalysis).toHaveBeenCalledWith(
      "11111111-1111-1111-1111-111111111111",
      "My analysis",
      expect.anything(),
      '"etag-1"',
    )

    // TASK-0014 independent review finding 8: a SECOND consecutive Save must send the
    // ETag returned by the FIRST save's response ("etag-2"), not the original creation
    // ETag ("etag-1") -- proving handleSave's post-save eTag refresh (AppShell.tsx) is
    // actually used as the next If-Match, not just stored and ignored.
    mockedUpdateSavedAnalysis.mockResolvedValue({
      id: "11111111-1111-1111-1111-111111111111",
      name: "My analysis",
      analysis: createEmptyDefinition("model-1"),
      createdAtUtc: "2026-01-01T00:00:00Z",
      updatedAtUtc: "2026-01-03T00:00:00Z",
      eTag: '"etag-3"',
    })
    await user.click(screen.getByRole("button", { name: /Save “My analysis”/ }))

    await waitFor(() => expect(mockedUpdateSavedAnalysis).toHaveBeenCalledTimes(2))
    expect(mockedUpdateSavedAnalysis).toHaveBeenNthCalledWith(
      2,
      "11111111-1111-1111-1111-111111111111",
      "My analysis",
      expect.anything(),
      '"etag-2"',
    )
  })

  it("Open loads a saved analysis's fields into the shelves", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    const user = userEvent.setup()

    const { createEmptyDefinition } = await import("../../state/analysisState")
    mockedListSavedAnalyses.mockResolvedValue([
      {
        id: "11111111-1111-1111-1111-111111111111",
        name: "Sales by year",
        modelId: "model-1",
        createdAtUtc: "2026-01-01T00:00:00Z",
        updatedAtUtc: "2026-01-01T00:00:00Z",
        eTag: '"etag-1"',
      },
    ])
    mockedGetSavedAnalysis.mockResolvedValue({
      id: "11111111-1111-1111-1111-111111111111",
      name: "Sales by year",
      analysis: {
        ...createEmptyDefinition("model-1"),
        measures: [{ objectId: "measure::Sales::Amount", insertion: "without-details" }],
      },
      createdAtUtc: "2026-01-01T00:00:00Z",
      updatedAtUtc: "2026-01-01T00:00:00Z",
      eTag: '"etag-1"',
    })

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    await user.click(screen.getByRole("button", { name: "Open" }))
    const dialog = await screen.findByRole("dialog", { name: "Open a saved analysis" })
    await user.click(within(dialog).getByRole("button", { name: "Open" }))

    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument())
    const measuresShelf = screen.getByRole("list", { name: "Measures" })
    expect(within(measuresShelf).getByText("Amount")).toBeInTheDocument()
    expect(screen.getByRole("button", { name: /Save “Sales by year”/ })).toBeInTheDocument()
  })

  it("Export menu items are disabled until a measure and a row/column both exist", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    await user.click(screen.getByRole("button", { name: "Export" }))
    expect(screen.getByRole("menuitem", { name: "Export as CSV" })).toBeDisabled()
    expect(screen.getByRole("menuitem", { name: "Export as XLSX" })).toBeDisabled()
    expect(mockedCreateExport).not.toHaveBeenCalled()
  })

  it("Export as CSV downloads the file the server returns", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedRunQuery.mockResolvedValue(queryResult("model-1"))
    const user = userEvent.setup()

    const originalCreateObjectURL = URL.createObjectURL
    const originalRevokeObjectURL = URL.revokeObjectURL
    URL.createObjectURL = vi.fn(() => "blob:mock-url")
    URL.revokeObjectURL = vi.fn()
    const clickSpy = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {})

    mockedCreateExport.mockResolvedValue({
      id: "22222222-2222-2222-2222-222222222222",
      name: "export",
      format: "csv",
      status: "completed",
      createdAtUtc: "2026-01-01T00:00:00Z",
      expiresAtUtc: "2026-01-01T00:15:00Z",
    })
    mockedDownloadExport.mockResolvedValue({ blob: new Blob(["a,b"], { type: "text/csv" }), fileName: "export.csv" })

    try {
      render(<AppShell />)
      await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

      const dateNode = screen.getByRole("treeitem", { name: /Date/ })
      dateNode.focus()
      await user.keyboard("{Enter}")
      const calendarYear = await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })
      calendarYear.focus()
      await user.keyboard("{Enter}")

      await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
      const amount = await screen.findByRole("treeitem", { name: /Amount, measure, Sales/ })
      amount.focus()
      await user.keyboard("{Enter}")

      await user.click(screen.getByRole("button", { name: "Export" }))
      await user.click(screen.getByRole("menuitem", { name: "Export as CSV" }))

      await waitFor(() => expect(mockedCreateExport).toHaveBeenCalledTimes(1))
      expect(mockedCreateExport.mock.calls[0][1]).toBe("csv")
      await waitFor(() => expect(mockedDownloadExport).toHaveBeenCalledWith("22222222-2222-2222-2222-222222222222"))
      await waitFor(() => expect(clickSpy).toHaveBeenCalledTimes(1))
    } finally {
      URL.createObjectURL = originalCreateObjectURL
      URL.revokeObjectURL = originalRevokeObjectURL
      clickSpy.mockRestore()
    }
  })

  it("shows an error message when an export fails", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedRunQuery.mockResolvedValue(queryResult("model-1"))
    const user = userEvent.setup()

    const { ApiError } = await import("../../api/client")
    mockedCreateExport.mockRejectedValue(new ApiError(500, { code: "EXPORT_FAILED", correlationId: "corr-9" }))

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    const dateNode = screen.getByRole("treeitem", { name: /Date/ })
    dateNode.focus()
    await user.keyboard("{Enter}")
    const calendarYear = await screen.findByRole("treeitem", { name: /CalendarYear, column, Date/ })
    calendarYear.focus()
    await user.keyboard("{Enter}")

    await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
    const amount = await screen.findByRole("treeitem", { name: /Amount, measure, Sales/ })
    amount.focus()
    await user.keyboard("{Enter}")

    await user.click(screen.getByRole("button", { name: "Export" }))
    await user.click(screen.getByRole("menuitem", { name: "Export as CSV" }))

    await waitFor(() => expect(screen.getByText(/EXPORT_FAILED/)).toBeInTheDocument())
    expect(mockedDownloadExport).not.toHaveBeenCalled()
  })

  it("has no automated accessibility violations once loaded", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))

    const { container } = render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    const results = await axe(container)
    expect(results).toHaveNoViolations()
  })
})

// A Model Explorer multi-selection is ONE undoable gesture, no matter how many objects it
// carries -- otherwise a 6-field drop would burn 6 of the 20 history slots and need 6
// Undos to reverse. Contract: docs/architecture/ANALYSIS_STATE.md, historyStore.ts
// "apply-many".
describe("AppShell multi-selection insertion", () => {
  it("adds every selected object in a single undoable step, routed to each object's default shelf", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())

    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /^Sales$/ }))

    // A column and a measure at once: the two have no common axis, so each must land on
    // its OWN default shelf (column -> Rows, measure -> Measures).
    await user.click(screen.getByRole("treeitem", { name: /CalendarYear, column/ }))
    await user.keyboard("{Control>}")
    await user.click(screen.getByRole("treeitem", { name: /Amount, measure/ }))
    await user.keyboard("{/Control}")
    await user.click(screen.getByRole("button", { name: "Add" }))

    expect(within(screen.getByRole("list", { name: "Rows" })).getByText(/CalendarYear/)).toBeInTheDocument()
    expect(within(screen.getByRole("list", { name: "Measures" })).getByText(/Amount/)).toBeInTheDocument()

    // ONE undo reverses the whole gesture, not just the last object.
    await user.click(screen.getByRole("button", { name: /Undo/ }))

    expect(screen.queryByRole("list", { name: "Rows" })).not.toBeInTheDocument()
    expect(screen.queryByRole("list", { name: "Measures" })).not.toBeInTheDocument()
  })
})

// Server-side result warnings (axis/source-row/cell truncation, suppression) must reach
// the user: a result silently truncated at the configured limit is indistinguishable from
// a complete one otherwise. Contract: docs/architecture/BACKEND.md "Initial defaults".
describe("AppShell result warnings", () => {
  it("shows every warning the query result carries, without hiding the grid", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedRunQuery.mockResolvedValue({
      ...queryResult("model-1"),
      warnings: [
        "Row axis truncated to 250 members (configured limit).",
        "Some rows were hidden by the active blank/zero row suppression settings.",
      ],
    })
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())
    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /^Sales$/ }))
    await user.dblClick(screen.getByRole("treeitem", { name: /CalendarYear, column/ }))
    await user.dblClick(screen.getByRole("treeitem", { name: /Amount, measure/ }))

    await waitFor(() => expect(screen.getByRole("group", { name: "Crosstab result grid" })).toBeInTheDocument())
    expect(screen.getByText("Row axis truncated to 250 members (configured limit).")).toBeInTheDocument()
    expect(
      screen.getByText("Some rows were hidden by the active blank/zero row suppression settings."),
    ).toBeInTheDocument()
  })

  it("renders no warning banner when the result carries none", async () => {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedRunQuery.mockResolvedValue(queryResult("model-1"))
    const user = userEvent.setup()

    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())
    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /^Sales$/ }))
    await user.dblClick(screen.getByRole("treeitem", { name: /CalendarYear, column/ }))
    await user.dblClick(screen.getByRole("treeitem", { name: /Amount, measure/ }))

    await waitFor(() => expect(screen.getByRole("group", { name: "Crosstab result grid" })).toBeInTheDocument())
    expect(document.querySelector(".crosstab-panel__banner--warning")).toBeNull()
  })
})

// Truncation modal. The inline banner is the persistent indicator; this is the one-time
// interruption that guarantees a partial result is actually noticed.
describe("AppShell truncation dialog", () => {
  async function runQueryWith(result: Partial<QueryResult>) {
    mockedGetConnections.mockResolvedValue([connection("model-1")])
    mockedGetModelMetadata.mockResolvedValue(metadata("model-1"))
    mockedRunQuery.mockResolvedValue({ ...queryResult("model-1"), ...result })
    const user = userEvent.setup()
    render(<AppShell />)
    await waitFor(() => expect(screen.getByRole("treeitem", { name: /Date/ })).toBeInTheDocument())
    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /^Sales$/ }))
    await user.dblClick(screen.getByRole("treeitem", { name: /CalendarYear, column/ }))
    await user.dblClick(screen.getByRole("treeitem", { name: /Amount, measure/ }))
    await waitFor(() => expect(mockedRunQuery).toHaveBeenCalled())
    return { user }
  }

  it("pops a modal naming the shown row count when the row limit was hit", async () => {
    await runQueryWith({
      truncatedByRowLimit: true,
      warnings: ["Row axis truncated to 100000 members (configured limit)."],
    })

    const dialog = await screen.findByRole("dialog", { name: "Not all rows are shown" })
    expect(dialog).toHaveTextContent("configured row limit")
    // Reassurance that totals are NOT the sum of what is on screen.
    expect(dialog).toHaveTextContent(/Totals are still correct/)
    expect(dialog).toHaveTextContent("Row axis truncated to 100000 members (configured limit).")
  })

  it("dismisses on the button and returns without blocking the grid", async () => {
    const { user } = await runQueryWith({ truncatedByRowLimit: true, warnings: [] })

    await screen.findByRole("dialog", { name: "Not all rows are shown" })
    await user.click(screen.getByRole("button", { name: "Got it" }))

    expect(screen.queryByRole("dialog", { name: "Not all rows are shown" })).not.toBeInTheDocument()
    expect(screen.getByRole("group", { name: "Crosstab result grid" })).toBeInTheDocument()
  })

  it("closes on Escape", async () => {
    const { user } = await runQueryWith({ truncatedByCellLimit: true, warnings: [] })

    await screen.findByRole("dialog", { name: "Not all rows are shown" })
    await user.keyboard("{Escape}")

    expect(screen.queryByRole("dialog", { name: "Not all rows are shown" })).not.toBeInTheDocument()
  })

  it("says nothing at all when the result is complete", async () => {
    await runQueryWith({})

    await waitFor(() => expect(screen.getByRole("group", { name: "Crosstab result grid" })).toBeInTheDocument())
    expect(screen.queryByRole("dialog", { name: "Not all rows are shown" })).not.toBeInTheDocument()
  })

  it("does not pop again for a second still-truncated result (auto-run would make that unusable)", async () => {
    const { user } = await runQueryWith({ truncatedByRowLimit: true, warnings: [] })

    await screen.findByRole("dialog", { name: "Not all rows are shown" })
    await user.click(screen.getByRole("button", { name: "Got it" }))

    // Re-run the query; the result is still truncated.
    const callsBefore = mockedRunQuery.mock.calls.length
    await user.click(screen.getByRole("button", { name: /Run Query/ }))
    await waitFor(() => expect(mockedRunQuery.mock.calls.length).toBeGreaterThan(callsBefore))

    expect(screen.queryByRole("dialog", { name: "Not all rows are shown" })).not.toBeInTheDocument()
  })
})
