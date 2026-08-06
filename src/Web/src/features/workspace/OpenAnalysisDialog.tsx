// Lists the caller's own saved analyses (GET /analyses -- server-side owner scoping,
// docs/architecture/SECURITY.md "Saved-analysis ownership/sharing is app-level") with
// Open/Rename/Duplicate/Delete row actions (docs/ux/INTERACTIONS.md "File: ... Open,
// Rename, Duplicate, Delete"). Mirrors MemberPicker.tsx's dialog/focus-trap/Escape
// conventions.

import { useEffect, useRef, useState } from "react"
import {
  ApiError,
  deleteSavedAnalysis,
  duplicateSavedAnalysis,
  getSavedAnalysis,
  listSavedAnalyses,
  updateSavedAnalysis,
} from "../../api/client"
import type { SavedAnalysis, SavedAnalysisSummary } from "../../api/types"
import { NamePromptDialog } from "./NamePromptDialog"
import "./NamePromptDialog.css"

export interface OpenAnalysisDialogProps {
  readonly onOpen: (saved: SavedAnalysis) => void
  readonly onClose: () => void
}

type RowBusyAction = "opening" | "renaming" | "duplicating" | "deleting"

function describeApiError(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.problem?.code === "ANALYSIS_NOT_FOUND") return "This analysis no longer exists."
    if (error.problem?.code === "ANALYSIS_CONFLICT") return "This analysis changed since it was listed. Try again."
    return error.problem?.code ?? `Request failed (status ${error.status}).`
  }
  if (error instanceof Error) return error.message
  return "Unexpected client error."
}

const FOCUSABLE_SELECTOR =
  'button:not([disabled]), input:not([disabled]), [href], select:not([disabled]), [tabindex]:not([tabindex="-1"])'

