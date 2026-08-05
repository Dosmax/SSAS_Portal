// Minimal list virtualization for the explorer tree.
// Contract: docs/architecture/FRONTEND.md / docs/ux/ACCESSIBILITY.md "Virtualize
// metadata/member lists where cardinality requires it." A dedicated virtualization
// dependency is deferred (docs/DECISION_LOG.md); this hook covers the fixed-row-height
// list case needed for the explorer's flattened, expand/collapse-aware node list.

import { useLayoutEffect, useRef, useState } from "react"

export interface WindowedRange {
  readonly startIndex: number
  readonly endIndex: number
  readonly topPadding: number
  readonly bottomPadding: number
}

export function computeVisibleRange(
  itemCount: number,
  itemHeight: number,
  scrollTop: number,
  viewportHeight: number,
  overscan: number,
): WindowedRange {
  if (itemCount === 0 || itemHeight <= 0) {
    return { startIndex: 0, endIndex: 0, topPadding: 0, bottomPadding: 0 }
  }
  const rawStart = Math.floor(scrollTop / itemHeight) - overscan
  const startIndex = Math.max(0, rawStart)
  const visibleCount = Math.ceil(viewportHeight / itemHeight) + overscan * 2
  const endIndex = Math.min(itemCount, startIndex + visibleCount)
  return {
    startIndex,
    endIndex,
    topPadding: startIndex * itemHeight,
    bottomPadding: Math.max(0, (itemCount - endIndex) * itemHeight),
  }
}

export interface UseWindowedListOptions {
  readonly itemHeight: number
  readonly overscan?: number
  /** Cardinality threshold below which every item renders (no windowing overhead). */
  readonly threshold?: number
  /** Fallback assumed viewport height when the container has not been measured yet
   * (e.g. jsdom in tests, which reports 0 layout height). */
  readonly fallbackViewportHeight?: number
}

export interface UseWindowedListResult<T> {
  readonly containerRef: React.RefObject<HTMLDivElement | null>
  readonly onScroll: () => void
  readonly visibleItems: readonly { readonly item: T; readonly index: number }[]
  readonly topPadding: number
  readonly bottomPadding: number
  readonly isVirtualized: boolean
}

export function useWindowedList<T>(items: readonly T[], options: UseWindowedListOptions): UseWindowedListResult<T> {
  const { itemHeight, overscan = 8, threshold = 60, fallbackViewportHeight = 480 } = options
  const containerRef = useRef<HTMLDivElement | null>(null)
  const [scrollTop, setScrollTop] = useState(0)
  const [viewportHeight, setViewportHeight] = useState(0)

  useLayoutEffect(() => {
    const measured = containerRef.current?.clientHeight ?? 0
    setViewportHeight(measured > 0 ? measured : fallbackViewportHeight)
  }, [fallbackViewportHeight, items.length])

  const isVirtualized = items.length > threshold

  if (!isVirtualized) {
    return {
      containerRef,
      onScroll: () => setScrollTop(containerRef.current?.scrollTop ?? 0),
      visibleItems: items.map((item, index) => ({ item, index })),
      topPadding: 0,
      bottomPadding: 0,
      isVirtualized: false,
    }
  }

  const range = computeVisibleRange(items.length, itemHeight, scrollTop, viewportHeight, overscan)
  return {
    containerRef,
    onScroll: () => setScrollTop(containerRef.current?.scrollTop ?? 0),
    visibleItems: items.slice(range.startIndex, range.endIndex).map((item, i) => ({ item, index: range.startIndex + i })),
    topPadding: range.topPadding,
    bottomPadding: range.bottomPadding,
    isVirtualized: true,
  }
}
