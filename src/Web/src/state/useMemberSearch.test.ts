import { act, renderHook, waitFor } from "@testing-library/react"
import { beforeEach, describe, expect, it, vi } from "vitest"
import { useMemberSearch } from "./useMemberSearch"
import type { MemberSearchResponse } from "../api/types"

vi.mock("../api/client", () => ({
  searchMembers: vi.fn(),
  ApiError: class ApiError extends Error {},
}))

import { searchMembers } from "../api/client"

const mockedSearchMembers = vi.mocked(searchMembers)

function response(overrides?: Partial<MemberSearchResponse>): MemberSearchResponse {
  return {
    dataType: "string",
    members: [{ key: "Bikes", caption: "Bikes" }],
    hasMore: false,
    ...overrides,
  }
}

beforeEach(() => {
  mockedSearchMembers.mockReset()
})

describe("useMemberSearch", () => {
  it("is idle with no target column selected", () => {
    const { result } = renderHook(() => useMemberSearch("model-1", null))
    expect(result.current.status).toBe("idle")
    expect(result.current.members).toEqual([])
  })

  it("loads the first page immediately when a target column is selected", async () => {
    mockedSearchMembers.mockResolvedValue(response())
    const { result } = renderHook(() => useMemberSearch("model-1", "column::Product::Category"))

    expect(result.current.status).toBe("loading")
    await waitFor(() => expect(result.current.status).toBe("ready"))
    expect(result.current.members).toEqual([{ key: "Bikes", caption: "Bikes" }])
    expect(mockedSearchMembers).toHaveBeenCalledWith("model-1", "column::Product::Category", undefined, 50)
  })

  it("debounces search() before issuing a request with the new text", async () => {
    mockedSearchMembers.mockResolvedValue(response())
    const { result } = renderHook(() => useMemberSearch("model-1", "column::Product::Category"))
    await waitFor(() => expect(result.current.status).toBe("ready"))

    mockedSearchMembers.mockClear()
    mockedSearchMembers.mockResolvedValue(response({ members: [{ key: "Bikes", caption: "Bikes" }] }))

    vi.useFakeTimers()
    try {
      act(() => result.current.search("bik"))
      expect(mockedSearchMembers).not.toHaveBeenCalled()

      await act(async () => {
        await vi.advanceTimersByTimeAsync(300)
      })
    } finally {
      vi.useRealTimers()
    }

    expect(mockedSearchMembers).toHaveBeenCalledWith("model-1", "column::Product::Category", "bik", 50)
  })

  it("loadMore requests a larger page instead of an offset", async () => {
    mockedSearchMembers.mockResolvedValue(response({ hasMore: true }))
    const { result } = renderHook(() => useMemberSearch("model-1", "column::Product::Category"))
    await waitFor(() => expect(result.current.status).toBe("ready"))
    expect(result.current.hasMore).toBe(true)

    mockedSearchMembers.mockClear()
    mockedSearchMembers.mockResolvedValue(response({ hasMore: false }))

    await act(async () => {
      result.current.loadMore()
    })

    expect(mockedSearchMembers).toHaveBeenCalledWith("model-1", "column::Product::Category", undefined, 100)
  })

  it("ignores a stale response after the target column changes again before it resolves", async () => {
    let resolveFirst: (value: MemberSearchResponse) => void = () => {}
    const first = new Promise<MemberSearchResponse>((resolve) => {
      resolveFirst = resolve
    })
    mockedSearchMembers.mockImplementationOnce(() => first)
    mockedSearchMembers.mockResolvedValueOnce(response({ members: [{ key: "Road Bikes", caption: "Road Bikes" }] }))

    const { result, rerender } = renderHook(({ objectId }) => useMemberSearch("model-1", objectId), {
      initialProps: { objectId: "column::Product::Category" as string | null },
    })

    rerender({ objectId: "column::Product::Subcategory" })
    await waitFor(() => expect(result.current.status).toBe("ready"))
    expect(result.current.members).toEqual([{ key: "Road Bikes", caption: "Road Bikes" }])

    await act(async () => {
      resolveFirst(response({ members: [{ key: "Bikes", caption: "Bikes" }] }))
      await Promise.resolve()
    })
    expect(result.current.members).toEqual([{ key: "Road Bikes", caption: "Road Bikes" }])
  })

  it("surfaces an error status on a failed search", async () => {
    mockedSearchMembers.mockRejectedValue(new Error("boom"))
    const { result } = renderHook(() => useMemberSearch("model-1", "column::Product::Category"))
    await waitFor(() => expect(result.current.status).toBe("error"))
    expect(result.current.error).toBeTruthy()
  })
})
