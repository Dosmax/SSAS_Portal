// Small accessible menu button shared by the explorer tree (per-object actions) and
// shelf chips (move/replace/remove). Contract: docs/ux/ACCESSIBILITY.md - Escape closes
// and returns focus to the invoking button; ArrowUp/Down navigate items; Enter/Space
// activates the focused item.

import { useCallback, useEffect, useRef, useState } from "react"

export interface ActionMenuItem {
  readonly key: string
  readonly label: string
  readonly onSelect: () => void
  readonly disabled?: boolean
}

export interface ActionMenuProps {
  readonly label: string
  readonly items: readonly ActionMenuItem[]
  // Visible trigger text (e.g. "Export"). Defaults to the icon-only "..." trigger used
  // for per-row/per-chip contextual menus -- UX review finding: a toolbar-level command
  // (unlike a per-row menu) needs a visible label, not just the icon + aria-label, since
  // every other toolbar control (Undo, Save, Open, ...) has visible text.
  readonly triggerLabel?: string
}

export function ActionMenu({ label, items, triggerLabel }: ActionMenuProps) {
  const [open, setOpen] = useState(false)
  const [activeIndex, setActiveIndex] = useState(0)
  const triggerRef = useRef<HTMLButtonElement | null>(null)
  const itemRefs = useRef<(HTMLButtonElement | null)[]>([])

  const close = useCallback((restoreFocus: boolean) => {
    setOpen(false)
    if (restoreFocus) triggerRef.current?.focus()
  }, [])

  useEffect(() => {
    if (open) {
      const enabledIndex = items.findIndex((item) => !item.disabled)
      setActiveIndex(enabledIndex === -1 ? 0 : enabledIndex)
    }
  }, [open, items])

  useEffect(() => {
    if (open) itemRefs.current[activeIndex]?.focus()
  }, [open, activeIndex])

  const moveActive = useCallback(
    (delta: number) => {
      if (items.length === 0) return
      setActiveIndex((current) => {
        let next = current
        for (let i = 0; i < items.length; i += 1) {
          next = (next + delta + items.length) % items.length
          if (!items[next].disabled) return next
        }
        return current
      })
    },
    [items],
  )

  if (items.length === 0) return null

  return (
    <span className="action-menu">
      <button
        type="button"
        ref={triggerRef}
        aria-haspopup="menu"
        aria-expanded={open}
        aria-label={triggerLabel ? undefined : label}
        className={triggerLabel ? "action-menu__trigger action-menu__trigger--labeled" : "action-menu__trigger"}
        onClick={() => setOpen((value) => !value)}
      >
        {triggerLabel ? (
          <>
            {triggerLabel} <span aria-hidden="true">▾</span>
          </>
        ) : (
          <span aria-hidden="true">⋮</span>
        )}
      </button>
      {open && (
        <ul role="menu" aria-label={label} className="action-menu__list">
          {items.map((item, index) => (
            <li role="none" key={item.key}>
              <button
                type="button"
                role="menuitem"
                ref={(node) => {
                  itemRefs.current[index] = node
                }}
                tabIndex={index === activeIndex ? 0 : -1}
                disabled={item.disabled}
                onClick={() => {
                  item.onSelect()
                  close(true)
                }}
                onKeyDown={(event) => {
                  if (event.key === "ArrowDown") {
                    event.preventDefault()
                    moveActive(1)
                  } else if (event.key === "ArrowUp") {
                    event.preventDefault()
                    moveActive(-1)
                  } else if (event.key === "Escape") {
                    event.preventDefault()
                    close(true)
                  } else if (event.key === "Tab") {
                    close(false)
                  }
                }}
              >
                {item.label}
              </button>
            </li>
          ))}
        </ul>
      )}
    </span>
  )
}
