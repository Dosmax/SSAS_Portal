import { act, renderHook } from "@testing-library/react"
import { describe, expect, it } from "vitest"
import { MAX_HISTORY, useAnalysisHistory } from "./historyStore"
import { createEmptyDefinition } from "./analysisState"
import type { AnalysisDefinition, ObjectAuthorization } from "./analysisState"

function makeAuthorization(): ObjectAuthorization {
  return {
    resolve: (objectId) => {
      if (objectId.startsWith("measure::")) return { kind: "measure" }
      if (objectId.startsWith("column::")) return { kind: "column" }
      return undefined
    },
  }
}

describe("useAnalysisHistory", () => {
  it("applies a command and supports undo/redo", () => {
    const { result } = renderHook(() => useAnalysisHistory("model-1", makeAuthorization()))

    act(() => {
      result.current.dispatchCommand({ type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" })
    })
    expect(result.current.definition.rows).toHaveLength(1)
    expect(result.current.canUndo).toBe(true)
    expect(result.current.canRedo).toBe(false)

    act(() => result.current.undo())
    expect(result.current.definition.rows).toHaveLength(0)
    expect(result.current.canUndo).toBe(false)
    expect(result.current.canRedo).toBe(true)

    act(() => result.current.redo())
    expect(result.current.definition.rows).toHaveLength(1)
  })

  it("records a failure reason without mutating state on an invalid command", () => {
    const { result } = renderHook(() => useAnalysisHistory("model-1", makeAuthorization()))

    act(() => {
      result.current.dispatchCommand({ type: "AddAxisItem", axis: "measures", objectId: "column::Date::CalendarYear" })
    })
    expect(result.current.definition.measures).toHaveLength(0)
    expect(result.current.lastError).toBeTruthy()
  })

  it("bounds history to MAX_HISTORY entries", () => {
    const { result } = renderHook(() => useAnalysisHistory("model-1", makeAuthorization()))

    act(() => {
      for (let i = 0; i < MAX_HISTORY + 5; i += 1) {
        result.current.dispatchCommand({ type: "AddAxisItem", axis: "rows", objectId: `column::Date::Field${i}` })
      }
    })

    let undoCount = 0
    for (let i = 0; i < MAX_HISTORY + 5 && result.current.canUndo; i += 1) {
      act(() => result.current.undo())
      undoCount += 1
    }
    expect(undoCount).toBeLessThanOrEqual(MAX_HISTORY)
    expect(result.current.canUndo).toBe(false)
  })

  it("loadDefinition replaces the present definition and clears undo/redo history (TASK-0014 Open)", () => {
    const { result } = renderHook(() => useAnalysisHistory("model-1", makeAuthorization()))

    act(() => {
      result.current.dispatchCommand({ type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" })
    })
    expect(result.current.canUndo).toBe(true)

    const opened: AnalysisDefinition = {
      ...createEmptyDefinition("model-1"),
      measures: [{ objectId: "measure::Sales::Total", insertion: "without-details" }],
    }

    act(() => result.current.loadDefinition(opened))

    expect(result.current.definition).toEqual(opened)
    expect(result.current.canUndo).toBe(false)
    expect(result.current.canRedo).toBe(false)
    expect(result.current.lastError).toBeNull()
  })

  it("resets the workspace and history when the model id changes", () => {
    const authorization = makeAuthorization()
    const { result, rerender } = renderHook(({ modelId }) => useAnalysisHistory(modelId, authorization), {
      initialProps: { modelId: "model-1" },
    })

    act(() => {
      result.current.dispatchCommand({ type: "AddAxisItem", axis: "rows", objectId: "column::Date::CalendarYear" })
    })
    expect(result.current.definition.rows).toHaveLength(1)

    rerender({ modelId: "model-2" })
    expect(result.current.definition.rows).toHaveLength(0)
    expect(result.current.definition.modelId).toBe("model-2")
    expect(result.current.canUndo).toBe(false)
  })
})
