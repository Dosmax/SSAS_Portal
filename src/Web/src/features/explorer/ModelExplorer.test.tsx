import { fireEvent, render, screen, waitFor } from "@testing-library/react"
import userEvent from "@testing-library/user-event"
import { axe } from "jest-axe"
import { beforeEach, describe, expect, it, vi } from "vitest"
import { ModelExplorer } from "./ModelExplorer"
import { buildExplorerIndex } from "../../state/metadataIndex"
import type { MemberSearchResponse, ModelMetadata } from "../../api/types"

vi.mock("../../api/client", () => ({
  searchMembers: vi.fn(),
  ApiError: class ApiError extends Error {},
}))

// Spies on the real useWindowedList implementation (rather than replacing it) so Fix 1 can
// be asserted directly: the flattened FlatRow[] array ModelExplorer hands to the shared
// virtualizer must never contain a "member-search" entry, because a real <input> commonly
// renders taller than the virtualizer's fixed ROW_HEIGHT assumption (see ModelExplorer.tsx
// module doc comment).
vi.mock("./useWindowedList", async (importOriginal) => {
  const actual = await importOriginal<typeof import("./useWindowedList")>()
  return { ...actual, useWindowedList: vi.fn(actual.useWindowedList) }
})

import { searchMembers } from "../../api/client"
import { useWindowedList } from "./useWindowedList"

const mockedSearchMembers = vi.mocked(searchMembers)
const mockedUseWindowedList = vi.mocked(useWindowedList)

function response(overrides?: Partial<MemberSearchResponse>): MemberSearchResponse {
  return {
    dataType: "string",
    members: [
      { key: "Seattle", caption: "Seattle" },
      { key: "Toronto", caption: "Toronto" },
    ],
    hasMore: false,
    ...overrides,
  }
}

function metadataWithOneTable(): ModelMetadata {
  return {
    modelId: "model-1",
    cubeName: "Model",
    retrievedAtUtc: "2026-08-02T00:00:00Z",
    tables: [
      {
        name: "Date",
        isVisible: true,
        columns: [{ name: "CalendarYear", dataType: "Int64", isVisible: true }],
        measures: [],
      },
      {
        name: "Geography",
        isVisible: true,
        columns: [{ name: "City", dataType: "String", isVisible: true }],
        measures: [],
      },
      {
        name: "Sales",
        isVisible: true,
        columns: [],
        measures: [{ name: "Amount", isVisible: true }],
      },
    ],
  }
}

// TASK-0017: Hierarchy/Level.
function metadataWithHierarchy(): ModelMetadata {
  return {
    modelId: "model-1",
    cubeName: "Model",
    retrievedAtUtc: "2026-08-02T00:00:00Z",
    tables: [
      {
        name: "Date",
        isVisible: true,
        columns: [{ name: "CalendarYear", dataType: "Int64", isVisible: true }],
        measures: [],
        hierarchies: [
          {
            name: "Calendar",
            isVisible: true,
            levels: [{ name: "Year", isVisible: true, ordinal: 0, columnName: "CalendarYear", dataType: "Int64" }],
          },
        ],
      },
    ],
  }
}

// Gap 2 (code-reviewer, test-coverage): a table with BOTH a plain column leaf (Geography ->
// City) and a hierarchy level leaf (Date -> Calendar -> Year, same underlying column as
// metadataWithHierarchy's) so a single test can expand a COLUMN's members first, then a
// LEVEL's members, and prove pushMemberRows/isMemberDataCurrent is genuinely one shared code
// path for both row kinds -- not a parallel fork that could silently diverge later.
function metadataWithColumnAndHierarchy(): ModelMetadata {
  return {
    modelId: "model-1",
    cubeName: "Model",
    retrievedAtUtc: "2026-08-02T00:00:00Z",
    tables: [
      {
        name: "Geography",
        isVisible: true,
        columns: [{ name: "City", dataType: "String", isVisible: true }],
        measures: [],
      },
      {
        name: "Date",
        isVisible: true,
        columns: [{ name: "CalendarYear", dataType: "Int64", isVisible: true }],
        measures: [],
        hierarchies: [
          {
            name: "Calendar",
            isVisible: true,
            levels: [{ name: "Year", isVisible: true, ordinal: 0, columnName: "CalendarYear", dataType: "Int64" }],
          },
        ],
      },
    ],
  }
}

function noop() {}

beforeEach(() => {
  mockedSearchMembers.mockReset()
  mockedSearchMembers.mockResolvedValue(response())
  mockedUseWindowedList.mockClear()
})

describe("ModelExplorer", () => {
  it("shows a loading state", () => {
    render(
      <ModelExplorer
        index={null}
        status="loading"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )
    expect(screen.getByText(/Loading metadata/)).toBeInTheDocument()
  })

  it("shows an error state", () => {
    render(
      <ModelExplorer
        index={null}
        status="error"
        errorMessage="MODEL_ACCESS_DENIED"
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )
    expect(screen.getByRole("alert")).toHaveTextContent("MODEL_ACCESS_DENIED")
  })

  it("shows an empty state for a model with no visible objects", () => {
    const index = buildExplorerIndex({ modelId: "model-1", cubeName: "Model", retrievedAtUtc: "now", tables: [] })
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )
    expect(screen.getByText(/No visible objects/)).toBeInTheDocument()
  })
})

