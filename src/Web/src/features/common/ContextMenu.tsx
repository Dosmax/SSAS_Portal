// Reusable, pointer-positioned accessible context menu. Contract: docs/ux/ACCESSIBILITY.md
// ("Escape closes menus/dialogs and returns focus to invoker", "Every drag/drop operation
// has context-menu and button/keyboard alternatives").
//
// Deliberately separate from ActionMenu.tsx: ActionMenu is anchor-relative (its own
// trigger button positions the list right under itself via CSS), which is the right model
// for a toolbar/chip's "more actions" button. A true context menu instead opens at an
// arbitrary pointer/keyboard position that must be clamped to the viewport, closes on
// outside click/scroll/Escape, and is only ever mounted while open -- different enough
// concerns that folding them into one component would have meant an anchor-vs-position
// dual mode. Callers decide WHAT the menu contains (see features/crosstab/
// crosstabContextMenu.ts for the crosstab's own action-resolution logic); this component
// only knows how to RENDER a list of {label, disabled, onSelect} sections at a position.
//
// Lifecycle: only ever mounted by the caller while open, so its outside-pointerdown/
// scroll-close document/window listeners are added on mount and removed on unmount --
// never a listener that outlives the menu itself, and never more than one live listener
// pair regardless of how many eligible cells a grid has.

import { Fragment, useEffect, useLayoutEffect, useMemo, useRef, useState } from "react"

export interface ContextMenuItem {
  readonly key: string
  readonly label: string
  readonly onSelect: () => void
  readonly disabled?: boolean
}

export interface ContextMenuSection {
  readonly key: string
  readonly items: readonly ContextMenuItem[]
}

export interface ContextMenuPosition {
  readonly x: number
  readonly y: number
}

export interface ContextMenuProps {
  // Accessible name for the whole menu (role="menu" aria-label).
  readonly label: string
  readonly sections: readonly ContextMenuSection[]
  // Requested top-left position in viewport coordinates (e.g. a pointer event's
  // clientX/clientY, or an invoking element's own bounding rect). Clamped to stay fully
  // on-screen once the menu's real size is known.
  readonly position: ContextMenuPosition
  // `restoreFocus` is true for Escape/Enter/Space activation (focus should return to the
  // invoker) and false for outside-click/scroll/Tab (the user's focus is already moving
  // elsewhere; forcing it back would fight the user).
  readonly onClose: (restoreFocus: boolean) => void
  // The element that opened this menu (a right-clicked cell, or its visible three-dot
  // trigger button) -- Escape/Enter/Space activation returns focus here.
  readonly invokerRef: React.RefObject<HTMLElement | null>
}

const VIEWPORT_MARGIN = 4

