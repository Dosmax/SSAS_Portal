// Workspace shell: product bar, command toolbar, Model Explorer, axis shelves, the
// crosstab result grid, properties placeholder, and a status bar with a shared live
// region. Contract: docs/architecture/FRONTEND.md component tree and "Query lifecycle",
// docs/ux/WORKSPACE.md screen regions and empty/loading/error states.

import { useEffect, useMemo, useRef, useState } from "react"
import { ApiError, createExport, createSavedAnalysis, downloadExport, getConnections, updateSavedAnalysis } from "../../api/client"
import type { ConnectionProfile, MemberValue, SavedAnalysis } from "../../api/types"
import type { AnalysisCommand, AnalysisDefinition, AxisName, DrillState, ObjectAuthorization, SortableAxis } from "../../state/analysisState"
import { useAnalysisHistory } from "../../state/historyStore"
import { useAnalysisQuery, type AnalysisQueryState } from "../../state/useAnalysisQuery"
import { useLiveAnnouncer } from "../../state/liveAnnouncer"
import { buildExplorerIndex } from "../../state/metadataIndex"
import { useModelMetadata } from "../../state/useModelMetadata"
import { ActionMenu } from "../common/ActionMenu"
import { AxisShelves, type ReplaceTarget } from "../shelves/AxisShelves"
import { MemberPicker } from "../shelves/MemberPicker"
import { ModelExplorer } from "../explorer/ModelExplorer"
import { CrosstabGrid, type RowLayout } from "../crosstab/CrosstabGrid"
import { DrillLevelControls } from "../crosstab/DrillLevelControls"
import { collapseKeysForLevel, hasCollapsibleLevels } from "../crosstab/drillLevels"
import { AnalysisSettingsPanel } from "./AnalysisSettingsPanel"
import { NamePromptDialog } from "./NamePromptDialog"
import { OpenAnalysisDialog } from "./OpenAnalysisDialog"
import { TruncationDialog } from "./TruncationDialog"
import "./NamePromptDialog.css"
import type { ExplorerLeaf } from "../../state/metadataIndex"
import "./AppShell.css"

const EMPTY_AUTHORIZATION: ObjectAuthorization = { resolve: () => undefined }

function describeApiError(error: unknown): string {
  if (error instanceof ApiError) {
    const code = error.problem?.code ?? "UNKNOWN"
    const correlationId = error.problem?.correlationId ?? "n/a"
    return `${code} (correlation id: ${correlationId})`
  }
  if (error instanceof Error) return error.message
  return "Unexpected client error."
}

// Mirrors AnalysisValidator's NoMeasures/NoRowsOrColumns rules (src/Domain/Query/
// AnalysisValidator.cs) and useAnalysisQuery's own internal isQueryable check: at least
// one measure and at least one row-or-column field. Used here only to choose which
// empty/ready UI to show; the actual run/debounce decision still lives in
// useAnalysisQuery.
function isQueryableDefinition(definition: { measures: readonly unknown[]; rows: readonly unknown[]; columns: readonly unknown[] }): boolean {
  return definition.measures.length > 0 && (definition.rows.length > 0 || definition.columns.length > 0)
}

// Reuses the EXACT same not-queryable explanatory text CrosstabPanel already shows as its
// empty-state placeholder (below), rather than inventing a second, possibly-drifting
// message for the Run Query button's disabled state.
const NOT_QUERYABLE_HINT = "Add at least one measure and one row or column field."

// One-line contents recap shown in the query-builder card header while the shelves are
// collapsed, so hiding the builder never hides WHAT the current query is made of.
function builderSummary(rows: number, columns: number, filters: number, measures: number): string {
  const part = (count: number, noun: string) => `${count} ${noun}${count === 1 ? "" : "s"}`
  return `${part(rows, "row")} · ${part(columns, "column")} · ${part(filters, "filter")} · ${part(measures, "measure")}`
}

function queryStatusAnnouncement(status: AnalysisQueryState["status"]): string | null {
  switch (status) {
    case "loading":
      return "Running query…"
    case "ready":
      return "Query complete."
    case "refreshing":
      return "Refreshing query results…"
    case "error":
      return "Query failed."
    case "stale":
      return "Query refresh failed; showing the last successful result."
    default:
      return null
  }
}

function commandAnnouncement(type: string): string | null {
  switch (type) {
    case "AddAxisItem":
      return "Item added."
    case "RemoveAxisItem":
      return "Item removed."
    case "MoveAxisItem":
      return "Item moved."
    case "ReorderAxisItem":
      return "Item reordered."
    case "ReplaceAxisItem":
      return "Item replaced."
    case "ApplyFilter":
      return "Filter applied."
    case "ClearFilter":
      return "Filter cleared."
    case "ResetWorkspace":
      return "Workspace reset."
    case "ChangeSort":
      return "Sort changed."
    case "ClearSort":
      return "Sort cleared."
    case "SetTopBottom":
      return "Top/Bottom N applied."
    case "ClearTopBottom":
      return "Top/Bottom N cleared."
    case "ToggleTotals":
      return "Totals setting changed."
    case "ToggleSuppression":
      return "Suppression setting changed."
    case "SwapAxes":
      return "Rows and columns swapped."
    case "DrillDown":
      return "Group collapsed."
    case "DrillUp":
      return "Group expanded."
    // Deliberately generic: the level-control caller composes the precise "Rows showing
    // level 2 of 11." text and pre-empts this via nextCommandAnnouncementRef.
    case "SetDrillCollapse":
      return "Levels changed."
    case "Undo":
      return "Undo."
    case "Redo":
      return "Redo."
    default:
      return null
  }
}

