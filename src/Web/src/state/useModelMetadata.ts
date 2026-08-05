// Fetches security-scoped metadata for the selected model and guards against stale
// responses. Contract: docs/architecture/FRONTEND.md query lifecycle ("Cancel prior
// request when feasible ... Accept only matching revision ... keep last successful
// result ... On error retain stale result"), applied here to the per-model metadata
// fetch instead of a query result.

import { useCallback, useEffect, useRef, useState } from "react"
import { ApiError, getModelMetadata } from "../api/client"
import type { ModelMetadata } from "../api/types"

export type MetadataStatus = "idle" | "loading" | "ready" | "error" | "refreshing" | "stale"

export interface ModelMetadataState {
  readonly status: MetadataStatus
  readonly data: ModelMetadata | null
  readonly error: ApiError | Error | null
  readonly refresh: () => void
}

export function useModelMetadata(modelId: string | null): ModelMetadataState {
  const [status, setStatus] = useState<MetadataStatus>("idle")
  const [data, setData] = useState<ModelMetadata | null>(null)
  const [error, setError] = useState<ApiError | Error | null>(null)
  const requestIdRef = useRef(0)

  // Switching models is a full context switch, not a refresh: the previous model's
  // metadata must never be shown labeled as the new model, so it is cleared up front.
  useEffect(() => {
    const requestId = (requestIdRef.current += 1)
    if (!modelId) {
      setStatus("idle")
      setData(null)
      setError(null)
      return
    }
    setStatus("loading")
    setData(null)
    setError(null)

    getModelMetadata(modelId)
      .then((result) => {
        if (requestId !== requestIdRef.current) return
        setData(result)
        setStatus("ready")
      })
      .catch((caught: unknown) => {
        if (requestId !== requestIdRef.current) return
        setError(caught instanceof Error ? caught : new Error("Unexpected client error."))
        setStatus("error")
      })
  }, [modelId])

  const refresh = useCallback(() => {
    if (!modelId) return
    const requestId = (requestIdRef.current += 1)
    setStatus((previous) => (previous === "ready" || previous === "stale" ? "refreshing" : "loading"))

    getModelMetadata(modelId)
      .then((result) => {
        if (requestId !== requestIdRef.current) return
        setData(result)
        setError(null)
        setStatus("ready")
      })
      .catch((caught: unknown) => {
        if (requestId !== requestIdRef.current) return
        // Preserve the previous successful metadata snapshot on refresh failure
        // (docs/architecture/FRONTEND.md "On error retain stale result").
        setError(caught instanceof Error ? caught : new Error("Unexpected client error."))
        setStatus((previous) => (previous === "refreshing" ? "stale" : "error"))
      })
  }, [modelId])

  return { status, data, error, refresh }
}
