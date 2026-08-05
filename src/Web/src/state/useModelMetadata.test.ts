import { act, renderHook, waitFor } from "@testing-library/react"
import { beforeEach, describe, expect, it, vi } from "vitest"
import { useModelMetadata } from "./useModelMetadata"
import type { ModelMetadata } from "../api/types"

vi.mock("../api/client", () => ({
  getModelMetadata: vi.fn(),
  ApiError: class ApiError extends Error {},
}))

import { getModelMetadata } from "../api/client"

const mockedGetModelMetadata = vi.mocked(getModelMetadata)

function metadataFor(modelId: string): ModelMetadata {
  return { modelId, cubeName: "Model", retrievedAtUtc: "2026-08-02T00:00:00Z", tables: [] }
}

beforeEach(() => {
  mockedGetModelMetadata.mockReset()
})

describe("useModelMetadata", () => {
  it("is idle with no model selected", () => {
    const { result } = renderHook(() => useModelMetadata(null))
    expect(result.current.status).toBe("idle")
    expect(result.current.data).toBeNull()
  })

  it("loads metadata for the selected model", async () => {
    mockedGetModelMetadata.mockResolvedValue(metadataFor("model-1"))
    const { result } = renderHook(() => useModelMetadata("model-1"))
    expect(result.current.status).toBe("loading")
    await waitFor(() => expect(result.current.status).toBe("ready"))
    expect(result.current.data?.modelId).toBe("model-1")
  })

  it("ignores a stale response after the model changes again before it resolves", async () => {
    let resolveFirst: (value: ModelMetadata) => void = () => {}
    const first = new Promise<ModelMetadata>((resolve) => {
      resolveFirst = resolve
    })
    mockedGetModelMetadata.mockImplementationOnce(() => first)
    mockedGetModelMetadata.mockResolvedValueOnce(metadataFor("model-2"))

    const { result, rerender } = renderHook(({ modelId }) => useModelMetadata(modelId), {
      initialProps: { modelId: "model-1" },
    })

    rerender({ modelId: "model-2" })
    await waitFor(() => expect(result.current.status).toBe("ready"))
    expect(result.current.data?.modelId).toBe("model-2")

    await act(async () => {
      resolveFirst(metadataFor("model-1"))
      await Promise.resolve()
    })
    expect(result.current.data?.modelId).toBe("model-2")
  })

  it("keeps the previous metadata and flags stale on a failed refresh", async () => {
    mockedGetModelMetadata.mockResolvedValueOnce(metadataFor("model-1"))
    const { result } = renderHook(() => useModelMetadata("model-1"))
    await waitFor(() => expect(result.current.status).toBe("ready"))

    mockedGetModelMetadata.mockRejectedValueOnce(new Error("boom"))
    act(() => result.current.refresh())
    await waitFor(() => expect(result.current.status).toBe("stale"))
    expect(result.current.data?.modelId).toBe("model-1")
    expect(result.current.error).toBeTruthy()
  })
})