describe("ModelExplorer browsing and insertion", () => {
  it("expands a table and inserts a column via Enter (keyboard default insertion)", async () => {
    const user = userEvent.setup()
    const onInsert = vi.fn()
    const index = buildExplorerIndex(metadataWithOneTable())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={onInsert}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    const dateNode = screen.getByRole("treeitem", { name: /Date/ })
    dateNode.focus()
    await user.keyboard("{Enter}")

    const leaf = screen.getByRole("treeitem", { name: /CalendarYear, column, Date/ })
    leaf.focus()
    await user.keyboard("{Enter}")

    expect(onInsert).toHaveBeenCalledWith("rows", "column::Date::CalendarYear")
  })

  it("filters the tree by search text", async () => {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithOneTable())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.type(screen.getByLabelText("Search"), "amount")
    expect(screen.getByRole("treeitem", { name: /Amount, measure, Sales/ })).toBeInTheDocument()
    expect(screen.queryByRole("treeitem", { name: "Date" })).not.toBeInTheDocument()
  })

  it("routes an explorer insertion to onReplace while replace mode is active", async () => {
    const user = userEvent.setup()
    const onInsert = vi.fn()
    const onReplace = vi.fn()
    const index = buildExplorerIndex(metadataWithOneTable())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={onInsert}
        replaceTarget={{ axis: "rows", objectId: "column::Date::CalendarYear" }}
        onReplace={onReplace}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )
    expect(screen.getByText(/Replace mode/)).toBeInTheDocument()

    await user.click(screen.getByRole("treeitem", { name: /Date/ }))
    const leaf = screen.getByRole("treeitem", { name: /CalendarYear, column, Date/ })
    await user.dblClick(leaf)

    expect(onReplace).toHaveBeenCalledWith("column::Date::CalendarYear")
    expect(onInsert).not.toHaveBeenCalled()
  })

  it("has no automated accessibility violations", async () => {
    const index = buildExplorerIndex(metadataWithOneTable())
    const { container } = render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )
    const results = await axe(container, { rules: { region: { enabled: false } } })
    expect(results).toHaveNoViolations()
  })
})