// At how many levels a dropped hierarchy counts as "deep": expensive enough that running
// it must be an explicit act rather than a side effect of the drop. Measured end to end
// against the target SSAS server (IncomeStatementsCube, one measure): 11 levels with
// subtotals is 14,408 rows / 7.1 MB / ~17 s (Department) and 40,088 rows / 16.0 MB / ~29 s
// (Project), against 104 rows / ~1.5 s for a 3-level hierarchy. 7 is the first level count
// past what the axis cap itself used to allow (QueryLimits.MaxFieldsPerAxis was 6).
const DEEP_HIERARCHY_LEVELS = 7

export function AppShell() {
  const [connections, setConnections] = useState<ConnectionProfile[]>([])
  const [connectionsError, setConnectionsError] = useState<string | null>(null)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [replaceTarget, setReplaceTarget] = useState<ReplaceTarget | null>(null)
  const [editingFilterObjectId, setEditingFilterObjectId] = useState<string | null>(null)
  const [autoRun, setAutoRun] = useState(true)
  // Client-only layout UI state (not part of AnalysisDefinition): hiding the query
  // builder, the Model Explorer, and/or the Properties panel gives the freed space to
  // the crosstab grid, independently per panel. Collapsed side panels shrink to a thin
  // rail with a vertical label (design-system rule "rails"), so they stay rediscoverable.
  const [shelvesCollapsed, setShelvesCollapsed] = useState(false)
  const [explorerCollapsed, setExplorerCollapsed] = useState(false)
  const [propertiesCollapsed, setPropertiesCollapsed] = useState(false)
  const { message, announce } = useLiveAnnouncer()
  // Lets a single caller-composed announcement (e.g. handleInsertMember's "<member> added
  // to <column> filter.") pre-empt the generic per-command-type text the lastCommandType
  // effect below would otherwise announce for that same dispatch, without duplicating that
  // effect's batching/ordering logic. Set immediately before dispatching, read-and-cleared
  // by the effect the one time it observes the resulting lastCommandType change.
  const nextCommandAnnouncementRef = useRef<string | null>(null)
  // How many AddAxisItem commands the in-flight batch gesture submitted. Read once by the
  // lastCommandType effect below, which can then compare it against history's
  // lastAppliedCount to announce skips honestly ("4 added, 1 skipped") rather than
  // claiming everything landed.
  const pendingBatchCountRef = useRef<number | null>(null)
  // Extra sentence appended to the batch announcement above, for a batch that ALSO changed
  // something outside the shelves (today: a deep-hierarchy insert suspending Auto-run).
  // Kept separate from nextCommandAnnouncementRef because the batch path must keep its own
  // honest "N added, M skipped" accounting rather than being replaced wholesale.
  const pendingBatchNoteRef = useRef<string | null>(null)
  // Which axis to collapse to its top level the next time a result arrives. Set by a
  // deep-hierarchy insert, which cannot compute collapse keys at insert time: the keys are
  // derived from the result's own axis members, and with Auto-run suspended that result is
  // several seconds and one explicit Run Query away.
  const collapseAxisOnNextResultRef = useRef<SortableAxis | null>(null)

  // Save/open/rename/duplicate/delete with ETag (TASK-0014). `savedAnalysis` is which
  // server-side record (if any) the current workspace corresponds to; null means "never
  // saved yet" or "the workspace changed away from what was opened" (ResetWorkspace, or
  // manually switching connections -- see the connection <select>'s onChange below).
  const [savedAnalysis, setSavedAnalysis] = useState<{ id: string; name: string; eTag: string } | null>(null)
  const [pendingOpenAnalysis, setPendingOpenAnalysis] = useState<SavedAnalysis | null>(null)
  const [saveAsOpen, setSaveAsOpen] = useState(false)
  const [openDialogOpen, setOpenDialogOpen] = useState(false)
  const [saveBusy, setSaveBusy] = useState(false)
  const [saveError, setSaveError] = useState<string | null>(null)

  // CSV/XLSX exports (TASK-0015, AC-13). Independent of save/open state: exporting never
  // requires the current workspace to have been saved first.
  const [exportBusy, setExportBusy] = useState(false)
  const [exportError, setExportError] = useState<string | null>(null)

  // One-time modal for a truncated result. Fired on the FALSE -> TRUE transition only:
  // with auto-run on, every shelf tweak re-runs the query, and popping a modal on each
  // still-truncated result would make the workspace unusable. The inline warning banner
  // remains the persistent indicator; this just guarantees the first one is noticed. If
  // the user narrows the query enough to get a complete result and then widens it again,
  // the transition happens afresh and they are told again.
  const [truncationNotice, setTruncationNotice] = useState<
    { readonly rows: number; readonly byRow: boolean; readonly byCell: boolean; readonly warnings: readonly string[] } | null
  >(null)
  const wasTruncatedRef = useRef(false)

  useEffect(() => {
    let cancelled = false
    getConnections()
      .then((result) => {
        if (cancelled) return
        setConnections(result)
        if (result.length > 0) setSelectedId(result[0].id)
      })
      .catch((error: unknown) => {
        if (cancelled) return
        setConnectionsError(describeApiError(error))
      })
    return () => {
      cancelled = true
    }
  }, [])

  const metadata = useModelMetadata(selectedId)
  const explorerIndex = useMemo(() => (metadata.data ? buildExplorerIndex(metadata.data) : null), [metadata.data])
  const authorization = explorerIndex?.authorization ?? EMPTY_AUTHORIZATION
  const history = useAnalysisHistory(selectedId, authorization)
  const query = useAnalysisQuery(history.definition, undefined, autoRun)

  useEffect(() => {
    if (metadata.status === "loading") announce("Loading metadata…")
    else if (metadata.status === "ready") announce("Metadata loaded.")
    else if (metadata.status === "error") announce(`Could not load metadata. ${describeApiError(metadata.error)}`)
    else if (metadata.status === "stale") announce(`Metadata refresh failed; showing the last loaded metadata. ${describeApiError(metadata.error)}`)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [metadata.status])

  useEffect(() => {
    // `lastError` now covers any failed canonical command (drag/drop, quick chip sort
    // actions, and AnalysisSettingsPanel form submissions such as ChangeSort/SetTopBottom),
    // not just drag-and-drop -- so this wording must not claim every failure was a drop.
    // Genuine drag/drop parse failures still announce "Invalid drop: ..." separately, via
    // handleInvalidDrop below.
    // Keyed on gestureId, not lastError: repeating the same rejected action twice is two
    // failures and deserves two announcements, and an identical message would otherwise
    // be swallowed as "unchanged".
    if (history.lastError) announce(`Action failed: ${history.lastError}`)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [history.gestureId])

  useEffect(() => {
    const text = queryStatusAnnouncement(query.status)
    if (text) announce(text)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [query.status])

  useEffect(() => {
    const result = query.result
    // Only a settled result carries meaningful truncation flags; while a refresh is in
    // flight `result` is still the previous one and must not re-trigger the notice.
    if (!result || query.status === "loading" || query.status === "refreshing") return
    const isTruncated = result.truncatedByRowLimit || result.truncatedByCellLimit
    if (isTruncated && !wasTruncatedRef.current) {
      setTruncationNotice({
        rows: result.rowAxis.length,
        byRow: result.truncatedByRowLimit,
        byCell: result.truncatedByCellLimit,
        warnings: result.warnings,
      })
      announce("Not all rows are shown; this result reached the configured limit.")
    }
    wasTruncatedRef.current = isTruncated
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [query.result, query.status])

  // Lands a just-inserted deep hierarchy collapsed at its top level. Deferred to here
  // rather than done at insert time because collapse keys are derived from the result's
  // own axis members, which do not exist until the query the insert deliberately did NOT
  // auto-run has actually been run. Fires once (the ref is cleared unconditionally) and
  // only when the axis really did come back nested, so a hierarchy the server rejected or
  // trimmed never leaves the request armed for some later, unrelated result.
  useEffect(() => {
    const axis = collapseAxisOnNextResultRef.current
    const result = query.result
    if (!axis || !result || query.status === "loading" || query.status === "refreshing") return
    collapseAxisOnNextResultRef.current = null
    const members = axis === "rows" ? result.rowAxis : result.columnAxis
    const fieldCount = axis === "rows" ? result.rowFields.length : result.columnFields.length
    if (fieldCount < 2 || !hasCollapsibleLevels(members, fieldCount)) return
    const keys = collapseKeysForLevel(members, fieldCount, 1)
    if (keys.length === 0) return
    nextCommandAnnouncementRef.current = `${axis === "rows" ? "Rows" : "Columns"} collapsed to level 1 of ${fieldCount}.`
    history.dispatchCommand({ type: "SetDrillCollapse", axis, keys })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [query.result, query.status])

  useEffect(() => {
    // Both refs are read AND cleared before the lastCommandType guard, so a gesture that
    // applied nothing can never leave stale per-gesture context behind for the next one.
    const override = nextCommandAnnouncementRef.current
    nextCommandAnnouncementRef.current = null
    const requested = pendingBatchCountRef.current
    pendingBatchCountRef.current = null
    const note = pendingBatchNoteRef.current
    pendingBatchNoteRef.current = null
    if (!history.lastCommandType) return
    if (requested !== null) {
      const applied = history.lastAppliedCount
      const skipped = requested - applied
      const base =
        skipped > 0
          ? `${applied} item${applied === 1 ? "" : "s"} added, ${skipped} skipped (already on that shelf or not allowed there).`
          : `${applied} item${applied === 1 ? "" : "s"} added.`
      announce(note ? base + note : base)
      return
    }
    const text = override ?? commandAnnouncement(history.lastCommandType)
    if (text) announce(text)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [history.gestureId])

  useEffect(() => {
    if (history.lastCommandType === "ResetWorkspace") {
      setSavedAnalysis(null)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [history.lastCommandType, history.definition])

  // Completes an in-progress Open once the connection switch it triggered has actually
  // taken effect. Relies on useAnalysisHistory's own reset-on-modelId-change effect
  // (declared earlier, inside the useAnalysisHistory call above) always running before
  // this one within the same commit -- see historyStore.ts's AnalysisHistory.loadDefinition
  // doc comment. When the opened analysis's model is already the selected one, no reset
  // fires at all and this effect alone applies the loaded definition.
  useEffect(() => {
    if (pendingOpenAnalysis && selectedId === pendingOpenAnalysis.analysis.modelId) {
      history.loadDefinition(pendingOpenAnalysis.analysis)
      setSavedAnalysis({ id: pendingOpenAnalysis.id, name: pendingOpenAnalysis.name, eTag: pendingOpenAnalysis.eTag })
      setPendingOpenAnalysis(null)
      announce(`Opened "${pendingOpenAnalysis.name}".`)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [selectedId, pendingOpenAnalysis])

  const handleOpenAnalysis = (saved: SavedAnalysis) => {
    setOpenDialogOpen(false)
    setSelectedId(saved.analysis.modelId)
    setPendingOpenAnalysis(saved)
  }

  const handleSaveAs = (name: string) => {
    if (!history.definition.modelId) return
    setSaveBusy(true)
    setSaveError(null)
    createSavedAnalysis(name, history.definition)
      .then((created) => {
        setSavedAnalysis({ id: created.id, name: created.name, eTag: created.eTag })
        setSaveAsOpen(false)
        setSaveBusy(false)
        announce(`Saved as "${created.name}".`)
      })
      .catch((error: unknown) => {
        setSaveError(describeApiError(error))
        setSaveBusy(false)
      })
  }

  const handleSave = () => {
    if (!savedAnalysis) {
      setSaveAsOpen(true)
      return
    }
    setSaveBusy(true)
    setSaveError(null)
    updateSavedAnalysis(savedAnalysis.id, savedAnalysis.name, history.definition, savedAnalysis.eTag)
      .then((updated) => {
        setSavedAnalysis({ id: updated.id, name: updated.name, eTag: updated.eTag })
        setSaveBusy(false)
        announce(`Saved "${updated.name}".`)
      })
      .catch((error: unknown) => {
        const description = describeApiError(error)
        setSaveError(description)
        setSaveBusy(false)
        announce(`Save failed. ${description}`)
      })
  }

  // Runs an authorized export (POST /exports, then GET /exports/{id}/download), then
  // triggers a real browser download via a Blob + a temporary anchor click -- the
  // standard pattern for a same-origin authenticated file download that can't just be a
  // plain <a href> (the endpoint requires the caller's own session/credentials, which
  // fetch's same-origin request already carries).
  const handleExport = (format: "csv" | "xlsx") => {
    if (!history.definition.modelId) return
    setExportBusy(true)
    setExportError(null)
    createExport(history.definition, format, savedAnalysis?.name)
      .then((job) => downloadExport(job.id))
      .then(({ blob, fileName }) => {
        const url = URL.createObjectURL(blob)
        const anchor = document.createElement("a")
        anchor.href = url
        anchor.download = fileName
        document.body.appendChild(anchor)
        anchor.click()
        anchor.remove()
        URL.revokeObjectURL(url)
        setExportBusy(false)
        announce(`Exported as ${fileName}.`)
      })
      .catch((error: unknown) => {
        const description = describeApiError(error)
        setExportError(description)
        setExportBusy(false)
        announce(`Export failed. ${description}`)
      })
  }

  const handleInsert = (axis: AxisName, objectId: string) => {
    history.dispatchCommand({ type: "AddAxisItem", axis, objectId })
  }

  // A multi-selection dropped on a shelf, or inserted from the Model Explorer's selection
  // bar. One undoable gesture regardless of how many objects it carries; per-object
  // validation (unknown ID, wrong axis for the kind, duplicate field) still runs
  // individually inside the reducer, and anything rejected is simply skipped.
  const handleInsertMany = (items: readonly { readonly axis: AxisName; readonly objectId: string }[]) => {
    if (items.length === 0) return
    pendingBatchCountRef.current = items.length
    history.dispatchCommands(
      items.map((item) => ({ type: "AddAxisItem" as const, axis: item.axis, objectId: item.objectId })),
    )
  }

  const handleInsertManyOnAxis = (axis: AxisName, objectIds: readonly string[]) =>
    handleInsertMany(objectIds.map((objectId) => ({ axis, objectId })))

  // A whole SSAS hierarchy dropped (or menu-inserted) on Rows/Columns: every one of its
  // levels, outermost first, in ONE undoable gesture. Per-level validation still runs
  // individually in the reducer, so a level whose underlying column is already on that
  // axis is skipped rather than duplicated, and the batch announcement reports the skip.
  //
  // A deep hierarchy is expensive enough to fetch (see DEEP_HIERARCHY_LEVELS) that the
  // insert must not silently trigger it: Auto-run is suspended so the user chooses when to
  // run, and the axis is collapsed to its top level as soon as the result does arrive, so
  // a 40,000-row hierarchy lands readable instead of fully expanded.
  const handleInsertHierarchy = (axis: AxisName, hierarchy: { readonly caption: string; readonly objectIds: readonly string[] }) => {
    if (hierarchy.objectIds.length === 0) return
    const isDeep = hierarchy.objectIds.length >= DEEP_HIERARCHY_LEVELS
    if (isDeep && (axis === "rows" || axis === "columns")) {
      setAutoRun(false)
      collapseAxisOnNextResultRef.current = axis
    }
    pendingBatchNoteRef.current = isDeep
      ? ` Auto-run paused for this deep hierarchy; press Run Query when ready.`
      : null
    handleInsertMany(hierarchy.objectIds.map((objectId) => ({ axis, objectId })))
  }

  // Level-wise expand/collapse from the crosstab's per-axis level controls. One
  // SetDrillCollapse command is one undo step regardless of how many members the level
  // collapses, which is why the controls do not dispatch a DrillDown per member.
  const handleSetDrillLevel = (axis: SortableAxis, keys: readonly string[]) => {
    history.dispatchCommand({ type: "SetDrillCollapse", axis, keys })
  }

  const handleReplace = (objectId: string) => {
    if (!replaceTarget) return
    history.dispatchCommand({
      type: "ReplaceAxisItem",
      axis: replaceTarget.axis,
      objectId: replaceTarget.objectId,
      withObjectId: objectId,
    })
    setReplaceTarget(null)
  }

  const handleArmReplace = (target: ReplaceTarget) => {
    setReplaceTarget(target)
    announce(`Replace mode: choose a replacement object in Model Explorer, or press Escape to cancel.`)
  }

  const handleCancelReplace = () => {
    setReplaceTarget(null)
    announce("Replace canceled.")
  }

  const handleDescribe = (leaf: ExplorerLeaf) => {
    const typeText = leaf.dataType ? `, type ${leaf.dataType}` : ""
    announce(`${leaf.caption}, ${leaf.kind}, table ${leaf.tableName}${typeText}.`)
  }

  const handleInvalidDrop = (reason: string) => announce(`Invalid drop: ${reason}`)

  // Model Explorer's inline member browser shortcut for "drag column to Context Filters,
  // open the picker, select a value" (docs/ux/INTERACTIONS.md "Model Explorer"). ApplyFilter
  // requires objectId already be on the filters axis (analysisState.ts's ApplyFilter case),
  // so this is a two-command sequence; useReducer applies queued dispatches in order against
  // the latest state (historyStore.ts's "apply" case), so ApplyFilter here sees the AddAxisItem
  // just dispatched even though both come from the same handler invocation. Read filter state
  // fresh from history.definition.filters (not a stale closure) so an already-open expanded
  // member column keeps appending to a filter edited elsewhere since it was last rendered.
  const handleInsertMember = (objectId: string, member: MemberValue, dataType: string) => {
    const existing = history.definition.filters.find((filter) => filter.objectId === objectId)
    if (existing?.values.some((value) => value.key === member.key)) return // Already selected; no-op.

    if (!existing) {
      history.dispatchCommand({ type: "AddAxisItem", axis: "filters", objectId })
    }
    const mode = existing?.mode ?? "include"
    const values = [...(existing?.values ?? []), { type: dataType, key: member.key, caption: member.caption }]
    const columnCaption = explorerIndex?.describe(objectId)?.caption ?? objectId
    // Pre-empt the generic "Filter applied." text the lastCommandType effect would
    // otherwise announce for this ApplyFilter dispatch, with wording specific to this
    // shortcut (docs/ux/INTERACTIONS.md "Model Explorer").
    nextCommandAnnouncementRef.current = `${member.caption} added to ${columnCaption} filter.`
    history.dispatchCommand({ type: "ApplyFilter", objectId, mode, values })
  }

  // Batch form of handleInsertMember: several member values of ONE column added to Context
  // Filters in a single undoable gesture. Values already selected are skipped rather than
  // duplicated, so re-adding an overlapping selection is idempotent.
  const handleInsertMembers = (objectId: string, members: readonly MemberValue[], dataType: string) => {
    const existing = history.definition.filters.find((filter) => filter.objectId === objectId)
    const alreadySelected = new Set((existing?.values ?? []).map((value) => value.key))
    const fresh = members.filter((member) => !alreadySelected.has(member.key))
    if (fresh.length === 0) return

    const commands: AnalysisCommand[] = []
    if (!existing) commands.push({ type: "AddAxisItem", axis: "filters", objectId })
    commands.push({
      type: "ApplyFilter",
      objectId,
      mode: existing?.mode ?? "include",
      values: [
        ...(existing?.values ?? []),
        ...fresh.map((member) => ({ type: dataType, key: member.key, caption: member.caption })),
      ],
    })

    const columnCaption = explorerIndex?.describe(objectId)?.caption ?? objectId
    nextCommandAnnouncementRef.current = `${fresh.length} value${fresh.length === 1 ? "" : "s"} added to ${columnCaption} filter.`
    history.dispatchCommands(commands)
  }

  const handleEditFilter = (objectId: string) => {
    setEditingFilterObjectId(objectId)
  }

  // Returns focus to the persistent Context Filters chip that opened the editor (its DOM
  // node survives the ActionMenu item that was actually clicked unmounting when the menu
  // closes), per docs/ux/ACCESSIBILITY.md "Dialog close returns focus to invoker."
  const handleCloseFilterEditor = () => {
    const objectId = editingFilterObjectId
    setEditingFilterObjectId(null)
    if (objectId) {
      document.getElementById(`shelf-chip-filters-${objectId}`)?.focus()
    }
  }

  const isEmptyDefinition =
    history.definition.rows.length === 0 &&
    history.definition.columns.length === 0 &&
    history.definition.measures.length === 0 &&
    history.definition.filters.length === 0

  const selectedConnection = connections.find((c) => c.id === selectedId) ?? null

  return (
    <div className="app-shell">
      <header className="app-shell__product-bar">
        <div className="app-shell__brand">
          <span className="app-shell__brand-mark" aria-hidden="true">
            S
          </span>
          <div className="app-shell__brand-text">
            <span className="app-shell__title">SSAS Web Analysis Studio</span>
            <span className="app-shell__subtitle">SSAS Tabular · Self-service analysis</span>
          </div>
        </div>
        {connectionsError && (
          <span role="alert" className="app-shell__connections-error">
            {connectionsError}
          </span>
        )}
        <div className="app-shell__connection">
          <label htmlFor="connection-select">Connection</label>
          <select
            id="connection-select"
            value={selectedId ?? ""}
            onChange={(event) => {
              setSelectedId(event.target.value || null)
              setSavedAnalysis(null)
            }}
          >
            {connections.length === 0 && <option value="">No authorized connections</option>}
            {connections.map((connection) => (
              <option key={connection.id} value={connection.id}>
                {connection.displayName}
              </option>
            ))}
          </select>
        </div>
      </header>

      <div className="app-shell__toolbar" role="toolbar" aria-label="Command toolbar">
        <button type="button" className="button--ghost" onClick={history.undo} disabled={!history.canUndo}>
          <span aria-hidden="true">↶</span> Undo
        </button>
        <button type="button" className="button--ghost" onClick={history.redo} disabled={!history.canRedo}>
          <span aria-hidden="true">↷</span> Redo
        </button>
        <span className="app-shell__toolbar-divider" aria-hidden="true" />
        <button type="button" className="button--ghost" onClick={metadata.refresh} disabled={!selectedId}>
          <span aria-hidden="true">⟳</span> Refresh metadata
        </button>
        <button
          type="button"
          className="button--ghost"
          onClick={() => history.dispatchCommand({ type: "ResetWorkspace" })}
          disabled={isEmptyDefinition}
        >
          <span aria-hidden="true">⟲</span> Reset workspace
        </button>
        <span className="app-shell__toolbar-divider" aria-hidden="true" />
        <button
          type="button"
          onClick={query.runNow}
          disabled={!isQueryableDefinition(history.definition)}
          title={isQueryableDefinition(history.definition) ? undefined : NOT_QUERYABLE_HINT}
        >
          <span aria-hidden="true">▶</span> Run Query
        </button>
        <label className="app-shell__auto-run-toggle">
          <input
            type="checkbox"
            className="app-shell__switch"
            checked={autoRun}
            onChange={(event) => setAutoRun(event.target.checked)}
          />
          Auto-run
        </label>
        <span className="app-shell__toolbar-divider" aria-hidden="true" />
        <button
          type="button"
          className="button--secondary"
          onClick={handleSave}
          disabled={!selectedId || isEmptyDefinition || saveBusy}
        >
          {saveBusy ? "Saving…" : savedAnalysis ? `Save “${savedAnalysis.name}”` : "Save"}
        </button>
        <button
          type="button"
          className="button--ghost"
          onClick={() => {
            setSaveError(null)
            setSaveAsOpen(true)
          }}
          disabled={!selectedId || isEmptyDefinition || saveBusy}
        >
          Save As
        </button>
        <button type="button" className="button--ghost" onClick={() => setOpenDialogOpen(true)}>
          Open
        </button>
        <span className="app-shell__toolbar-divider" aria-hidden="true" />
        <span className="app-shell__export-menu">
          {exportBusy ? (
            <button type="button" className="button--navy" disabled>
              Exporting…
            </button>
          ) : (
            <ActionMenu
              label="Export"
              triggerLabel="Export"
              items={[
                {
                  key: "csv",
                  label: "Export as CSV",
                  onSelect: () => handleExport("csv"),
                  disabled: !selectedId || !isQueryableDefinition(history.definition),
                },
                {
                  key: "xlsx",
                  label: "Export as XLSX",
                  onSelect: () => handleExport("xlsx"),
                  disabled: !selectedId || !isQueryableDefinition(history.definition),
                },
              ]}
            />
          )}
        </span>
        {saveError && (
          <span role="alert" className="app-shell__connections-error">
            {saveError}
          </span>
        )}
        {exportError && (
          <span role="alert" className="app-shell__connections-error">
            {exportError}
          </span>
        )}
      </div>

      <div
        className={
          "app-shell__body" +
          (propertiesCollapsed ? " app-shell__body--properties-collapsed" : "") +
          (explorerCollapsed ? " app-shell__body--explorer-collapsed" : "")
        }
      >
        {explorerCollapsed ? (
          <div className="app-shell__rail app-shell__rail--left">
            <button
              type="button"
              className="app-shell__panel-toggle-button"
              onClick={() => setExplorerCollapsed(false)}
              aria-expanded={false}
              aria-label="Show Model Explorer"
            >
              ▸
            </button>
            <span className="app-shell__rail-label" aria-hidden="true">
              Model Explorer
            </span>
          </div>
        ) : (
          <div className="app-shell__explorer-wrap">
            <button
              type="button"
              className="app-shell__panel-toggle-button app-shell__explorer-collapse"
              onClick={() => setExplorerCollapsed(true)}
              aria-expanded={true}
              aria-label="Hide Model Explorer"
            >
              ◂
            </button>
            <ModelExplorer
              index={explorerIndex}
              status={metadata.status}
              errorMessage={metadata.error ? describeApiError(metadata.error) : null}
              onInsert={handleInsert}
              replaceTarget={replaceTarget}
              onReplace={handleReplace}
              onCancelReplace={handleCancelReplace}
              onDescribe={handleDescribe}
              onInsertMember={handleInsertMember}
              onInsertMany={handleInsertMany}
              onInsertHierarchy={handleInsertHierarchy}
              onInsertMembers={handleInsertMembers}
            />
          </div>
        )}

        <div className="app-shell__workspace">
          <section
            className={"query-builder" + (shelvesCollapsed ? " query-builder--collapsed" : "")}
            aria-label="Query builder"
          >
            <div className="query-builder__head">
              <span className="query-builder__title">Query builder</span>
              {shelvesCollapsed && (
                <span className="query-builder__summary">
                  {builderSummary(
                    history.definition.rows.length,
                    history.definition.columns.length,
                    history.definition.filters.length,
                    history.definition.measures.length,
                  )}
                </span>
              )}
              <button
                type="button"
                className="app-shell__panel-toggle-button"
                onClick={() => setShelvesCollapsed((collapsed) => !collapsed)}
                aria-expanded={!shelvesCollapsed}
              >
                {shelvesCollapsed ? "▸ Show shelves" : "▾ Hide shelves"}
              </button>
            </div>
            {!shelvesCollapsed && (
              <AxisShelves
                definition={history.definition}
                describe={(objectId) => explorerIndex?.describe(objectId)}
                dispatchCommand={history.dispatchCommand}
                replaceTarget={replaceTarget}
                onArmReplace={handleArmReplace}
                onCancelReplace={handleCancelReplace}
                onInvalidDrop={handleInvalidDrop}
                onEditFilter={handleEditFilter}
                onAddMember={handleInsertMember}
                onAddMany={handleInsertManyOnAxis}
                onAddHierarchy={handleInsertHierarchy}
                onAddMembers={handleInsertMembers}
              />
            )}
          </section>
          <CrosstabPanel
            hasModel={selectedId !== null}
            isQueryable={isQueryableDefinition(history.definition)}
            query={query}
            definition={history.definition}
            dispatchCommands={history.dispatchCommands}
            drill={history.definition.drill}
            onDrillDown={(axis, key) => history.dispatchCommand({ type: "DrillDown", axis, key })}
            onDrillUp={(axis, key) => history.dispatchCommand({ type: "DrillUp", axis, key })}
            onSetDrillLevel={handleSetDrillLevel}
          />
        </div>

        <aside
          className={"app-shell__properties" + (propertiesCollapsed ? " app-shell__properties--collapsed" : "")}
          aria-label="Properties"
        >
          <div className="app-shell__properties-header">
            {!propertiesCollapsed && <h2>Properties</h2>}
            <button
              type="button"
              className="app-shell__panel-toggle-button"
              onClick={() => setPropertiesCollapsed((collapsed) => !collapsed)}
              aria-expanded={!propertiesCollapsed}
              aria-label={propertiesCollapsed ? "Show Properties panel" : "Hide Properties panel"}
            >
              {propertiesCollapsed ? "◂" : "▸"}
            </button>
          </div>
          {propertiesCollapsed && (
            <span className="app-shell__rail-label" aria-hidden="true">
              Properties
            </span>
          )}
          {!propertiesCollapsed && (
            <AnalysisSettingsPanel
              definition={history.definition}
              describe={(objectId) => explorerIndex?.describe(objectId)}
              dispatchCommand={history.dispatchCommand}
            />
          )}
        </aside>
      </div>

      {saveAsOpen && (
        <NamePromptDialog
          headingId="save-as-heading"
          title="Save as"
          label="Name"
          initialValue={savedAnalysis?.name ?? ""}
          confirmLabel="Save"
          busy={saveBusy}
          errorMessage={saveError}
          onConfirm={handleSaveAs}
          onCancel={() => {
            setSaveAsOpen(false)
            setSaveError(null)
          }}
        />
      )}

      {openDialogOpen && <OpenAnalysisDialog onOpen={handleOpenAnalysis} onClose={() => setOpenDialogOpen(false)} />}

      {truncationNotice && (
        <TruncationDialog
          shownRowCount={truncationNotice.rows}
          truncatedByRowLimit={truncationNotice.byRow}
          truncatedByCellLimit={truncationNotice.byCell}
          warnings={truncationNotice.warnings}
          onDismiss={() => setTruncationNotice(null)}
        />
      )}

      {editingFilterObjectId && selectedId && (
        <MemberPicker
          key={editingFilterObjectId}
          modelId={selectedId}
          objectId={editingFilterObjectId}
          caption={explorerIndex?.describe(editingFilterObjectId)?.caption ?? editingFilterObjectId}
          initialMode={history.definition.filters.find((f) => f.objectId === editingFilterObjectId)?.mode ?? "include"}
          initialValues={history.definition.filters.find((f) => f.objectId === editingFilterObjectId)?.values ?? []}
          onApply={(mode, values) => {
            history.dispatchCommand({ type: "ApplyFilter", objectId: editingFilterObjectId, mode, values })
          }}
          onClear={() => {
            history.dispatchCommand({ type: "ClearFilter", objectId: editingFilterObjectId })
          }}
          onClose={handleCloseFilterEditor}
        />
      )}

      <footer className="app-shell__status-bar">
        <span>{selectedConnection ? selectedConnection.displayName : "No connection selected"}</span>
        <span>
          <span
            aria-hidden="true"
            className={
              "app-shell__status-dot" +
              (metadata.status === "ready"
                ? " app-shell__status-dot--ok"
                : metadata.status === "error" || metadata.status === "stale"
                  ? " app-shell__status-dot--error"
                  : "")
            }
          />{" "}
          Metadata: {metadata.status}
        </span>
        <span role="status" aria-live="polite" className="app-shell__live-region">
          {message}
        </span>
      </footer>
    </div>
  )
}

// Renders the crosstab region: connection/definition empty states, loading, the result
// grid, and refreshing/stale/error overlays. Keeps the last successful result visible
// while a re-run is in flight or fails (docs/architecture/FRONTEND.md "Query lifecycle";
// .claude/rules/frontend.md "Preserve the last successful result while a refresh runs or
// fails.").
function CrosstabPanel(props: {
  readonly hasModel: boolean
  readonly isQueryable: boolean
  readonly query: AnalysisQueryState
  // Canonical state + batched dispatch, forwarded straight through to CrosstabGrid for its
  // own contextual grid menu (TASK-0019) -- CrosstabPanel itself has no menu logic of its
  // own, it is purely a pass-through here.
  readonly definition: AnalysisDefinition
  readonly dispatchCommands: (commands: readonly AnalysisCommand[]) => void
  readonly drill: DrillState
  readonly onDrillDown: (axis: SortableAxis, key: string) => void
  readonly onDrillUp: (axis: SortableAxis, key: string) => void
  readonly onSetDrillLevel: (axis: SortableAxis, keys: readonly string[]) => void
}) {
  const { hasModel, isQueryable, query, definition, dispatchCommands, drill, onDrillDown, onDrillUp, onSetDrillLevel } = props
  // Presentation only, so it lives here as transient UI state rather than in the canonical
  // AnalysisDefinition -- same reasoning as CrosstabGrid's column widths. Compact is the
  // default: a nested row axis reads as a tree, the way a pivot table's Compact Form does.
  const [rowLayout, setRowLayout] = useState<RowLayout>("compact")

  if (!hasModel) {
    return (
      <div className="crosstab-placeholder" role="status">
        Select a connection to begin.
      </div>
    )
  }

  if (!isQueryable) {
    return (
      <div className="crosstab-placeholder" role="status">
        Add at least one measure and one row or column field.
      </div>
    )
  }

  if (!query.result) {
    if (query.status === "error") {
      return (
        <div className="crosstab-placeholder" role="alert">
          Could not run the query. {describeApiError(query.error)}
          {query.correlationId ? ` (correlation id: ${query.correlationId})` : ""}
        </div>
      )
    }
    return (
      <div className="crosstab-placeholder" role="status">
        Running query…
      </div>
    )
  }

  // A structurally valid result with genuinely zero matching rows/columns (e.g. every
  // fact row excluded by the current Context Filters) rendered as just the sticky header
  // rows with a totally blank body -- indistinguishable from a stuck/broken query, since
  // "rowAxis"/"columnAxis" both fall back to an empty array whenever that axis simply has
  // no fields configured too (the normal case for e.g. a measures-only query), only an
  // axis that DOES have fields but returned no members signals a genuinely empty result.
  const isEmptyResult =
    (query.result.rowFields.length > 0 && query.result.rowAxis.length === 0) ||
    (query.result.columnFields.length > 0 && query.result.columnAxis.length === 0)

  return (
    <div className="crosstab-panel">
      {query.status === "refreshing" && (
        <p role="status" className="crosstab-panel__banner">
          Refreshing…
        </p>
      )}
      {query.status === "stale" && (
        <p role="alert" className="crosstab-panel__banner crosstab-panel__banner--error">
          Showing the last successful result; the latest refresh failed. {describeApiError(query.error)}
          {query.correlationId ? ` (correlation id: ${query.correlationId})` : ""}
        </p>
      )}
      {/* Server-side warnings (row-axis/source-row/rendered-cell truncation, rows or
          columns hidden by suppression). The backend has always produced these on
          QueryResult.warnings, but nothing rendered them, so a result silently truncated
          at the configured axis limit looked exactly like a complete one -- the user saw
          fewer rows than the model actually has with no indication why. */}
      {query.result.warnings.length > 0 && (
        <div role="status" className="crosstab-panel__banner crosstab-panel__banner--warning">
          {query.result.warnings.map((warning) => (
            <p key={warning}>{warning}</p>
          ))}
        </div>
      )}
      {!isEmptyResult && (query.result.rowFields.length > 1 || query.result.columnFields.length > 1) && (
        <div className="crosstab-panel__levels">
          {query.result.rowFields.length > 1 && (
            <div className="drill-levels" role="group" aria-label="Rows layout">
              <span className="drill-levels__title">Rows layout</span>
              <button
                type="button"
                className="button--ghost drill-levels__button"
                aria-pressed={rowLayout === "compact"}
                onClick={() => setRowLayout("compact")}
              >
                Compact
              </button>
              <button
                type="button"
                className="button--ghost drill-levels__button"
                aria-pressed={rowLayout === "tabular"}
                onClick={() => setRowLayout("tabular")}
              >
                Tabular
              </button>
            </div>
          )}
          <DrillLevelControls
            axis="rows"
            members={query.result.rowAxis}
            fieldCount={query.result.rowFields.length}
            collapsedKeys={drill.collapsedRowKeys}
            onSetLevel={onSetDrillLevel}
          />
          <DrillLevelControls
            axis="columns"
            members={query.result.columnAxis}
            fieldCount={query.result.columnFields.length}
            collapsedKeys={drill.collapsedColumnKeys}
            onSetLevel={onSetDrillLevel}
          />
        </div>
      )}
      {isEmptyResult ? (
        <div className="crosstab-placeholder" role="status">
          No results for the current filters.
        </div>
      ) : (
        <CrosstabGrid
          result={query.result}
          drill={drill}
          rowLayout={rowLayout}
          onDrillDown={onDrillDown}
          onDrillUp={onDrillUp}
          definition={definition}
          dispatchCommands={dispatchCommands}
        />
      )}
    </div>
  )
}
