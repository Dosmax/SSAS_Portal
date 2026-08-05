// Small reusable accessible modal for the one-field "type a name and confirm" gesture
// shared by Save As, Rename, and Duplicate (TASK-0014, docs/ux/INTERACTIONS.md "File: ...
// Save As, Rename, Duplicate ..."). Mirrors MemberPicker.tsx's dialog/focus-trap/Escape
// conventions (docs/ux/ACCESSIBILITY.md "Escape closes menus/dialogs and returns focus to
// invoker.").

import { useEffect, useRef, useState } from "react"

export interface NamePromptDialogProps {
  readonly headingId: string
  readonly title: string
  readonly label: string
  readonly initialValue: string
  readonly confirmLabel: string
  readonly busy?: boolean
  readonly errorMessage?: string | null
  readonly onConfirm: (name: string) => void
  readonly onCancel: () => void
}

const FOCUSABLE_SELECTOR =
  'button:not([disabled]), input:not([disabled]), [href], select:not([disabled]), [tabindex]:not([tabindex="-1"])'

const MAX_NAME_LENGTH = 200

export function NamePromptDialog(props: NamePromptDialogProps) {
  const { headingId, title, label, initialValue, confirmLabel, busy, errorMessage, onConfirm, onCancel } = props
  const [name, setName] = useState(initialValue)
  const dialogRef = useRef<HTMLDivElement | null>(null)
  const inputRef = useRef<HTMLInputElement | null>(null)
  const previouslyFocusedElementRef = useRef<HTMLElement | null>(null)

  // Captures the invoking element on mount and restores focus to it on every close path
  // (Escape, Cancel, a successful confirm that unmounts this dialog) via this effect's own
  // cleanup, which runs exactly once when the dialog unmounts -- docs/ux/ACCESSIBILITY.md
  // "Escape closes menus/dialogs and returns focus to invoker." (TASK-0014 independent
  // review finding 7).
  useEffect(() => {
    previouslyFocusedElementRef.current = document.activeElement as HTMLElement | null
    inputRef.current?.focus()
    inputRef.current?.select()
    return () => {
      previouslyFocusedElementRef.current?.focus()
    }
  }, [])

  const trimmed = name.trim()
  const isValid = trimmed.length > 0 && trimmed.length <= MAX_NAME_LENGTH

  const handleKeyDown = (event: React.KeyboardEvent<HTMLDivElement>) => {
    if (event.key === "Escape") {
      event.preventDefault()
      onCancel()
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

  const submit = () => {
    if (!isValid || busy) return
    onConfirm(trimmed)
  }

  return (
    <div className="name-prompt-dialog__overlay" onMouseDown={(event) => event.target === event.currentTarget && onCancel()}>
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={headingId}
        className="name-prompt-dialog"
        onKeyDown={handleKeyDown}
      >
        <h2 id={headingId}>{title}</h2>

        <form
          onSubmit={(event) => {
            event.preventDefault()
            submit()
          }}
        >
          <label htmlFor={`${headingId}-input`}>{label}</label>
          <input
            id={`${headingId}-input`}
            ref={inputRef}
            type="text"
            value={name}
            maxLength={MAX_NAME_LENGTH}
            onChange={(event) => setName(event.target.value)}
            disabled={busy}
          />

          {errorMessage && (
            <p role="alert" className="name-prompt-dialog__error">
              {errorMessage}
            </p>
          )}

          <div className="name-prompt-dialog__actions">
            <button type="button" onClick={onCancel} disabled={busy}>
              Cancel
            </button>
            <button type="submit" disabled={!isValid || busy}>
              {busy ? "Working…" : confirmLabel}
            </button>
          </div>
        </form>
      </div>
    </div>
  )
}