export function ContextMenu(props: ContextMenuProps) {
  const { label, sections, position, onClose, invokerRef } = props

  const menuRef = useRef<HTMLUListElement | null>(null)
  const itemRefs = useRef<(HTMLButtonElement | null)[]>([])

  const flatItems = useMemo(() => sections.flatMap((section) => section.items), [sections])

  const firstEnabledIndex = useMemo(() => {
    const index = flatItems.findIndex((item) => !item.disabled)
    return index === -1 ? 0 : index
  }, [flatItems])

  const [activeIndex, setActiveIndex] = useState(firstEnabledIndex)
  const [clampedPosition, setClampedPosition] = useState<ContextMenuPosition>(position)

  const close = (restoreFocus: boolean) => {
    onClose(restoreFocus)
    if (restoreFocus) invokerRef.current?.focus()
  }

  // Viewport clamping: the menu's real size is only known after its first render, so this
  // measures and repositions in a layout effect (before paint) rather than guessing a size
  // up front. Re-runs if the caller ever opens the same menu instance at a new position.
  useLayoutEffect(() => {
    const el = menuRef.current
    if (!el) {
      setClampedPosition(position)
      return
    }
    const rect = el.getBoundingClientRect()
    const maxX = Math.max(VIEWPORT_MARGIN, window.innerWidth - rect.width - VIEWPORT_MARGIN)
    const maxY = Math.max(VIEWPORT_MARGIN, window.innerHeight - rect.height - VIEWPORT_MARGIN)
    setClampedPosition({
      x: Math.max(VIEWPORT_MARGIN, Math.min(position.x, maxX)),
      y: Math.max(VIEWPORT_MARGIN, Math.min(position.y, maxY)),
    })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [position.x, position.y])

  // Initial focus lands on the first enabled item, the standard APG menu-open behavior --
  // matches ActionMenu.tsx's own convention.
  useEffect(() => {
    itemRefs.current[firstEnabledIndex]?.focus()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    itemRefs.current[activeIndex]?.focus()
  }, [activeIndex])

  // Outside click and scroll both close the menu without forcing focus back to the
  // invoker (the user's attention has already moved). A capturing listener is required for
  // scroll: scroll events on the crosstab's own scrollable viewport do not bubble, but they
  // ARE observable during the capture phase on any ancestor, including window.
  useEffect(() => {
    const handlePointerDown = (event: PointerEvent) => {
      if (menuRef.current && !menuRef.current.contains(event.target as Node)) {
        close(false)
      }
    }
    const handleScroll = () => close(false)
    document.addEventListener("pointerdown", handlePointerDown, true)
    window.addEventListener("scroll", handleScroll, true)
    return () => {
      document.removeEventListener("pointerdown", handlePointerDown, true)
      window.removeEventListener("scroll", handleScroll, true)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  const moveActive = (delta: number) => {
    if (flatItems.length === 0) return
    setActiveIndex((current) => {
      let next = current
      for (let i = 0; i < flatItems.length; i += 1) {
        next = (next + delta + flatItems.length) % flatItems.length
        if (!flatItems[next].disabled) return next
      }
      return current
    })
  }

  const moveToEdge = (edge: "first" | "last") => {
    if (flatItems.length === 0) return
    if (edge === "first") {
      const index = flatItems.findIndex((item) => !item.disabled)
      if (index !== -1) setActiveIndex(index)
      return
    }
    for (let i = flatItems.length - 1; i >= 0; i -= 1) {
      if (!flatItems[i].disabled) {
        setActiveIndex(i)
        return
      }
    }
  }

  if (flatItems.length === 0) return null

  let flatIndex = -1

  return (
    <ul
      ref={menuRef}
      role="menu"
      aria-label={label}
      className="context-menu"
      style={{ position: "fixed", left: clampedPosition.x, top: clampedPosition.y }}
      onKeyDown={(event) => {
        if (event.key === "Escape") {
          event.preventDefault()
          close(true)
        } else if (event.key === "ArrowDown") {
          event.preventDefault()
          moveActive(1)
        } else if (event.key === "ArrowUp") {
          event.preventDefault()
          moveActive(-1)
        } else if (event.key === "Home") {
          event.preventDefault()
          moveToEdge("first")
        } else if (event.key === "End") {
          event.preventDefault()
          moveToEdge("last")
        } else if (event.key === "Tab") {
          event.preventDefault()
          close(false)
        }
      }}
    >
      {sections.map((section, sectionIndex) => (
        <Fragment key={section.key}>
          {sectionIndex > 0 && <li role="separator" className="context-menu__separator" />}
          {section.items.map((item) => {
            flatIndex += 1
            const thisIndex = flatIndex
            return (
              <li role="none" key={item.key}>
                <button
                  type="button"
                  role="menuitem"
                  ref={(node) => {
                    itemRefs.current[thisIndex] = node
                  }}
                  tabIndex={thisIndex === activeIndex ? 0 : -1}
                  disabled={item.disabled}
                  onClick={() => {
                    item.onSelect()
                    close(true)
                  }}
                >
                  {item.label}
                </button>
              </li>
            )
          })}
        </Fragment>
      ))}
    </ul>
  )
}
