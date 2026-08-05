# TASK-0002 — Metadata explorer and workspace shell

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0002.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: completed
Owner: Unassigned
Risk: medium
Acceptance IDs: AC-02 (partial), AC-04 (partial), AC-14 (partial)
Created: 2026-08-02
Updated: 2026-08-02

## Objective

Implement the Phase 2 "Metadata and workspace shell" roadmap slice: an accessible
Model Explorer and workspace shell (product bar, command toolbar, axis shelves,
properties/status placeholders) in src/Web, backed by the existing
`GET /connections` and `GET /models/{modelId}/metadata` endpoints, with canonical
analysis state, a bounded undo/redo command history, pointer and keyboard insertion,
and defined empty/loading/stale/error behavior. Query execution, the DAX compiler, and
the crosstab grid remain out of scope (Phase 3, a separate slice).

## Context required

docs/architecture/FRONTEND.md, docs/architecture/ANALYSIS_STATE.md, docs/ux/WORKSPACE.md,
docs/ux/INTERACTIONS.md, docs/ux/ACCESSIBILITY.md, docs/architecture/API_CONTRACTS.md,
docs/project/ROADMAP.md (Phase 2), the existing src/Web TASK-0001 connectivity proof
and api client.

## Acceptance criteria

- [x] Model Explorer lists only visible tables/columns/measures for the selected
      model (SSAS OLS-hidden objects are already absent from the API response;
      modeler-hidden objects, `IsVisible: false`, are additionally filtered client-side
      and never rendered or insertable), supports search, and never exposes hidden
      metadata (AC-02, scoped to client display; SSAS-side enforcement is unchanged
      from TASK-0001).
- [x] Canonical analysis state stays independent of transient UI/result state; every
      axis gesture is a discrete, invertible command (AddAxisItem, RemoveAxisItem,
      MoveAxisItem, ReorderAxisItem, ReplaceAxisItem, ResetWorkspace) per
      docs/architecture/ANALYSIS_STATE.md.
- [x] Undo/redo works for at least 20 actions (AC-04, axis-editing portion; filters
      with member values, sort, drill, totals, suppression, and swap are later phases
      and intentionally not modeled yet).
- [x] Every drag/drop/menu/reorder/remove/replace interaction has a keyboard
      equivalent (AC-14, axis-editing portion); automated axe checks pass on the
      explorer, shelves, and shell.
- [x] Metadata fetch preserves the previous successful snapshot during a failed
      refresh and discards stale responses when the selected model changes mid-request.
- [x] Empty/loading/error states for connections and metadata match
      docs/ux/WORKSPACE.md, including the exact grid instruction text.
- [ ] Full ARIA treeview roving-tabindex and full pointer drag-and-drop parity via
      dnd-kit — partially met by a documented simplification (see Result).

## Probable files or modules