describe("ModelExplorer column member browsing", () => {
  async function renderExpanded(onInsertMember = noop) {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithOneTable())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={onInsertMember}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /Geography/ }))
    const cityLeaf = screen.getByRole("treeitem", { name: /City, column, Geography/ })
    await user.click(screen.getByRole("button", { name: /Expand City values/ }))
    return { user, cityLeaf }
  }

  it("expanding a column fetches and shows its member values via the shared members/search endpoint", async () => {
    await renderExpanded()

    expect(mockedSearchMembers).toHaveBeenCalledWith("model-1", "column::Geography::City", undefined, 50)
    expect(await screen.findByRole("treeitem", { name: /^Seattle/ })).toBeInTheDocument()
    expect(screen.getByRole("treeitem", { name: /^Toronto/ })).toBeInTheDocument()
  })

  it("expanding a column marks the column leaf aria-expanded and gives members aria-level 3", async () => {
    const { cityLeaf } = await renderExpanded()

    await screen.findByRole("treeitem", { name: /^Seattle/ })
    expect(cityLeaf).toHaveAttribute("aria-expanded", "true")
    expect(screen.getByRole("treeitem", { name: /^Seattle/ })).toHaveAttribute("aria-level", "3")
  })

  it("only shows one column's member list at a time; expanding a second collapses the first", async () => {
    const { user } = await renderExpanded()
    await screen.findByRole("treeitem", { name: /^Seattle/ })

    // Expand the Date table too, so a second expandable column leaf (CalendarYear) is
    // visible alongside the already-expanded Geography::City.
    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))

    mockedSearchMembers.mockResolvedValueOnce(
      response({ members: [{ key: "2020", caption: "2020" }, { key: "2021", caption: "2021" }] }),
    )
    await user.click(screen.getByRole("button", { name: /Expand CalendarYear values/ }))

    await screen.findByRole("treeitem", { name: /^2020/ })
    expect(screen.queryByRole("treeitem", { name: /^Seattle/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("treeitem", { name: /^Toronto/ })).not.toBeInTheDocument()
  })

  it("selecting a member not yet filtered calls onInsertMember", async () => {
    const onInsertMember = vi.fn()
    const { user } = await renderExpanded(onInsertMember)

    const seattle = await screen.findByRole("treeitem", { name: /^Seattle/ })
    await user.dblClick(seattle)

    expect(onInsertMember).toHaveBeenCalledWith(
      "column::Geography::City",
      { key: "Seattle", caption: "Seattle" },
      "string",
    )
  })

  it("selecting a member via Enter also calls onInsertMember", async () => {
    const onInsertMember = vi.fn()
    const { user } = await renderExpanded(onInsertMember)

    const seattle = await screen.findByRole("treeitem", { name: /^Seattle/ })
    seattle.focus()
    await user.keyboard("{Enter}")

    expect(onInsertMember).toHaveBeenCalledWith(
      "column::Geography::City",
      { key: "Seattle", caption: "Seattle" },
      "string",
    )
  })

  it("a member row is draggable and carries objectId/member/dataType on the member MIME type", async () => {
    await renderExpanded()

    const seattle = await screen.findByRole("treeitem", { name: /^Seattle/ })
    expect(seattle).toHaveAttribute("draggable", "true")

    const setData = vi.fn()
    fireEvent.dragStart(seattle, { dataTransfer: { setData, effectAllowed: "" } })

    expect(setData).toHaveBeenCalledWith(
      "application/x-ssas-member",
      JSON.stringify({ objectId: "column::Geography::City", member: { key: "Seattle", caption: "Seattle" }, dataType: "string" }),
    )
  })

  it("keyboard ArrowRight/ArrowLeft expands and collapses a column leaf's member list, same as table nodes", async () => {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithOneTable())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /Geography/ }))
    const cityLeaf = screen.getByRole("treeitem", { name: /City, column, Geography/ })
    cityLeaf.focus()
    await user.keyboard("{ArrowRight}")

    expect(await screen.findByRole("treeitem", { name: /^Seattle/ })).toBeInTheDocument()
    expect(cityLeaf).toHaveAttribute("aria-expanded", "true")

    cityLeaf.focus()
    await user.keyboard("{ArrowLeft}")

    expect(screen.queryByRole("treeitem", { name: /^Seattle/ })).not.toBeInTheDocument()
    expect(cityLeaf).toHaveAttribute("aria-expanded", "false")
  })

  it("does not offer member expansion for a measure leaf", async () => {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithOneTable())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /Sales/ }))
    expect(screen.queryByRole("button", { name: /Expand Amount values/ })).not.toBeInTheDocument()
  })

  it("the inline search input filters the expanded column's member results", async () => {
    const { user } = await renderExpanded()
    await screen.findByRole("treeitem", { name: /^Seattle/ })

    mockedSearchMembers.mockResolvedValueOnce(response({ members: [{ key: "Toronto", caption: "Toronto" }] }))
    await user.type(screen.getByLabelText("Search City values"), "tor")

    await waitFor(() => {
      expect(mockedSearchMembers).toHaveBeenLastCalledWith("model-1", "column::Geography::City", "tor", 50)
    })
    await waitFor(() => {
      expect(screen.queryByRole("treeitem", { name: /^Seattle/ })).not.toBeInTheDocument()
    })
    expect(screen.getByRole("treeitem", { name: /^Toronto/ })).toBeInTheDocument()
  })

  it("shows a load more row when more results are available", async () => {
    mockedSearchMembers.mockResolvedValueOnce(
      response({ members: [{ key: "Seattle", caption: "Seattle" }], hasMore: true }),
    )
    await renderExpanded()

    expect(await screen.findByRole("button", { name: "Load more" })).toBeInTheDocument()
  })

  it("has no automated accessibility violations with a column's members expanded", async () => {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithOneTable())
    const { container } = render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /Geography/ }))
    await user.click(screen.getByRole("button", { name: /Expand City values/ }))
    await screen.findByRole("treeitem", { name: /^Seattle/ })

    const results = await axe(container, { rules: { region: { enabled: false } } })
    expect(results).toHaveNoViolations()
  })

  // Fix 1: the member-search <input> row must never be handed to the shared
  // useWindowedList virtualizer, which assumes every item is exactly ROW_HEIGHT tall -- a
  // real <input> commonly renders taller than that due to browser UA padding/border.
  it("does not include the member-search input row in the flattened array handed to useWindowedList", async () => {
    await renderExpanded()
    await screen.findByRole("treeitem", { name: /^Seattle/ })

    expect(mockedUseWindowedList).toHaveBeenCalled()
    const lastCallRows = mockedUseWindowedList.mock.calls[mockedUseWindowedList.mock.calls.length - 1][0] as ReadonlyArray<{
      readonly kind: string
    }>
    expect(lastCallRows.some((row) => row.kind === "member-search")).toBe(false)
    // Sanity: the actual (bounded, growable) member rows are still windowed as expected.
    expect(lastCallRows.filter((row) => row.kind === "member")).toHaveLength(2)

    // The search input itself still renders, just outside the windowed rows array.
    expect(screen.getByLabelText("Search City values")).toBeInTheDocument()
  })

  // Fix 2: member-status/member-capped rows are plain, non-interactive <div>s with no
  // tabIndex/ref -- arrow-key focus must skip over them rather than getting stuck trying to
  // .focus() an unreachable target.
  it("ArrowDown from the row above an inert status row skips it and lands on the next focusable row", async () => {
    mockedSearchMembers.mockResolvedValueOnce(response({ members: [] }))
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithOneTable())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /Geography/ }))
    const cityLeaf = screen.getByRole("treeitem", { name: /City, column, Geography/ })
    await user.click(screen.getByRole("button", { name: /Expand City values/ }))
    await screen.findByText(/No matching values/)

    // Geography::City is the only column in Geography, so the row directly after the
    // inert "No matching values." status row is the next table, Sales.
    cityLeaf.focus()
    await user.keyboard("{ArrowDown}")

    expect(screen.getByRole("treeitem", { name: /^Sales$/ })).toHaveFocus()

    // Pressing ArrowDown again should not get stuck recomputing the same unreachable
    // target -- it should keep moving through the (now-focusable) tree.
    await user.keyboard("{ArrowUp}")
    expect(cityLeaf).toHaveFocus()
  })

  // Fix 3: switching the expanded column must never render the previous column's captions
  // under the newly-expanded column's header, not even for a single paint. useMemberSearch
  // resets its status/members via a passive effect that only commits one render AFTER the
  // target column changes, so a naive `findByRole` (which retries, well past that render)
  // can't catch this. This test instead dispatches the toggle as a raw DOM event (bypassing
  // user-event's act()-wrapped helper, which flushes updates AND their resulting effects
  // together) and awaits exactly one microtask tick -- enough for React's batched update
  // from the click to render and commit, but before the scheduler gets a chance to run the
  // (macrotask-scheduled) passive effect that would otherwise paper over the stale render.
  it("never shows the previous column's members under the newly-expanded column, even for one paint", async () => {
    const { user } = await renderExpanded()
    await screen.findByRole("treeitem", { name: /^Seattle/ })

    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))

    let resolveCalendarYear: (value: MemberSearchResponse) => void = () => {}
    mockedSearchMembers.mockImplementationOnce(
      () =>
        new Promise<MemberSearchResponse>((resolve) => {
          resolveCalendarYear = resolve
        }),
    )

    const expandCalendarYearButton = screen.getByRole("button", { name: /Expand CalendarYear values/ })
    expandCalendarYearButton.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true }))
    await Promise.resolve()

    expect(screen.queryByRole("treeitem", { name: /^Seattle/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("treeitem", { name: /^Toronto/ })).not.toBeInTheDocument()

    await waitFor(() =>
      expect(mockedSearchMembers).toHaveBeenLastCalledWith("model-1", "column::Date::CalendarYear", undefined, 50),
    )
    resolveCalendarYear({ dataType: "string", members: [{ key: "2020", caption: "2020" }], hasMore: false })
    expect(await screen.findByRole("treeitem", { name: /^2020/ })).toBeInTheDocument()
  })

  // Gap 2 (code-reviewer, test-coverage): the same fix as above, but crossing kinds -- a
  // COLUMN's expanded members first, then a LEVEL's. isMemberDataCurrent/pushMemberRows must
  // not show the previous column's stale members under the newly-expanded level, not even
  // for one paint. Structure/assertions mirror the column-to-column test above exactly.
  it("never shows the previous column's members under a newly-expanded LEVEL, even for one paint", async () => {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithColumnAndHierarchy())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /^Geography$/ }))
    await user.click(screen.getByRole("button", { name: /Expand City values/ }))
    await screen.findByRole("treeitem", { name: /^Seattle/ })

    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /Calendar, hierarchy/ }))

    let resolveYear: (value: MemberSearchResponse) => void = () => {}
    mockedSearchMembers.mockImplementationOnce(
      () =>
        new Promise<MemberSearchResponse>((resolve) => {
          resolveYear = resolve
        }),
    )

    const expandYearButton = screen.getByRole("button", { name: /Expand Year values/ })
    expandYearButton.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true }))
    await Promise.resolve()

    expect(screen.queryByRole("treeitem", { name: /^Seattle/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("treeitem", { name: /^Toronto/ })).not.toBeInTheDocument()

    await waitFor(() =>
      expect(mockedSearchMembers).toHaveBeenLastCalledWith("model-1", "level::Date::Calendar::Year", undefined, 50),
    )
    resolveYear({ dataType: "string", members: [{ key: "2020", caption: "2020" }], hasMore: false })
    expect(await screen.findByRole("treeitem", { name: /^2020/ })).toBeInTheDocument()
  })
})

