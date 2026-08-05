import { act, renderHook } from "@testing-library/react"
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest"
import { useAnalysisQuery } from "./useAnalysisQuery"
import { createEmptyDefinition, type AnalysisDefinition } from "./analysisState"
import type { QueryResult } from "../api/types"

vi.mock("../api/client", () => ({
  runQuery: vi.fn(),
  cancelQuery: vi.fn().mockResolvedValue(undefined),
  ApiError: class ApiError extends Error {},
}))

import { cancelQuery, runQuery } from "../api/client"

const mockedRunQuery = vi.mocked(runQuery)
const mockedCancelQuery = vi.mocked(cancelQuery)

function queryableDefinition(overrides?: Partial<AnalysisDefinition>): AnalysisDefinition {
  const base = createEmptyDefinition("model-1")
  return {
    ...base,
    rows: [{ objectId: "column::Product::Category", insertion: "without-details" }],
    measures: [{ objectId: "measure::Sales::Total", insertion: "without-details" }],
    ...overrides,
  }
}

function resultFor(stateRevision: number): QueryResult {
  return {
    stateRevision,
    correlationId: "corr-1",
    modelId: "model-1",
    fingerprint: "fp",
    elapsed: "00:00:00.0100000",
    rowFields: [],
    columnFields: [],
    measures: [],
    rowAxis: [],
    columnAxis: [],
    cells: [],
    warnings: [],
    truncatedByRowLimit: false,
    truncatedByCellLimit: false,
  }
}

beforeEach(() => {
  vi.useFakeTimers()
  mockedRunQuery.mockReset()
  mockedCancelQuery.mockReset().mockResolvedValue(undefined)
})

afterEach(() => {
  vi.useRealTimers()
})

describe("useAnalysisQuery", () => {
  it("is idle when the definition has no measures or rows/columns", () => {
    const { result } = renderHook(() => useAnalysisQuery(createEmptyDefinition("model-1")))
    expect(result.current.status).toBe("idle")
    expect(mockedRunQuery).not.toHaveBeenCalled()
  })

  it("auto-runs after the debounce delay for a queryable definition", async () => {
    mockedRunQuery.mockResolvedValue(resultFor(1))
    const { result } = renderHook(() => useAnalysisQuery(queryableDefinition()))

    expect(result.current.status).toBe("idle")

    act(() => {
      vi.advanceTimersByTime(300)
    })

    await vi.waitFor(() => expect(result.current.status).toBe("ready"))
    expect(mockedRunQuery).toHaveBeenCalledTimes(1)
    expect(result.current.result?.stateRevision).toBe(1)
  })

  it("does not run before the debounce delay elapses", () => {
    mockedRunQuery.mockResolvedValue(resultFor(1))
    renderHook(() => useAnalysisQuery(queryableDefinition()))

    act(() => {
      vi.advanceTimersByTime(200)
    })

    expect(mockedRunQuery).not.toHaveBeenCalled()
  })

  it("collapses rapid successive definition changes into a single debounced run", async () => {
    mockedRunQuery.mockResolvedValue(resultFor(1))
    const { rerender } = renderHook(({ def }) => useAnalysisQuery(def), {
      initialProps: { def: queryableDefinition() },
    })

    act(() => {
      vi.advanceTimersByTime(100)
    })
    rerender({ def: queryableDefinition({ suppression: { blankRows: false, blankColumns: true, zeroRows: false, zeroColumns: false } }) })
    act(() => {
      vi.advanceTimersByTime(100)
    })
    rerender({ def: queryableDefinition({ suppression: { blankRows: false, blankColumns: false, zeroRows: true, zeroColumns: false } }) })

    act(() => {
      vi.advanceTimersByTime(300)
    })

    await vi.waitFor(() => expect(mockedRunQuery).toHaveBeenCalledTimes(1))
  })

  it("runNow triggers immediately, bypassing the debounce", async () => {
    mockedRunQuery.mockResolvedValue(resultFor(1))
    const { result } = renderHook(() => useAnalysisQuery(queryableDefinition()))

    act(() => {
      result.current.runNow()
    })

    await vi.waitFor(() => expect(result.current.status).toBe("ready"))
    expect(mockedRunQuery).toHaveBeenCalledTimes(1)
  })

  it("keeps the last successful result and marks status stale when a refresh fails", async () => {
    mockedRunQuery.mockResolvedValueOnce(resultFor(1))
    const { result } = renderHook(() => useAnalysisQuery(queryableDefinition()))

    act(() => {
      result.current.runNow()
    })
    await vi.waitFor(() => expect(result.current.status).toBe("ready"))

    mockedRunQuery.mockRejectedValueOnce(new Error("boom"))
    act(() => {
      result.current.runNow()
    })

    await vi.waitFor(() => expect(result.current.status).toBe("stale"))
    expect(result.current.result?.stateRevision).toBe(1)
    expect(result.current.error).toBeTruthy()
  })

  it("ignores a stale response that resolves after a newer request already completed", async () => {
    let resolveFirst: (value: QueryResult) => void = () => {}
    const first = new Promise<QueryResult>((resolve) => {
      resolveFirst = resolve
    })
    mockedRunQuery.mockImplementationOnce(() => first)
    mockedRunQuery.mockResolvedValueOnce(resultFor(2))

    const { result } = renderHook(() => useAnalysisQuery(queryableDefinition()))

    act(() => {
      result.current.runNow()
    })
    act(() => {
      result.current.runNow()
    })

    await vi.waitFor(() => expect(result.current.status).toBe("ready"))
    expect(result.current.result?.stateRevision).toBe(2)

    await act(async () => {
      resolveFirst(resultFor(1))
      await Promise.resolve()
    })
    expect(result.current.result?.stateRevision).toBe(2)
  })

  it("cancel() calls the best-effort server cancel endpoint for the in-flight correlation id", async () => {
    mockedRunQuery.mockImplementation(() => new Promise(() => {}))
    const { result } = renderHook(() => useAnalysisQuery(queryableDefinition()))

    act(() => {
      result.current.runNow()
    })

    const correlationId = result.current.correlationId
    expect(correlationId).toBeTruthy()

    act(() => {
      result.current.cancel()
    })

    expect(mockedCancelQuery).toHaveBeenCalledWith(correlationId)
  })
})