src/Web/src/state/*, src/Web/src/features/explorer/*, src/Web/src/features/shelves/*,
src/Web/src/features/common/ActionMenu.tsx, src/Web/src/features/workspace/AppShell.*,
src/Web/src/App.tsx, src/Web/src/index.css, src/Web/vite.config.ts, src/Web/package.json.

## Risks

- Backend `ModelMetadata` (src/Domain/Metadata/ModelMetadata.cs) has no hierarchies,
  display folders, descriptions, or synonyms yet; Model Explorer is built against
  Table > Column/Measure only. Search and hierarchy browsing per
  docs/ux/INTERACTIONS.md are therefore partially met until the backend contract
  grows; this is a backend gap, not something a frontend-only slice can fix.
- Native HTML5 drag-and-drop plus a small shared `ActionMenu` were used instead of
  dnd-kit/TanStack Query/Zustand (all "planned stack" per docs/project/TECH_STACK.md)
  to avoid introducing three new runtime dependencies in one slice. Recorded as
  ADR-011/ADR-012 in docs/DECISION_LOG.md; revisit when Phase 3/4 needs richer
  interaction or server-state caching.
- List virtualization is a small custom hook (`useWindowedList`), not a dependency,
  sized for this slice's cardinality. Revisit if the crosstab (Phase 3) needs the same
  mechanism at a larger scale (ADR-013).

## Plan

1. Canonical analysis state plus command reducer plus bounded undo/redo history
   (src/Web/src/state).
2. Metadata index (explorer tree plus object-authorization lookup) built from the
   existing ModelMetadata contract, filtering every non-visible object.
3. Revision-guarded metadata fetch hook (stale-response rejection, refresh preserves
   the previous result).
4. Model Explorer: search, expand/collapse, pointer drag, keyboard default-insertion
   (Enter), and a per-object action menu (Add to <shelf>, Information).
5. Axis shelves (Rows/Columns/Context Filters/Measures): drop targets, chip
   remove/reorder/move/replace, all with keyboard equivalents.
6. Workspace shell: product bar (connection picker), command toolbar
   (Undo/Redo/Reset/Refresh), properties/status-bar placeholders, a shared polite live
   region, and the WORKSPACE.md empty-state grid instruction.
7. Vitest plus Testing Library plus jest-axe test runner setup (none existed before);
   unit/component/accessibility tests for every module above.
8. Wire src/Web/src/App.tsx to the new shell; retain the Phase 0 connectivity-proof
   component, unwired, as a manual diagnostic (see src/Web/README.md).

## Required validation

- [x] Targeted tests (state, explorer, shelves, shell)
- [x] Lint
- [x] Type check
- [x] Unit tests
- [ ] Integration/E2E/security — not applicable; no backend/API/auth change in this slice
- [x] Build
- [x] Documentation audit
- [x] Diff review (self-reviewed; no separate reviewer role available in this session)

## Result

Implemented in src/Web only; no backend/API changes.

- `src/Web/src/state/analysisState.ts` — canonical `AnalysisDefinition` plus the
  `AddAxisItem`/`RemoveAxisItem`/`MoveAxisItem`/`ReorderAxisItem`/`ReplaceAxisItem`/
  `ResetWorkspace` command reducer (pure, returns a reason string instead of mutating
  on an invalid command).
- `src/Web/src/state/historyStore.ts` — `useAnalysisHistory` hook: bounded (20-entry)
  undo/redo history, resets on model change, exposes `lastError`/`lastCommandType` for
  live-region announcements.
- `src/Web/src/state/metadataIndex.ts` — builds the explorer tree and an
  `ObjectAuthorization` lookup from `ModelMetadata`, dropping every table/column/measure
  with `isVisible: false`.
- `src/Web/src/state/useModelMetadata.ts` — revision-guarded fetch; switching models
  clears data immediately (full context switch), `refresh()` keeps the previous
  metadata and marks `stale` on failure.
- `src/Web/src/state/liveAnnouncer.ts` — shared polite live-region hook.
- `src/Web/src/features/common/ActionMenu.tsx` — shared accessible menu button
  (Escape closes and returns focus to the trigger; Arrow keys navigate) used by both
  the explorer's per-object menu and shelf chips' "more actions" menu.
- `src/Web/src/features/explorer/ModelExplorer.tsx` + `useWindowedList.ts` — search,
  expand/collapse, double-click/Enter default insertion, native HTML5 drag, a
  per-object action menu (Add to Rows/Columns/Filters/Measures, Information), and a
  small custom windowing hook for the flattened node list.
- `src/Web/src/features/shelves/{AxisShelves,Shelf,ShelfChip}.tsx` — four shelves,
  HTML5 drop targets accepting both explorer-originated and shelf-to-shelf drags,
  chip remove (button or Delete key), reorder (Alt+ArrowLeft/Right or menu), move
  between axes (menu), and a two-step "Replace with..." (arm on the chip, then choose
  the replacement in Model Explorer; Escape cancels).
- `src/Web/src/features/workspace/AppShell.tsx` + `AppShell.css` — product bar
  (connection picker), command toolbar (Undo/Redo/Reset/Refresh metadata), the three
  main regions (explorer/shelves+placeholder/properties placeholder), a status bar,
  and the shared live region; the crosstab region shows the WORKSPACE.md empty-state
  instruction exactly ("Add at least one measure and one row or column field.") and a
  "ready, execution arrives in Phase 3" placeholder once satisfied.
- `src/Web/src/App.tsx` now renders `AppShell`. The Phase 0 connectivity-proof
  component (`src/features/connectionProof`) is left in place, unwired, as a manual
  diagnostic (see src/Web/README.md); it was not deleted because it remains useful for
  verifying the Negotiate/ADOMD path independent of the workspace UI.
- Removed the unused Vite template leftovers (`App.css`, `src/assets/*`) and
  simplified `index.css` to a plain reset; the demo-specific fixed-width centered
  `#root` styling was replaced by `AppShell.css`'s own layout.
- Added the frontend test runner: Vitest + `@testing-library/react` +
  `@testing-library/user-event` + `jest-axe` + jsdom (none existed before; recorded as
  a decision, see Documentation). 43 tests across 8 files cover empty/loading/error/
  stale states, search, default and menu-driven insertion, drag-and-drop payload
  handling, keyboard remove/reorder/move/replace, undo/redo including the 20-action
  bound, stale-metadata rejection, and automated accessibility (axe) checks.

### Skill contract compliance

- Canonical state independent of transient/result state — met. `AnalysisDefinition`
  never holds request/result data; UI-only state (search text, expanded tables,
  replace-arm target, live-region message) lives in component state, not in the
  reducer.
- Commands suitable for future undo/redo — met for the implemented subset (axis
  authoring). Filters-with-values, sort, drill, totals, suppression, and swap are
  intentionally not modeled yet (Phase 3/4); the `AnalysisCommand` union is written so
  adding them is additive.
- Preserve previous result during refresh/error; reject stale by revision — met for
  metadata (this slice's only network fetch). No query lifecycle exists yet (Phase 3).
- Keyboard equivalent for every drag/drop/menu/reorder/remove — met. Partially
  simplified: rows use plain Tab order (all `tabIndex={0}`) with ArrowUp/Down as an
  additional accelerator, rather than single-stop ARIA-treeview roving tabindex; this
  is fully keyboard operable but not the textbook single-tab-stop pattern the
  accessibility doc's "roving tab index ... where practical" language points to. Noted
  as a follow-up refinement, not silently claimed as full compliance.
- Virtualize metadata lists where cardinality requires — met via a small custom
  windowing hook (threshold-gated; small tables render unwindowed). No dependency was
  added.
- Semantic captions/labels; never expose hidden metadata or secrets — met. Every
  `isVisible: false` table/column/measure is dropped before it reaches any component;
  connection profiles never include server/catalog secrets (unchanged from
  TASK-0001's `ConnectionProfile` contract).
- Test empty/loading/stale/error/keyboard/large-list — met for empty/loading/error/
  keyboard; "stale" is covered for the metadata-refresh path; "large-list" is covered
  by the windowing hook's own range-computation unit tests, not by a rendered
  1000+-row explorer test (deferred; Adventure Works Internet Sales' actual
  dimension/column count was not available to size this precisely without a live
  connection in this session).
- Forbidden items avoided — no generic spreadsheet editing, no client-generated DAX,
  no silent invalid drops (every rejected command surfaces `lastError` and is
  announced), no clearing of results during refresh, no IBM Cognos/Analysis Studio
  visual cloning (original layout/copy throughout).

## Validation evidence

| Check | Command | Result | Evidence |
|---|---|---|---|
| Install (new dev deps) | `cd src/Web && npm install --save-dev vitest jsdom @testing-library/react @testing-library/jest-dom @testing-library/user-event jest-axe @types/jest-axe` | pass | added 137 packages, 0 vulnerabilities |
| Frontend unit/component tests | `cd src/Web && npm run test` (vitest run) | pass | Test Files 8 passed (8), Tests 43 passed (43); re-run 3x to confirm no flakiness after fixing two test-ordering races found during this session |
| Lint | `cd src/Web && npm run lint` | pass | oxlint, exit 0, no findings |
| Type check | `cd src/Web && npm run type-check` | pass | `tsc -b --noEmit`, no errors |
| Frontend build | `cd src/Web && npm run build` | pass | `tsc -b && vite build`; 30 modules, dist/ produced, no warnings |
| Frontend dependency check | `cd src/Web && npm audit` | pass | found 0 vulnerabilities |
| Backend build (regression check, no backend files changed) | `dotnet build SsasStudio.slnx --no-restore` | pass | Build succeeded, 0 Warning(s), 0 Error(s) |
| Backend unit tests (regression check) | `dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore` | pass | Passed 5, Failed 0, Skipped 0 |
| Docs check | `python scripts/audit-vibe-kit.py` | pass | see Documentation |

Integration tests (`dotnet test tests/Ssas.IntegrationTests`) were not re-run: this
slice made no backend/ADOMD change, so re-running was not required by
`.vibe/commands.yaml`'s conditional rule for that suite.

## Live verification and fixes (2026-08-02, follow-up)

The original slice above was validated with automated commands only (no browser, no
running backend). A follow-up session ran the real stack end to end (`dotnet run` +
`npm run dev`, headless-Chromium round trips) and found and fixed two real bugs this
had not caught:

- **Negotiate through the Vite dev proxy was actually broken, not just an open risk.**
  A proxied request returned `400` with an empty body and `connection: close`, while
  the same request straight to the API returned a clean `401` challenge. Negotiate/
  NTLM needs the challenge and the token-bearing retry on the same TCP connection; the
  default proxy agent opened a new one per request. Fixed in `src/Web/vite.config.ts`
  by giving the proxy a `node:http` `Agent({ keepAlive: true, maxSockets: 1 })`.
  Reproduced again after the fix: `GET /api/v1/connections` through the proxy now
  returns `200` with real connection data end to end. `src/Web/README.md` updated from
  "unverified" to the confirmed root cause and fix.
- **`AdomdSsasMetadataService.ReadTables` returned duplicate tables.**
  `MDSCHEMA_DIMENSIONS` returns one row per dimension per cube/perspective context, not
  one row per dimension; against the local Adventure Works Internet Sales model this
  produced 13 rows for 7 real tables (every table but `Customer` appeared twice), which
  the Model Explorer rendered as duplicate tree nodes (React duplicate-key warnings,
  confirmed in browser console). Fixed by deduplicating by name in
  `src/Infrastructure.Ssas/Metadata/AdomdSsasMetadataService.cs` (a dimension counts as
  visible if any of its duplicate rows says visible). Added a regression assertion to
  `tests/Ssas.IntegrationTests/AdomdMetadataProofTests.cs`
  (`GetMetadataAsync_ReturnsAtLeastOneVisibleTable` now also asserts no duplicate table
  names) since the prior test ("at least one visible table") did not catch this.

Re-verified after both fixes: `dotnet build SsasStudio.slnx` (0/0), `dotnet test
tests/Ssas.IntegrationTests` (10 passed, 2 skipped as before, including the new
duplicate-name assertion, against the real local SSAS instance), and a live browser
screenshot showing 7 correctly-named tables, a selected connection, real metadata, and
zero console errors.

**Second round, same session:** the user spotted duplicate columns by eye (screenshot
of `Geography` showing every column twice) that the table-name-only regression test
above did not cover. Same root cause, two more schema rowsets: `MDSCHEMA_HIERARCHIES`
(columns) and `MDSCHEMA_MEASURES` (measures) also return one row per item per cube/
perspective context. Fixed with the same per-parent dedupe-by-name approach in
`ReadColumnsByTable` and `ReadMeasuresByGroup`. Extended
`GetMetadataAsync_ReturnsAtLeastOneVisibleTable` to assert no duplicate column or
measure names within any table, not just no duplicate table names. Re-verified:
`dotnet build` (0/0), `dotnet test tests/Ssas.IntegrationTests` (10 passed, 2 skipped),
live fetch showing `Geography` with exactly 8 columns (was 16), and a screenshot with
`Geography` expanded confirming no duplicates and zero console errors.

## Documentation

Updated: docs/STATE.md, docs/tasks/CURRENT.md, this file, docs/DECISION_LOG.md
(ADR-011, ADR-012, ADR-013), .vibe/commands.yaml (new `test_frontend` command,
added to `required_for_commit`), src/Web/README.md (test runner, dev workflow,
Negotiate/Vite dev-server friction notes).

## Commit

Hash: (none - no Git repository exists yet in this folder; out of scope for this task per instructions)
Message:
