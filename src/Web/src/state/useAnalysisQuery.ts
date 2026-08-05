// Query run/cancel/stale lifecycle for the crosstab. Contract: docs/architecture/
// FRONTEND.md "Query lifecycle", extending useModelMetadata.ts's revision-guard/
// keep-stale-result/refresh-marks-stale pattern:
// 1. A semantic command produces a new AnalysisDefinition reference ("stateRevision"
//    bump" here is "the definition object changed by reference", since historyStore
//    always returns a new object on every successful command).
// 2. Auto-run debounces ~300ms after the last change; explicit Run is immediate.
// 3. Cancel prior request (AbortController + best-effort server-side POST /cancel) when
//    a new one starts.
// 4. Keep the last successful crosstab visible with a "refreshing" status during re-run.
// 5. Accept only the response matching the request that produced it (requestIdRef, same
//    pattern as useModelMetadata).
// 6. On error, retain the stale result and expose an actionable error + correlation ID.

import { useCallback, useEffect, useRef, useState } from "react"
import { ApiError, cancelQuery, runQuery } from "../api/client"
import type { QueryResult } from "../api/types"
import type { AnalysisDefinition } from "./analysisState"

export type QueryStatus = "idle" | "loading" | "ready" | "refreshing" | "error" | "stale"

export interface AnalysisQueryState {
  readonly status: QueryStatus
  readonly result: QueryResult | null
  readonly error: ApiError | Error | null
  readonly correlationId: string | null
  readonly runNow: () => void
  readonly cancel: () => void
}

const AUTO_RUN_DEBOUNCE_MS = 300

function isQueryable(definition: AnalysisDefinition): boolean {
  return definition.measures.length > 0 && (definition.rows.length > 0 || definition.columns.length > 0)
}

function createCorrelationId(): string {
  if (typeof crypto !== "undefined" && "randomUUID" in crypto) {
    return crypto.randomUUID()
  }
  return `${Date.now().toString(16)}-${Math.random().toString(16).slice(2)}`
}

/**
 * Runs (auto-debounced, or immediately via `runNow`) the query for the given canonical
 * `AnalysisDefinition`. `definition` reference-equality is the "did the semantic state
 * change" signal: historyStore.ts always returns a new object on every successful
 * command, so a new reference here is exactly one state revision.
 */
// `autoRun` (default true) gates only the debounced auto-run in the effect below;
// `runNow` always runs immediately regardless, so the Run Query button keeps working with
// auto-run turned off. Toggling `autoRun` back on re-runs the effect for the current
// `definition`, catching up on any edits made while it was off.
export function useAnalysisQuery(definition: AnalysisDefinition, culture?: string, autoRun: boolean = true): AnalysisQueryState {
  const [status, setStatus] = useState<QueryStatus>("idle")
  const [result, setResult] = useState<QueryResult | null>(null)
  const [error, setError] = useState<ApiError | Error | null>(null)
  const [correlationId, setCorrelationId] = useState<string | null>(null)

  const requestIdRef = useRef(0)
  const abortControllerRef = useRef<AbortController | null>(null)
  const inFlightCorrelationIdRef = useRef<string | null>(null)
  const debounceTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null)
  const revisionRef = useRef<number>(0)
  const stateRevisionForRequestRef = useRef<number>(0)

  const cancelInFlight = useCallback(() => {
    if (debounceTimerRef.current !== null) {
      clearTimeout(debounceTimerRef.current)
      debounceTimerRef.current = null
    }
    abortControllerRef.current?.abort()
    if (inFlightCorrelationIdRef.current) {
      // Best-effort only; failure here is never surfaced (docs/architecture/
      // API_CONTRACTS.md "Best-effort cancellation where supported").
      void cancelQuery(inFlightCorrelationIdRef.current).catch(() => {})
      inFlightCorrelationIdRef.current = null
    }
  }, [])

  const execute = useCallback(
    (definitionToRun: AnalysisDefinition, stateRevision: number) => {
      abortControllerRef.current?.abort()

      if (!isQueryable(definitionToRun)) {
        requestIdRef.current += 1
        setStatus("idle")
        setResult(null)
        setError(null)
        setCorrelationId(null)
        return
      }

      const requestId = (requestIdRef.current += 1)
      const controller = new AbortController()
      abortControllerRef.current = controller
      const thisCorrelationId = createCorrelationId()
      inFlightCorrelationIdRef.current = thisCorrelationId

      setStatus((previous) => (previous === "ready" || previous === "stale" ? "refreshing" : "loading"))
      setCorrelationId(thisCorrelationId)

      runQuery(stateRevision, definitionToRun, thisCorrelationId, culture, controller.signal)
        .then((response) => {
          if (requestId !== requestIdRef.current) return
          setResult(response)
          setError(null)
          setStatus("ready")
        })
        .catch((caught: unknown) => {
          if (requestId !== requestIdRef.current) return
          if (caught instanceof DOMException && caught.name === "AbortError") {
            // Superseded by a newer request or an explicit cancel; not a user-facing error.
            return
          }
          setError(caught instanceof Error ? caught : new Error("Unexpected client error."))
          // Keep the last successful crosstab visible on failure (docs/architecture/
          // FRONTEND.md "On error retain stale result").
          setStatus((previous) => (previous === "refreshing" ? "stale" : "error"))
        })
        .finally(() => {
          if (inFlightCorrelationIdRef.current === thisCorrelationId) {
            inFlightCorrelationIdRef.current = null
          }
        })
    },
    [culture],
  )

  const runNow = useCallback(() => {
    if (debounceTimerRef.current !== null) {
      clearTimeout(debounceTimerRef.current)
      debounceTimerRef.current = null
    }
    revisionRef.current += 1
    stateRevisionForRequestRef.current = revisionRef.current
    execute(definition, revisionRef.current)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [definition, execute])

  useEffect(() => {
    revisionRef.current += 1
    const stateRevision = revisionRef.current

    if (!isQueryable(definition)) {
      cancelInFlight()
      requestIdRef.current += 1
      setStatus("idle")
      setResult(null)
      setError(null)
      setCorrelationId(null)
      return
    }

    if (!autoRun) return

    if (debounceTimerRef.current !== null) {
      clearTimeout(debounceTimerRef.current)
    }
    debounceTimerRef.current = setTimeout(() => {
      debounceTimerRef.current = null
      execute(definition, stateRevision)
    }, AUTO_RUN_DEBOUNCE_MS)

    return () => {
      if (debounceTimerRef.current !== null) {
        clearTimeout(debounceTimerRef.current)
        debounceTimerRef.current = null
      }
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [definition, autoRun])

  useEffect(() => cancelInFlight, [cancelInFlight])

  return { status, result, error, correlationId, runNow, cancel: cancelInFlight }
}