// TASK-0017: Hierarchy/Level.
describe("ModelExplorer hierarchy and level browsing", () => {
  it("expands a table to reveal its Hierarchies, then expands a hierarchy to reveal its levels", async () => {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithHierarchy())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    const hierarchyRow = screen.getByRole("treeitem", { name: /Calendar, hierarchy/ })
    expect(hierarchyRow).toHaveAttribute("aria-level", "2")
    expect(hierarchyRow).toHaveAttribute("aria-expanded", "false")
    expect(screen.queryByRole("treeitem", { name: /Year, level, Calendar/ })).not.toBeInTheDocument()

    await user.click(hierarchyRow)

    const levelRow = screen.getByRole("treeitem", { name: /Year, level, Calendar/ })
    expect(hierarchyRow).toHaveAttribute("aria-expanded", "true")
    expect(levelRow).toHaveAttribute("aria-level", "3")
  })

  it("keyboard ArrowRight/ArrowLeft expands and collapses a hierarchy, same as table nodes", async () => {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithHierarchy())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    const hierarchyRow = screen.getByRole("treeitem", { name: /Calendar, hierarchy/ })
    hierarchyRow.focus()
    await user.keyboard("{ArrowRight}")
    expect(screen.getByRole("treeitem", { name: /Year, level, Calendar/ })).toBeInTheDocument()

    hierarchyRow.focus()
    await user.keyboard("{ArrowLeft}")
    expect(screen.queryByRole("treeitem", { name: /Year, level, Calendar/ })).not.toBeInTheDocument()
  })

  it("inserts a level via Enter into Rows by default, using its own level:: object ID", async () => {
    const user = userEvent.setup()
    const onInsert = vi.fn()
    const index = buildExplorerIndex(metadataWithHierarchy())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={onInsert}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /Calendar, hierarchy/ }))
    const levelLeaf = screen.getByRole("treeitem", { name: /Year, level, Calendar/ })
    levelLeaf.focus()
    await user.keyboard("{Enter}")

    expect(onInsert).toHaveBeenCalledWith("rows", "level::Date::Calendar::Year")
  })

  it("expanding a level's member browsing fetches values by the level's OWN object ID (TASK-0023)", async () => {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithHierarchy())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /Calendar, hierarchy/ }))
    await user.click(screen.getByRole("button", { name: /Expand Year values/ }))

    // The physical column name never leaves the server since TASK-0023: the browser asks
    // for the level, and ColumnAuthorization resolves it to the underlying column there.
    expect(mockedSearchMembers).toHaveBeenCalledWith("model-1", "level::Date::Calendar::Year", undefined, 50)
    expect(await screen.findByRole("treeitem", { name: /^Seattle/ })).toBeInTheDocument()
  })

  it("selecting a level's member calls onInsertMember with the level's own object ID", async () => {
    const user = userEvent.setup()
    const onInsertMember = vi.fn()
    const index = buildExplorerIndex(metadataWithHierarchy())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={onInsertMember}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /Calendar, hierarchy/ }))
    await user.click(screen.getByRole("button", { name: /Expand Year values/ }))

    const seattle = await screen.findByRole("treeitem", { name: /^Seattle/ })
    await user.dblClick(seattle)

    // A level filters as a level. AnalysisValidator already authorizes that identifier, so
    // the filter no longer has to be re-keyed to a physical column the browser guessed.
    expect(onInsertMember).toHaveBeenCalledWith(
      "level::Date::Calendar::Year",
      { key: "Seattle", caption: "Seattle" },
      "string",
    )
  })

  it("a level's own member list is aria-level 4 (one deeper than a column's aria-level 3)", async () => {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithHierarchy())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /Calendar, hierarchy/ }))
    await user.click(screen.getByRole("button", { name: /Expand Year values/ }))

    const seattle = await screen.findByRole("treeitem", { name: /^Seattle/ })
    expect(seattle).toHaveAttribute("aria-level", "4")
  })

  it("has no automated accessibility violations with a hierarchy and its level's members expanded", async () => {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithHierarchy())
    const { container } = render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )

    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /Calendar, hierarchy/ }))
    await user.click(screen.getByRole("button", { name: /Expand Year values/ }))
    await screen.findByRole("treeitem", { name: /^Seattle/ })

    const results = await axe(container, { rules: { region: { enabled: false } } })
    expect(results).toHaveNoViolations()
  })
})