export function OpenAnalysisDialog(props: OpenAnalysisDialogProps) {
  const { onOpen, onClose } = props

  const [status, setStatus] = useState<"loading" | "ready" | "error">("loading")
  const [items, setItems] = useState<SavedAnalysisSummary[]>([])
  const [listError, setListError] = useState<string | null>(null)

  const [busyRowId, setBusyRowId] = useState<string | null>(null)
  const [busyAction, setBusyAction] = useState<RowBusyAction | null>(null)
  const [rowError, setRowError] = useState<string | null>(null)

  const [renamePromptId, setRenamePromptId] = useState<string | null>(null)
  const [duplicatePromptId, setDuplicatePromptId] = useState<string | null>(null)
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null)

  const dialogRef = useRef<HTMLDivElement | null>(null)
  const previouslyFocusedElementRef = useRef<HTMLElement | null>(null)

  // Standard modal dialog initial-focus practice (docs/ux/ACCESSIBILITY.md "Escape
  // closes menus/dialogs and returns focus to invoker" implies a dialog must itself
  // receive focus on open so Escape/Tab work immediately -- MemberPicker.tsx and
  // NamePromptDialog.tsx both auto-focus their first field; this dialog has no single
  // "first field" since its content is an async-loaded list, so it focuses its own
  // container (tabIndex={-1} below) instead). The invoking element is captured here too
  // and restored on every close path (Escape, the Close button, a row action that
  // unmounts this dialog) via this effect's cleanup, which runs exactly once when the
  // dialog unmounts (TASK-0014 independent review finding 7).
  useEffect(() => {
    previouslyFocusedElementRef.current = document.activeElement as HTMLElement | null
    dialogRef.current?.focus()
    return () => {
      previouslyFocusedElementRef.current?.focus()
    }
  }, [])

  const load = () => {
    setStatus("loading")
    setListError(null)
    listSavedAnalyses()
      .then((result) => {
        setItems(result)
        setStatus("ready")
      })
      .catch((caught: unknown) => {
        setListError(describeApiError(caught))
        setStatus("error")
      })
  }

  useEffect(() => {
    load()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  const handleKeyDown = (event: React.KeyboardEvent<HTMLDivElement>) => {
    if (event.key === "Escape") {
      // A nested rename/duplicate prompt handles its own Escape first (it stops
      // propagation implicitly by being rendered as a separate top-level dialog with its
      // own handler); this only closes the Open dialog itself.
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

  const handleOpenRow = (id: string) => {
    setBusyRowId(id)
    setBusyAction("opening")
    setRowError(null)
    getSavedAnalysis(id)
      .then((saved) => {
        onOpen(saved)
      })
      .catch((caught: unknown) => {
        setRowError(describeApiError(caught))
        setBusyRowId(null)
        setBusyAction(null)
      })
  }

  const handleConfirmRename = (id: string, newName: string) => {
    setBusyRowId(id)
    setBusyAction("renaming")
    setRowError(null)
    // A rename is still a full PUT (server contract requires name + analysis + If-Match
    // together); fetch the current definition/ETag first so the analysis itself is never
    // altered by a pure rename.
    getSavedAnalysis(id)
      .then((current) => updateSavedAnalysis(id, newName, current.analysis, current.eTag))
      .then(() => {
        setRenamePromptId(null)
        setBusyRowId(null)
        setBusyAction(null)
        load()
      })
      .catch((caught: unknown) => {
        setRowError(describeApiError(caught))
        setBusyRowId(null)
        setBusyAction(null)
      })
  }

  const handleConfirmDuplicate = (id: string, newName: string) => {
    setBusyRowId(id)
    setBusyAction("duplicating")
    setRowError(null)
    duplicateSavedAnalysis(id, newName)
      .then(() => {
        setDuplicatePromptId(null)
        setBusyRowId(null)
        setBusyAction(null)
        load()
      })
      .catch((caught: unknown) => {
        setRowError(describeApiError(caught))
        setBusyRowId(null)
        setBusyAction(null)
      })
  }

  const handleConfirmDelete = (id: string, etag: string) => {
    setBusyRowId(id)
    setBusyAction("deleting")
    setRowError(null)
    deleteSavedAnalysis(id, etag)
      .then(() => {
        setConfirmDeleteId(null)
        setBusyRowId(null)
        setBusyAction(null)
        load()
      })
      .catch((caught: unknown) => {
        setRowError(describeApiError(caught))
        setBusyRowId(null)
        setBusyAction(null)
      })
  }

  const renameTarget = renamePromptId ? items.find((item) => item.id === renamePromptId) : null
  const duplicateTarget = duplicatePromptId ? items.find((item) => item.id === duplicatePromptId) : null

  return (
    <div className="open-analysis-dialog__overlay" onMouseDown={(event) => event.target === event.currentTarget && onClose()}>
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby="open-analysis-heading"
        className="open-analysis-dialog"
        tabIndex={-1}
        onKeyDown={handleKeyDown}
      >
        <h2 id="open-analysis-heading">Open a saved analysis</h2>

        <div role="status" aria-live="polite">
          {status === "loading" && "Loading saved analyses…"}
          {status === "ready" && items.length === 0 && "No saved analyses yet."}
        </div>

        {status === "error" && (
          <p role="alert" className="open-analysis-dialog__error">
            Could not load saved analyses. {listError}
          </p>
        )}

        {rowError && (
          <p role="alert" className="open-analysis-dialog__error">
            {rowError}
          </p>
        )}

        <div className="open-analysis-dialog__list" role="group" aria-label="Saved analyses">
          {items.map((item) => {
            const isRowBusy = busyRowId === item.id
            const confirmingDelete = confirmDeleteId === item.id

            return (
              <div key={item.id} className="open-analysis-dialog__row">
                <div>
                  <div className="open-analysis-dialog__row-name">{item.name}</div>
                  <div className="open-analysis-dialog__row-meta">
                    Updated {new Date(item.updatedAtUtc).toLocaleString()}
                  </div>
                </div>

                {confirmingDelete ? (
                  <div className="open-analysis-dialog__row-actions">
                    <span role="alert">Delete "{item.name}"?</span>
                    <button
                      type="button"
                      className="button--danger"
                      onClick={() => handleConfirmDelete(item.id, item.eTag)}
                      disabled={isRowBusy}
                    >
                      {isRowBusy && busyAction === "deleting" ? "Deleting…" : "Yes, delete"}
                    </button>
                    <button type="button" className="button--secondary" onClick={() => setConfirmDeleteId(null)} disabled={isRowBusy}>
                      Cancel
                    </button>
                  </div>
                ) : (
                  <div className="open-analysis-dialog__row-actions">
                    <button type="button" onClick={() => handleOpenRow(item.id)} disabled={busyRowId !== null}>
                      {isRowBusy && busyAction === "opening" ? "Opening…" : "Open"}
                    </button>
                    <button type="button" className="button--secondary" onClick={() => setRenamePromptId(item.id)} disabled={busyRowId !== null}>
                      Rename
                    </button>
                    <button type="button" className="button--secondary" onClick={() => setDuplicatePromptId(item.id)} disabled={busyRowId !== null}>
                      Duplicate
                    </button>
                    <button type="button" className="button--danger" onClick={() => setConfirmDeleteId(item.id)} disabled={busyRowId !== null}>
                      Delete
                    </button>
                  </div>
                )}
              </div>
            )
          })}
        </div>

        <div className="open-analysis-dialog__actions">
          <button type="button" onClick={onClose}>
            Close
          </button>
        </div>
      </div>

      {renameTarget && (
        <NamePromptDialog
          headingId="rename-analysis-heading"
          title="Rename analysis"
          label="Name"
          initialValue={renameTarget.name}
          confirmLabel="Rename"
          busy={busyRowId === renameTarget.id && busyAction === "renaming"}
          errorMessage={busyRowId === renameTarget.id ? rowError : null}
          onConfirm={(name) => handleConfirmRename(renameTarget.id, name)}
          onCancel={() => setRenamePromptId(null)}
        />
      )}

      {duplicateTarget && (
        <NamePromptDialog
          headingId="duplicate-analysis-heading"
          title="Duplicate analysis"
          label="New name"
          initialValue={`Copy of ${duplicateTarget.name}`}
          confirmLabel="Duplicate"
          busy={busyRowId === duplicateTarget.id && busyAction === "duplicating"}
          errorMessage={busyRowId === duplicateTarget.id ? rowError : null}
          onConfirm={(name) => handleConfirmDuplicate(duplicateTarget.id, name)}
          onCancel={() => setDuplicatePromptId(null)}
        />
      )}
    </div>
  )
}
