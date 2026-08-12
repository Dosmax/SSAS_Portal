// Undo/redo wrapper around analysisState commands.
// Contract: docs/architecture/ANALYSIS_STATE.md ("Undo/redo stores commands or
// before/after semantic snapshots; query results are excluded. MVP target: at least
// 20 actions.") and docs/architecture/FRONTEND.md ("Do not mix remote results into
// undo/redo state.").
//
// Only canonical AnalysisDefinition snapshots are kept here. Query/result/transient UI
// state never enters this module.

import { useCallback, useEffect, useReducer } from "react"
import type { AnalysisCommand, AnalysisDefinition, ObjectAuthorization } from "./analysisState"
import { EMPTY_DRILL, applyAnalysisCommand, createEmptyDefinition } from "./analysisState"

export const MAX_HISTORY = 20

interface HistoryState {
  readonly past: readonly AnalysisDefinition[]
  readonly present: AnalysisDefinition
  readonly future: readonly AnalysisDefinition[]
  readonly lastError: string | null
  readonly lastCommandType: AnalysisCommand["type"] | "Undo" | "Redo" | null
  // How many commands the last gesture actually applied (1 for a normal single command,
  // 0..n for a batch). Lets a caller that submitted n commands announce "4 added, 1
  // skipped" without re-running validation it does not own.
  readonly lastAppliedCount: number
  // Increments on every processed user gesture, including ones that changed nothing
  // (a fully rejected command or batch). Callers that stash per-gesture context before
  // dispatching -- e.g. AppShell's announcement refs -- key their effect on this so the
  // effect fires exactly once per gesture even when neither lastCommandType nor the
  // definition ends up changing, and so stale context can never leak into a later one.
  readonly gestureId: number
}

type HistoryAction =
  | { readonly type: "apply"; readonly command: AnalysisCommand; readonly authorization: ObjectAuthorization }
  // One user gesture that expands into several commands (dropping a multi-selection from
  // the Model Explorer, adding several member values at once) -- applied in order but
  // pushed onto the undo stack as a SINGLE entry, so one Undo reverses the whole gesture
  // and a 6-field drop does not consume 6 of the 20 history slots.
  | { readonly type: "apply-many"; readonly commands: readonly AnalysisCommand[]; readonly authorization: ObjectAuthorization }
  | { readonly type: "undo" }
  | { readonly type: "redo" }
  | { readonly type: "reset"; readonly modelId: string | null }
  // Replaces the whole present definition (e.g. after opening a saved analysis,
  // TASK-0014) with a fresh, empty undo/redo history -- distinct from a single "apply",
  // since loading a saved analysis is not itself an undoable user gesture over the
  // PREVIOUS workspace state; it starts a new one.
  | { readonly type: "load"; readonly definition: AnalysisDefinition }

function createInitialHistory(modelId: string | null): HistoryState {
  return {
    past: [],
    present: createEmptyDefinition(modelId),
    future: [],
    lastError: null,
    lastCommandType: null,
    lastAppliedCount: 0,
    gestureId: 0,
  }
}

function historyReducer(state: HistoryState, action: HistoryAction): HistoryState {
  switch (action.type) {
    case "reset":
      return createInitialHistory(action.modelId)

    case "apply": {
      const result = applyAnalysisCommand(state.present, action.command, action.authorization)
      if (!result.ok) {
        return { ...state, lastError: result.reason, lastCommandType: null, lastAppliedCount: 0, gestureId: state.gestureId + 1 }
      }
      const past = [...state.past, state.present].slice(-MAX_HISTORY)
      return {
        past,
        present: result.definition,
        future: [],
        lastError: null,
        lastCommandType: action.command.type,
        lastAppliedCount: 1,
        gestureId: state.gestureId + 1,
      }
    }

    // Partial success is deliberate and mirrors single-command behavior: each command is
    // validated against the definition the previous one produced, and a rejected command
    // (an unauthorized object, a duplicate field already on that shelf) is skipped rather
    // than failing the whole gesture -- dropping 5 fields where 1 is already on the shelf
    // adds the other 4. `lastError` stays null whenever anything landed, since the gesture
    // as a whole succeeded; callers compare `lastAppliedCount` against how many commands
    // they submitted to report skips honestly. Only an all-rejected batch is an error, and
    // then nothing is pushed onto the undo stack.
    case "apply-many": {
      let present = state.present
      let applied = 0
      let firstError: string | null = null
      for (const command of action.commands) {
        const result = applyAnalysisCommand(present, command, action.authorization)
        if (!result.ok) {
          firstError ??= result.reason
          continue
        }
        present = result.definition
        applied += 1
      }
      if (applied === 0) {
        return { ...state, lastError: firstError, lastCommandType: null, lastAppliedCount: 0, gestureId: state.gestureId + 1 }
      }
      const past = [...state.past, state.present].slice(-MAX_HISTORY)
      return {
        past,
        present,
        future: [],
        lastError: null,
        lastCommandType: action.commands[0].type,
        lastAppliedCount: applied,
        gestureId: state.gestureId + 1,
      }
    }

    case "undo": {
      if (state.past.length === 0) return state
      const previous = state.past[state.past.length - 1]
      return {
        past: state.past.slice(0, -1),
        present: previous,
        future: [state.present, ...state.future],
        lastError: null,
        lastCommandType: "Undo",
        lastAppliedCount: 1,
        gestureId: state.gestureId + 1,
      }
    }

    case "redo": {
      if (state.future.length === 0) return state
      const [next, ...rest] = state.future
      return {
        past: [...state.past, state.present].slice(-MAX_HISTORY),
        present: next,
        future: rest,
        lastError: null,
        lastCommandType: "Redo",
        lastAppliedCount: 1,
        gestureId: state.gestureId + 1,
      }
    }

    case "load":
      // A fetched/saved AnalysisDefinition's JSON never contains `drill` (client-only,
      // not part of the server contract -- see EMPTY_DRILL's doc comment), so it must be
      // backfilled here. Without this, the very next command crashes finalizeDefinition,
      // which unconditionally reads next.drill.collapsedRowKeys.
      return {
        past: [],
        present: { ...action.definition, drill: action.definition.drill ?? EMPTY_DRILL },
        future: [],
        lastError: null,
        lastCommandType: null,
        lastAppliedCount: 0,
        gestureId: state.gestureId + 1,
      }

    default:
      return state
  }
}