// Multi-selection (Ctrl/Cmd+click, Shift+click range, Space, Shift+Arrow) and batch drag.
// Contract: docs/ux/INTERACTIONS.md "Model Explorer".
describe("ModelExplorer multi-selection", () => {
  function metadataWithFourColumns(): ModelMetadata {
    return {
      modelId: "model-1",
      cubeName: "Model",
      retrievedAtUtc: "2026-08-02T00:00:00Z",
      tables: [
        {
          name: "Geography",
          isVisible: true,
          columns: [
            { name: "City", dataType: "String", isVisible: true },
            { name: "Country", dataType: "String", isVisible: true },
            { name: "PostalCode", dataType: "String", isVisible: true },
            { name: "Region", dataType: "String", isVisible: true },
          ],
          measures: [],
        },
      ],
    }
  }

  async function renderTree(props?: Partial<React.ComponentProps<typeof ModelExplorer>>) {
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithFourColumns())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
        {...props}
      />,
    )
    await user.click(screen.getByRole("treeitem", { name: /^Geography$/ }))
    return { user }
  }

  const leafNamed = (name: string) => screen.getByRole("treeitem", { name: new RegExp(`^${name}, column`) })

  it("Ctrl+click adds a second row to the selection instead of replacing it", async () => {
    const { user } = await renderTree()

    await user.click(leafNamed("City"))
    await user.keyboard("{Control>}")
    await user.click(leafNamed("PostalCode"))
    await user.keyboard("{/Control}")

    expect(leafNamed("City")).toHaveAttribute("aria-selected", "true")
    expect(leafNamed("PostalCode")).toHaveAttribute("aria-selected", "true")
    expect(leafNamed("Country")).toHaveAttribute("aria-selected", "false")
    expect(screen.getByRole("status")).toHaveTextContent("2 selected")
  })

  it("Shift+click selects the whole contiguous range between the anchor and the clicked row", async () => {
    const { user } = await renderTree()

    await user.click(leafNamed("City"))
    await user.keyboard("{Shift>}")
    await user.click(leafNamed("PostalCode"))
    await user.keyboard("{/Shift}")

    // City -> Country -> PostalCode inclusive; Region is past the range.
    expect(leafNamed("City")).toHaveAttribute("aria-selected", "true")
    expect(leafNamed("Country")).toHaveAttribute("aria-selected", "true")
    expect(leafNamed("PostalCode")).toHaveAttribute("aria-selected", "true")
    expect(leafNamed("Region")).toHaveAttribute("aria-selected", "false")
    expect(screen.getByRole("status")).toHaveTextContent("3 selected")
  })

  it("a plain click after a multi-selection collapses it back to the single clicked row", async () => {
    const { user } = await renderTree()

    await user.click(leafNamed("City"))
    await user.keyboard("{Control>}")
    await user.click(leafNamed("Country"))
    await user.keyboard("{/Control}")
    await user.click(leafNamed("Region"))

    expect(leafNamed("City")).toHaveAttribute("aria-selected", "false")
    expect(leafNamed("Country")).toHaveAttribute("aria-selected", "false")
    expect(leafNamed("Region")).toHaveAttribute("aria-selected", "true")
  })

  it("Space toggles selection and Escape clears it (keyboard equivalent of Ctrl+click)", async () => {
    const { user } = await renderTree()

    leafNamed("City").focus()
    await user.keyboard(" ")
    leafNamed("Country").focus()
    await user.keyboard(" ")
    expect(screen.getByRole("status")).toHaveTextContent("2 selected")

    // Space again on an already-selected row removes it. The bar is a MULTI-selection
    // affordance, so at one row it goes away and aria-selected is the state to assert.
    await user.keyboard(" ")
    expect(screen.queryByRole("status")).not.toBeInTheDocument()
    expect(leafNamed("Country")).toHaveAttribute("aria-selected", "false")
    expect(leafNamed("City")).toHaveAttribute("aria-selected", "true")

    await user.keyboard("{Escape}")
    expect(screen.queryByRole("status")).not.toBeInTheDocument()
    expect(leafNamed("City")).toHaveAttribute("aria-selected", "false")
  })

  it("Shift+ArrowDown extends the selection while moving focus (keyboard range)", async () => {
    const { user } = await renderTree()

    leafNamed("City").focus()
    await user.keyboard("{Shift>}{ArrowDown}{/Shift}")

    expect(leafNamed("City")).toHaveAttribute("aria-selected", "true")
    expect(leafNamed("Country")).toHaveAttribute("aria-selected", "true")
    expect(screen.getByRole("status")).toHaveTextContent("2 selected")
  })

  it("the selection bar's Add inserts every selected object in one call, at each object's default axis", async () => {
    const onInsertMany = vi.fn()
    const { user } = await renderTree({ onInsertMany })

    await user.click(leafNamed("City"))
    await user.keyboard("{Control>}")
    await user.click(leafNamed("Region"))
    await user.keyboard("{/Control}")
    await user.click(screen.getByRole("button", { name: "Add" }))

    expect(onInsertMany).toHaveBeenCalledTimes(1)
    expect(onInsertMany).toHaveBeenCalledWith([
      { axis: "rows", objectId: "column::Geography::City" },
      { axis: "rows", objectId: "column::Geography::Region" },
    ])
    // Acting on the selection clears it, so the same batch cannot be added twice by accident.
    expect(screen.queryByRole("status")).not.toBeInTheDocument()
  })

  it("dragging a row that is part of a multi-selection carries the whole selection on the batch MIME type", async () => {
    const { user } = await renderTree()

    await user.click(leafNamed("City"))
    await user.keyboard("{Control>}")
    await user.click(leafNamed("Region"))
    await user.keyboard("{/Control}")

    const setData = vi.fn()
    fireEvent.dragStart(leafNamed("City"), { dataTransfer: { setData, effectAllowed: "" } })

    // The single-item payload is still written, so a drop target that only understands
    // the single format keeps working.
    expect(setData).toHaveBeenCalledWith(
      "application/x-ssas-object",
      JSON.stringify({ objectId: "column::Geography::City", kind: "column" }),
    )
    expect(setData).toHaveBeenCalledWith(
      "application/x-ssas-object-batch",
      JSON.stringify([
        { objectId: "column::Geography::City", kind: "column" },
        { objectId: "column::Geography::Region", kind: "column" },
      ]),
    )
  })

  it("dragging a row OUTSIDE the current selection drops only that row, and makes it the selection", async () => {
    const { user } = await renderTree()

    await user.click(leafNamed("City"))
    await user.keyboard("{Control>}")
    await user.click(leafNamed("Country"))
    await user.keyboard("{/Control}")

    const setData = vi.fn()
    fireEvent.dragStart(leafNamed("Region"), { dataTransfer: { setData, effectAllowed: "" } })

    expect(setData).toHaveBeenCalledTimes(1)
    expect(setData).toHaveBeenCalledWith(
      "application/x-ssas-object",
      JSON.stringify({ objectId: "column::Geography::Region", kind: "column" }),
    )
    expect(leafNamed("Region")).toHaveAttribute("aria-selected", "true")
    expect(leafNamed("City")).toHaveAttribute("aria-selected", "false")
  })

  it("collapsing a table drops its now-hidden rows from the selection", async () => {
    const { user } = await renderTree()

    await user.click(leafNamed("City"))
    await user.keyboard("{Control>}")
    await user.click(leafNamed("Country"))
    await user.keyboard("{/Control}")
    expect(screen.getByRole("status")).toHaveTextContent("2 selected")

    await user.click(screen.getByRole("treeitem", { name: /^Geography$/ }))

    expect(screen.queryByRole("status")).not.toBeInTheDocument()
  })
})

