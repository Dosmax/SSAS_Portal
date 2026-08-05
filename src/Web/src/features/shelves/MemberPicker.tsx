// Lazy member picker for one context-filter column: search, bounded/lazy-loaded member
// list, single/multi-select with include/exclude mode, and explicit Apply/Clear/Cancel.
// Contract: docs/ux/INTERACTIONS.md "Context filters" ("Chips summarize Field: value or
// Field: N selected. Single/multi-select; include/exclude; search/page/lazy load. 'All'
// means no DAX filter. Selection persists while paging/searching."),
// docs/ux/ACCESSIBILITY.md ("Escape closes menus/dialogs and returns focus to invoker.").

import { useEffect, useMemo, useRef, useState } from "react"
import type { FilterValue } from "../../state/analysisState"
import { MEMBER_SEARCH_HARD_CAP, useMemberSearch } from "../../state/useMemberSearch"
import { useWindowedList } from "../explorer/useWindowedList"
import "./MemberPicker.css"

// Matches ModelExplorer.tsx's ROW_HEIGHT/threshold convention for the shared
// useWindowedList hook (.claude/rules/frontend.md "Use virtualization for
// crosstab body and large metadata/member lists").
const MEMBER_ROW_HEIGHT = 28

export interface MemberPickerProps {
  readonly modelId: string
  readonly objectId: string
  readonly caption: string
  readonly initialMode: "include" | "exclude"
  readonly initialValues: readonly FilterValue[]
  readonly onApply: (mode: "include" | "exclude", values: readonly FilterValue[]) => void
  readonly onClear: () => void
  readonly onClose: () => void
}

const FOCUSABLE_SELECTOR =
  'button:not([disabled]), input:not([disabled]), [href], select:not([disabled]), [tabindex]:not([tabindex="-1"])'

export function MemberPicker(props: MemberPickerProps) {
  const { modelId, objectId, caption, initialMode, initialValues, onApply, onClear, onClose } = props

  const search = useMemberSearch(modelId, objectId)
  const [mode, setMode] = useState<"include" | "exclude">(initialMode)
  const [selected, setSelected] = useState<Map<string, FilterValue>>(
    () => new Map(initialValues.map((value) => [value.key, value])),
  )
  const [searchText, setSearchText] = useState("")

  const dialogRef = useRef<HTMLDivElement | null>(null)
  const searchInputRef = useRef<HTMLInputElement | null>(null)

  useEffect(() => {
    searchInputRef.current?.focus()
  }, [])

  const dataType = search.dataType ?? initialValues[0]?.type ?? "string"

  const toggle = (member: { key: string; caption: string }) => {
    setSelected((current) => {
      const next = new Map(current)
      if (next.has(member.key)) {
        next.delete(member.key)
      } else {
        next.set(member.key, { type: dataType, key: member.key, caption: member.caption })
      }
      return next
    })
  }

  const handleSearchChange = (value: string) => {
    setSearchText(value)
    search.search(value)
  }

  const handleKeyDown = (event: React.KeyboardEvent<HTMLDivElement>) => {
    if (event.key === "Escape") {
      event.preventDefault()
      onClose()
      return
    }
    if (event.key !== "Tab" || !dialogRef.current) return

    const focusable = Array.from(dialogRef.current.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR))
    if (focusable.length === 0) return
    const first = focusable[0]
    const last = focusable[focusable.length - 1]

    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault()
      last.focus()
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault()
      first.focus()
    }
  }

  const selectedValues = useMemo(() => Array.from(selected.values()), [selected])

  const { containerRef, onScroll, visibleItems, topPadding, bottomPadding } = useWindowedList(search.members, {
    itemHeight: MEMBER_ROW_HEIGHT,
    threshold: 60,
  })

  return (
    <div className="member-picker__overlay" onMouseDown={(event) => event.target === event.currentTarget && onClose()}>
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby="member-picker-heading"
        className="member-picker"
        onKeyDown={handleKeyDown}
      >
        <h2 id="member-picker-heading">Filter: {caption}</h2>

        <fieldset className="member-picker__mode">
          <legend>Mode</legend>
          <label>
            <input
              type="radio"
              name="member-picker-mode"
              checked={mode === "include"}
              onChange={() => setMode("include")}
            />
            Include selected
          </label>
          <label>
            <input
              type="radio"
              name="member-picker-mode"
              checked={mode === "exclude"}
              onChange={() => setMode("exclude")}
            />
            Exclude selected
          </label>
        </fieldset>

        <label htmlFor="member-picker-search">Search values</label>
        <input
          id="member-picker-search"
          ref={searchInputRef}
          type="text"
          value={searchText}
          onChange={(event) => handleSearchChange(event.target.value)}
          placeholder={`Search ${caption}…`}
        />

        <div role="status" className="member-picker__status">
          {search.status === "loading" && "Loading values…"}
          {search.status === "error" && "Could not load values."}
          {search.status === "ready" && search.members.length === 0 && "No matching values."}
        </div>

        <div
          ref={containerRef}
          onScroll={onScroll}
          role="group"
          aria-label={`${caption} values`}
          className="member-picker__list"
        >
          <div style={{ height: topPadding }} aria-hidden="true" />
          {visibleItems.map(({ item: member }) => (
            <label key={member.key} className="member-picker__item">
              <input
                type="checkbox"
                checked={selected.has(member.key)}
                onChange={() => toggle(member)}
              />
              {member.caption}
            </label>
          ))}
          <div style={{ height: bottomPadding }} aria-hidden="true" />
        </div>

        {search.hasMore && (
          <button type="button" onClick={search.loadMore} disabled={search.status === "loading"}>
            Load more
          </button>
        )}
        {search.capped && !search.hasMore && (
          <p role="status" className="member-picker__capped-message">
            Showing first {MEMBER_SEARCH_HARD_CAP} matching values — refine your search to see more.
          </p>
        )}

        <p aria-live="polite">{selectedValues.length} selected</p>

        <div className="member-picker__actions">
          <button type="button" onClick={() => onClose()}>
            Cancel
          </button>
          <button
            type="button"
            onClick={() => {
              onClear()
              onClose()
            }}
          >
            Clear filter
          </button>
          <button
            type="button"
            onClick={() => {
              onApply(mode, selectedValues)
              onClose()
            }}
            disabled={selectedValues.length === 0}
          >
            Apply
          </button>
        </div>
      </div>
    </div>
  )
}
