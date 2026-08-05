// Fetches a bounded, lazily-loaded page of member values for one filterable column from
// POST /models/{modelId}/members/search (docs/architecture/API_CONTRACTS.md), for the
// context-filter member picker. Contract: docs/ux/INTERACTIONS.md "Context filters"
// ("Single/multi-select; include/exclude; search/page/lazy load."). "Load more" re-runs
// the search with a larger requested page size rather than a skip/offset — the backend
// (MemberSearchDaxBuilder) has no OFFSET-equivalent DAX construct, so paging deeper is
// modeled as "ask for more of the same bounded page" (see docs/tasks/
// TASK-0004-analysis-interactions-lazy-member-picker-and-context-filters.md "Result").
// Guards against stale responses by request id, mirroring useModelMetadata.ts.

import { useCallback, useEffect, useRef, useState } from "react"
import { ApiError, searchMembers } from "../api/client"
import type { MemberValue } from "../api/types"

export type MemberSearchStatus = "idle" | "loading" | "ready" | "error"

export interface MemberSearchState {
  readonly status: MemberSearchStatus
  readonly members: readonly MemberValue[]
  readonly hasMore: boolean
  /** True once further "Load more" calls would only re-request the same server-clamped
   * page (either the effective take reached the hard cap, or the last page didn't grow). */
  readonly capped: boolean
  readonly dataType: string | null
  readonly error: ApiError | Error | null
  readonly search: (searchText: string) => void
  readonly loadMore: () => void
}

const PAGE_SIZE = 50
const SEARCH_DEBOUNCE_MS = 250
// Mirrors QueryLimits.MemberSearchMaxPageSize (src/Domain/Query/QueryLimits.cs). The
// server clamps "take" beyond this, so requesting more once it's reached returns an
// identical page.
export const MEMBER_SEARCH_HARD_CAP = 500

export function useMemberSearch(modelId: string | null, objectId: string | null): MemberSearchState {
  const [status, setStatus] = useState<MemberSearchStatus>("idle")
  const [members, setMembers] = useState<MemberValue[]>([])
  const [hasMore, setHasMore] = useState(false)
  const [capped, setCapped] = useState(false)
  const [dataType, setDataType] = useState<string | null>(null)
  const [error, setError] = useState<ApiError | Error | null>(null)

  const searchTextRef = useRef("")
  const takeRef = useRef(PAGE_SIZE)
  const requestIdRef = useRef(0)
  const debounceRef = useRef<ReturnType<typeof setTimeout> | null>(null)
  const prevMemberCountRef = useRef(0)

  const run = useCallback(
    (take: number) => {
      if (!modelId || !objectId) return
      const requestId = (requestIdRef.current += 1)
      setStatus("loading")

      searchMembers(modelId, objectId, searchTextRef.current || undefined, take)
        .then((result) => {
          if (requestId !== requestIdRef.current) return
          const reachedCap = take >= MEMBER_SEARCH_HARD_CAP
          const plateaued = take > PAGE_SIZE && result.members.length === prevMemberCountRef.current
          prevMemberCountRef.current = result.members.length
          setMembers(result.members)
          setHasMore(result.hasMore && !reachedCap && !plateaued)
          setCapped(reachedCap || plateaued)
          setDataType(result.dataType)
          setError(null)
          setStatus("ready")
        })
        .catch((caught: unknown) => {
          if (requestId !== requestIdRef.current) return
          setError(caught instanceof Error ? caught : new Error("Unexpected client error."))
          setStatus("error")
        })
    },
    [modelId, objectId],
  )

  useEffect(() => {
    searchTextRef.current = ""
    takeRef.current = PAGE_SIZE
    prevMemberCountRef.current = 0
    requestIdRef.current += 1 // invalidate any in-flight request from the previous target
    setMembers([])
    setHasMore(false)
    setCapped(false)
    setDataType(null)
    setError(null)

    if (modelId && objectId) {
      setStatus("loading")
      run(PAGE_SIZE)
    } else {
      setStatus("idle")
    }

    return () => {
      if (debounceRef.current) clearTimeout(debounceRef.current)
    }
    // Only re-run when the picker's target column changes; `run` is stable per
    // modelId/objectId via its own dependency array.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [modelId, objectId])

  const search = useCallback(
    (text: string) => {
      searchTextRef.current = text
      takeRef.current = PAGE_SIZE
      prevMemberCountRef.current = 0
      setCapped(false)
      if (debounceRef.current) clearTimeout(debounceRef.current)
      debounceRef.current = setTimeout(() => run(PAGE_SIZE), SEARCH_DEBOUNCE_MS)
    },
    [run],
  )

  const loadMore = useCallback(() => {
    takeRef.current += PAGE_SIZE
    run(takeRef.current)
  }, [run])

  return { status, members, hasMore, capped, dataType, error, search, loadMore }
}