describe("ModelExplorer member multi-selection", () => {
  it("Shift+click over member values selects the range and adds them all in one call", async () => {
    mockedSearchMembers.mockResolvedValue({
      dataType: "string",
      members: [
        { key: "AU", caption: "AU" },
        { key: "CA", caption: "CA" },
        { key: "DE", caption: "DE" },
        { key: "FR", caption: "FR" },
      ],
      hasMore: false,
    })
    const onInsertMembers = vi.fn()
    const user = userEvent.setup()
    const index = buildExplorerIndex(metadataWithOneTable())
    render(
      <ModelExplorer
        index={index}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
        onInsertMembers={onInsertMembers}
      />,
    )
    await user.click(screen.getByRole("treeitem", { name: /Geography/ }))
    await user.click(screen.getByRole("button", { name: /Expand City values/ }))
    await screen.findByRole("treeitem", { name: /^AU/ })

    await user.click(screen.getByRole("treeitem", { name: /^AU/ }))
    await user.keyboard("{Shift>}")
    await user.click(screen.getByRole("treeitem", { name: /^DE/ }))
    await user.keyboard("{/Shift}")

    expect(screen.getByRole("status")).toHaveTextContent("3 selected")
    await user.click(screen.getByRole("button", { name: "Add to Context Filters" }))

    expect(onInsertMembers).toHaveBeenCalledTimes(1)
    expect(onInsertMembers).toHaveBeenCalledWith(
      "column::Geography::City",
      [
        { key: "AU", caption: "AU" },
        { key: "CA", caption: "CA" },
        { key: "DE", caption: "DE" },
      ],
      "string",
    )
  })
})

