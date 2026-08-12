// Modal shown when a query result came back truncated by the configured limits, so a
// user cannot mistake a partial result for a complete one. The inline warning banner
// (AppShell's CrosstabPanel) stays as the persistent indicator; this is the one-time
// interruption that makes sure the loss was actually noticed.
//
// Mirrors NamePromptDialog.tsx's dialog/focus-trap/Escape conventions and reuses its
// shared stylesheet (docs/ux/ACCESSIBILITY.md "Escape closes menus/dialogs and returns
// focus to invoker.").

import { useEffect, useRef } from "react"

export interface TruncationDialogProps {
  // How many row-axis members actually came back (i.e. what the user can see).
  readonly shownRowCount: number
  readonly truncatedByRowLimit: boolean
  readonly truncatedByCellLimit: boolean
  // The server's own warning strings, shown verbatim: they name the exact configured
  // limit that was hit, which is what an administrator needs in order to raise it.
  readonly warnings: readonly string[]
  readonly onDismiss: () => void
}

const FOCUSABLE_SELECTOR =
  'button:not([disabled]), input:not([disabled]), [href], select:not([disabled]), [tabindex]:not([tabindex="-1"])'

export function TruncationDialog(props: TruncationDialogProps) {
  const { shownRowCount, truncatedByRowLimit, truncatedByCellLimit, warnings, onDismiss } = props
  const dialogRef = useRef<HTMLDivElement | null>(null)
  const closeRef = useRef<HTMLButtonElement | null>(null)
  const previouslyFocusedElementRef = useRef<HTMLElement | null>(null)

  useEffect(() => {
    previouslyFocusedElementRef.current = document.activeElement as HTMLElement | null
    closeRef.current?.focus()
    return () => {
      previouslyFocusedElementRef.current?.focus()
    }
  }, [])

  const handleKeyDown = (event: React.KeyboardEvent<HTMLDivElement>) => {
    if (event.key === "Escape") {
      event.preventDefault()
      onDismiss()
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

  return (
    <div
      className="name-prompt-dialog__overlay"
      onMouseDown={(event) => event.target === event.currentTarget && onDismiss()}
    >
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby="truncation-heading"
        aria-describedby="truncation-body"
        className="name-prompt-dialog truncation-dialog"
        onKeyDown={handleKeyDown}
      >
        <h2 id="truncation-heading">Not all rows are shown</h2>

        <div id="truncation-body">
          <p>
            This result reached the{" "}
            {truncatedByRowLimit && truncatedByCellLimit
              ? "configured row and cell limits"
              : truncatedByCellLimit
                ? "configured cell limit"
                : "configured row limit"}
            , so only the first <strong>{shownRowCount.toLocaleString()}</strong> rows are shown. Rows beyond that
            were not returned.
          </p>
          {/* The single most important reassurance: totals are evaluated by SSAS over the
              FULL result before any truncation, so they are not the sum of what is on
              screen and stay correct here. */}
          <p>
            Totals are still correct: they are calculated by the server over every matching row, not just the ones
            listed.
          </p>
          <p>To see the missing rows, narrow the result — add a context filter, apply Top/Bottom N, or use fewer fields on the row axis.</p>
          {warnings.length > 0 && (
            <ul className="truncation-dialog__warnings">
              {warnings.map((warning) => (
                <li key={warning}>{warning}</li>
              ))}
            </ul>
          )}
        </div>

        <div className="name-prompt-dialog__actions">
          <button type="button" ref={closeRef} onClick={onDismiss}>
            Got it
          </button>
        </div>
      </div>
    </div>
  )
}
