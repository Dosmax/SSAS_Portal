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
}

type HistoryAction =
  | { readonly type: "apply"; readonly command: AnalysisCommand; readonly authorization: ObjectAuthorization }
  | { readonly type: "undo" }
  | { readonly type: "redo" }
  | { readonly type: "reset"; readonly modelId: string | null }
  // Replaces the whole present definition (e.g. after opening a saved analysis,
  // TASK-0014) with a fresh, empty undo/redo history -- distinct from a single "apply",
  // since loading a saved analysis is not itself an undoable user gesture over the
  // PREVIOUS workspace state; it starts a new one.
  | { readonly type: "load"; readonly definition: AnalysisDefinition }

function createInitialHistory(modelId: string | null): HistoryState {
  return { past: [], present: createEmptyDefinition(modelId), future: [], lastError: null, lastCommandType: null }
}

function historyReducer(state: HistoryState, action: HistoryAction): HistoryState {
  switch (action.type) {
    case "reset":
      return createInitialHistory(action.modelId)

    case "apply": {
      const result = applyAnalysisCommand(state.present, action.command, action.authorization)
      if (!result.ok) {
        return { ...state, lastError: result.reason, lastCommandType: null }
      }
      const past = [...state.past, state.present].slice(-MAX_HISTORY)
      return { past, present: result.definition, future: [], lastError: null, lastCommandType: action.command.type }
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
  readonly dispatchCommand: (command: AnalysisCommand) => void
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
    dispatchCommand,
    undo,
    redo,
    loadDefinition,
  }
}