export interface AnalysisHistory {
  readonly definition: AnalysisDefinition
  readonly canUndo: boolean
  readonly canRedo: boolean
  readonly lastError: string | null
  readonly lastCommandType: HistoryState["lastCommandType"]
  readonly lastAppliedCount: number
  readonly gestureId: number
  readonly dispatchCommand: (command: AnalysisCommand) => void
  // Applies several commands as ONE undoable gesture (a multi-selection dropped on a
  // shelf, several member values added at once). Commands are validated in order against
  // each other's output; rejected ones are skipped, and `lastAppliedCount` reports how
  // many landed. An empty array is a no-op.
  readonly dispatchCommands: (commands: readonly AnalysisCommand[]) => void
  readonly undo: () => void
  readonly redo: () => void
  // Loads a full AnalysisDefinition (a reopened saved analysis, TASK-0014) as a fresh
  // present state with empty undo/redo history. Callers are responsible for first
  // switching the selected connection to definition.modelId when it differs from the
  // currently selected one -- see AppShell.tsx's handleOpenSavedAnalysis for the ordering
  // this relies on (the reset-on-modelId-change effect below always runs before any
  // caller-declared effect that then calls loadDefinition, per React's "effects run in
  // declaration order within one commit" guarantee).
  readonly loadDefinition: (definition: AnalysisDefinition) => void
}

/**
 * Owns the canonical AnalysisDefinition plus a bounded undo/redo history for one
 * selected model. Switching modelId resets the workspace and history: object IDs never
 * carry across models (docs/architecture/ANALYSIS_STATE.md "Object IDs must belong to
 * the selected model and effective metadata snapshot").
 */
export function useAnalysisHistory(modelId: string | null, authorization: ObjectAuthorization): AnalysisHistory {
  const [state, dispatch] = useReducer(historyReducer, modelId, createInitialHistory)

  useEffect(() => {
    dispatch({ type: "reset", modelId })
    // Only re-run when the selected model changes; authorization changes with metadata
    // refresh but should not silently wipe user-authored shelves.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [modelId])

  const dispatchCommand = useCallback(
    (command: AnalysisCommand) => {
      dispatch({ type: "apply", command, authorization })
    },
    [authorization],
  )

  const dispatchCommands = useCallback(
    (commands: readonly AnalysisCommand[]) => {
      if (commands.length === 0) return
      dispatch({ type: "apply-many", commands, authorization })
    },
    [authorization],
  )

  const undo = useCallback(() => dispatch({ type: "undo" }), [])
  const redo = useCallback(() => dispatch({ type: "redo" }), [])
  const loadDefinition = useCallback(
    (definition: AnalysisDefinition) => dispatch({ type: "load", definition }),
    [],
  )

  return {
    definition: state.present,
    canUndo: state.past.length > 0,
    canRedo: state.future.length > 0,
    lastError: state.lastError,
    lastCommandType: state.lastCommandType,
    lastAppliedCount: state.lastAppliedCount,
    gestureId: state.gestureId,
    dispatchCommand,
    dispatchCommands,
    undo,
    redo,
    loadDefinition,
  }
}