// Kind filter chips. Complements the free-text search: search answers "where is field X",
// this answers "show me only the measures". Contract: docs/ux/INTERACTIONS.md.
describe("ModelExplorer kind filter", () => {
  function renderTree() {
    const user = userEvent.setup()
    render(
      <ModelExplorer
        index={buildExplorerIndex(metadataWithOneTable())}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )
    return { user }
  }

  it("defaults to All, with every kind reachable", async () => {
    const { user } = renderTree()
    expect(screen.getByRole("radio", { name: "All" })).toHaveAttribute("aria-checked", "true")

    await user.click(screen.getByRole("treeitem", { name: /^Sales$/ }))
    expect(screen.getByRole("treeitem", { name: /Amount, measure/ })).toBeInTheDocument()
  })

  it("Measures hides every column and auto-expands the tables that still have content", async () => {
    const { user } = renderTree()
    await user.click(screen.getByRole("radio", { name: "Measures" }))

    expect(screen.getByRole("radio", { name: "Measures" })).toHaveAttribute("aria-checked", "true")
    // Sales keeps its measure, and does not need a manual expand click.
    expect(screen.getByRole("treeitem", { name: /Amount, measure/ })).toBeInTheDocument()
    // Column leaves are gone, and so are the tables left with nothing to show.
    expect(screen.queryByRole("treeitem", { name: /CalendarYear, column/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("treeitem", { name: /^Date$/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("treeitem", { name: /^Geography$/ })).not.toBeInTheDocument()
  })

  it("Columns hides measures, and switching back to All restores everything", async () => {
    const { user } = renderTree()
    await user.click(screen.getByRole("radio", { name: "Columns" }))

    expect(screen.getByRole("treeitem", { name: /CalendarYear, column/ })).toBeInTheDocument()
    expect(screen.queryByRole("treeitem", { name: /Amount, measure/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("treeitem", { name: /^Sales$/ })).not.toBeInTheDocument()

    await user.click(screen.getByRole("radio", { name: "All" }))
    expect(screen.getByRole("treeitem", { name: /^Sales$/ })).toBeInTheDocument()
  })

  it("the kind filter composes with the search box rather than overriding it", async () => {
    const { user } = renderTree()
    await user.click(screen.getByRole("radio", { name: "Columns" }))
    await user.type(screen.getByLabelText("Search"), "CalendarYear")

    expect(screen.getByRole("treeitem", { name: /CalendarYear, column/ })).toBeInTheDocument()
    expect(screen.queryByRole("treeitem", { name: /City, column/ })).not.toBeInTheDocument()
  })
})

// Regression guard for the multi-selection work. The selection UI must never disturb the
// pre-existing single-object gestures: showing the selection bar for ONE selected row
// pushed every tree row down by the bar's height between the two clicks of a
// double-click, so the second click landed on a different element, the browser never
// completed a dblclick, and double-click insertion silently stopped working entirely.
describe("ModelExplorer selection does not break single-object gestures", () => {
  function renderTree(onInsert = noop) {
    const user = userEvent.setup()
    render(
      <ModelExplorer
        index={buildExplorerIndex(metadataWithOneTable())}
        status="ready"
        errorMessage={null}
        onInsert={onInsert}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
      />,
    )
    return { user }
  }

  it("plain double-click still inserts the field, with the row selected but no bar shown", async () => {
    const onInsert = vi.fn()
    const { user } = renderTree(onInsert)
    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))

    const leaf = screen.getByRole("treeitem", { name: /CalendarYear, column/ })
    await user.dblClick(leaf)

    expect(onInsert).toHaveBeenCalledWith("rows", "column::Date::CalendarYear")
    expect(leaf).toHaveAttribute("aria-selected", "true")
  })

  it("selecting a single row shows no selection bar, so nothing shifts above the tree", async () => {
    const { user } = renderTree()
    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))
    await user.click(screen.getByRole("treeitem", { name: /CalendarYear, column/ }))

    expect(screen.getByRole("treeitem", { name: /CalendarYear, column/ })).toHaveAttribute("aria-selected", "true")
    expect(screen.queryByRole("status")).not.toBeInTheDocument()
    expect(screen.queryByRole("button", { name: "Add" })).not.toBeInTheDocument()
  })

  it("Enter on a single selected row still inserts just that row", async () => {
    const onInsert = vi.fn()
    const { user } = renderTree(onInsert)
    await user.click(screen.getByRole("treeitem", { name: /^Date$/ }))

    const leaf = screen.getByRole("treeitem", { name: /CalendarYear, column/ })
    await user.click(leaf)
    leaf.focus()
    await user.keyboard("{Enter}")

    expect(onInsert).toHaveBeenCalledTimes(1)
    expect(onInsert).toHaveBeenCalledWith("rows", "column::Date::CalendarYear")
  })
})

// Dragging a whole hierarchy onto Rows/Columns instead of picking its levels one by one.
// The hierarchy node used to be a pure container (expand/collapse only), which forced the
// level-at-a-time workflow this covers the fix for.
describe("ModelExplorer whole-hierarchy insert", () => {
  // Three levels, deliberately declared out of ordinal order in `levels` so a test can
  // prove the insert preserves the hierarchy's own level order rather than reordering.
  function metadataWithDeepHierarchy(): ModelMetadata {
    return {
      modelId: "model-1",
      cubeName: "Model",
      retrievedAtUtc: "2026-08-02T00:00:00Z",
      tables: [
        {
          name: "Geography",
          isVisible: true,
          columns: [
            { name: "CountryName", dataType: "String", isVisible: true },
            { name: "StateName", dataType: "String", isVisible: true },
            { name: "CityName", dataType: "String", isVisible: true },
          ],
          measures: [],
          hierarchies: [
            {
              name: "Geo",
              isVisible: true,
              levels: [
                { name: "Country", isVisible: true, ordinal: 0, columnName: "CountryName", dataType: "String" },
                { name: "State", isVisible: true, ordinal: 1, columnName: "StateName", dataType: "String" },
                { name: "City", isVisible: true, ordinal: 2, columnName: "CityName", dataType: "String" },
              ],
            },
          ],
        },
      ],
    }
  }

  const EXPECTED_LEVEL_IDS = [
    "level::Geography::Geo::Country",
    "level::Geography::Geo::State",
    "level::Geography::Geo::City",
  ]

  async function renderWithHierarchy(props?: Partial<React.ComponentProps<typeof ModelExplorer>>) {
    const user = userEvent.setup()
    render(
      <ModelExplorer
        index={buildExplorerIndex(metadataWithDeepHierarchy())}
        status="ready"
        errorMessage={null}
        onInsert={noop}
        replaceTarget={null}
        onReplace={noop}
        onCancelReplace={noop}
        onDescribe={noop}
        onInsertMember={noop}
        {...props}
      />,
    )
    await user.click(screen.getByRole("treeitem", { name: /^Geography$/ }))
    return { user, hierarchyRow: screen.getByRole("treeitem", { name: /Geo, hierarchy/ }) }
  }

  it("drags the whole hierarchy as one payload, levels outermost first", async () => {
    const { hierarchyRow } = await renderWithHierarchy()

    const setData = vi.fn()
    fireEvent.dragStart(hierarchyRow, { dataTransfer: { setData, effectAllowed: "" } })

    expect(setData).toHaveBeenCalledTimes(1)
    expect(setData).toHaveBeenCalledWith(
      "application/x-ssas-hierarchy",
      JSON.stringify({ caption: "Geo", objectIds: EXPECTED_LEVEL_IDS }),
    )
  })

  it("states the level count in the row's accessible name, not only in the count badge", async () => {
    const { hierarchyRow } = await renderWithHierarchy()
    expect(hierarchyRow).toHaveAccessibleName(/Geo, hierarchy, 3 levels, Geography/)
  })

  it("offers the same insert without a pointer, via the row's own menu", async () => {
    const onInsertHierarchy = vi.fn()
    const { user } = await renderWithHierarchy({ onInsertHierarchy })

    await user.click(screen.getByRole("button", { name: /Actions for Geo hierarchy/ }))
    await user.click(screen.getByRole("menuitem", { name: "Add all 3 levels to Columns" }))

    expect(onInsertHierarchy).toHaveBeenCalledTimes(1)
    expect(onInsertHierarchy).toHaveBeenCalledWith("columns", { caption: "Geo", objectIds: EXPECTED_LEVEL_IDS })
  })

  it("offers Rows and Columns only -- a drill path is not a filter", async () => {
    const { user } = await renderWithHierarchy({ onInsertHierarchy: vi.fn() })

    await user.click(screen.getByRole("button", { name: /Actions for Geo hierarchy/ }))

    expect(screen.getByRole("menuitem", { name: "Add all 3 levels to Rows" })).toBeInTheDocument()
    expect(screen.getByRole("menuitem", { name: "Add all 3 levels to Columns" })).toBeInTheDocument()
    expect(screen.queryByRole("menuitem", { name: /Context Filters/ })).not.toBeInTheDocument()
    expect(screen.queryByRole("menuitem", { name: /Measures/ })).not.toBeInTheDocument()
  })

  it("falls back to a plain batch insert when no hierarchy handler is wired", async () => {
    const onInsertMany = vi.fn()
    const { user } = await renderWithHierarchy({ onInsertMany })

    await user.click(screen.getByRole("button", { name: /Actions for Geo hierarchy/ }))
    await user.click(screen.getByRole("menuitem", { name: "Add all 3 levels to Rows" }))

    expect(onInsertMany).toHaveBeenCalledWith(EXPECTED_LEVEL_IDS.map((objectId) => ({ axis: "rows", objectId })))
  })

  it("still expands and collapses on click, so the row keeps its container behavior", async () => {
    const { user, hierarchyRow } = await renderWithHierarchy()

    expect(hierarchyRow).toHaveAttribute("aria-expanded", "false")
    await user.click(hierarchyRow)
    expect(hierarchyRow).toHaveAttribute("aria-expanded", "true")
    expect(screen.getByRole("treeitem", { name: /Country, level, Geo/ })).toBeInTheDocument()
  })

  it("opening the row menu does not also toggle the hierarchy", async () => {
    const { user, hierarchyRow } = await renderWithHierarchy({ onInsertHierarchy: vi.fn() })

    await user.click(screen.getByRole("button", { name: /Actions for Geo hierarchy/ }))

    expect(hierarchyRow).toHaveAttribute("aria-expanded", "false")
  })
})
