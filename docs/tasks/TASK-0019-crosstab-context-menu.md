# TASK-0019 -- Crosstab contextual grid menu

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0019 or understanding the crosstab's right-click/keyboard context menu.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [BACKLOG.md](BACKLOG.md), [../architecture/ANALYSIS_STATE.md](../architecture/ANALYSIS_STATE.md), [../ux/ACCESSIBILITY.md](../ux/ACCESSIBILITY.md), [../ux/INTERACTIONS.md](../ux/INTERACTIONS.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Done -- implementation complete, automated validation complete, PO manual smoke validation passed.
Owner: Unassigned
Risk: medium (.vibe/risk-policy.yaml "analysis-state command" / "new component" -> developer + test-engineer + code-reviewer; no auth/DAX/identity surface touched)
Acceptance IDs: none numbered (user-requested feature, second cycle of a two-cycle request; first cycle already committed and untouched)
Created: 2026-08-12
Updated: 2026-08-12

## Objective

Add a reusable, accessible contextual menu to the crosstab grid (right-click, Shift+F10,
the ContextMenu key, and a visible three-dot trigger) offering scoped actions on hierarchy
members, row/column field headers, measure cells, and measure headers -- all expressed as
existing canonical AnalysisCommands so they flow through the same validation, undo/redo,
Auto-run, and announcement pipeline every other gesture already uses. No new client-side
state, no second filter/sort mechanism, no DAX generated in the browser.

## Discovery findings

- Canonical state (state/analysisState.ts): AnalysisCommand already covers every
  primitive this feature needs -- AddAxisItem/RemoveAxisItem/MoveAxisItem/
  ReorderAxisItem (works for rows/columns/measures; filters excluded from Move),
  ApplyFilter/ClearFilter (filters already carry mode: "include"|"exclude"),
  ChangeSort/ClearSort, DrillDown/DrillUp/SetDrillCollapse. Nothing new was added
  to this file -- every menu action is one or more of these commands.
- EXCLUDE FILTER MODE -- CONFIRMED ALREADY FULLY WIRED END TO END, NO CONTRACT CHANGE
  NEEDED. FilterAxisItem.mode: "include" | "exclude" exists client-side
  (analysisState.ts) and server-side (src/Domain/Query/AnalysisDefinition.cs,
  FilterAxisItem(string ObjectId, string Mode, ...)), ApplyFilter already threads
  mode through, and features/shelves/MemberPicker.tsx already has a working
  include/exclude radio group wired to it. "Keep only this value" / "Exclude this value"
  from the new context menu dispatch the exact same ApplyFilter command the existing
  member picker does, with mode: "include" / "exclude" respectively -- no parallel
  filter mechanism, no server change.
- Undo/redo and batching (state/historyStore.ts): dispatchCommands (plural) applies
  several commands as ONE undo step; AppShell.tsx's handleInsertMembers is the existing
  precedent for "add-axis-item then apply-filter as one gesture". Every multi-command menu
  action (hierarchy move/remove/add-to-filters, keep-only/exclude that needs an implicit
  AddAxisItem first) uses dispatchCommands for exactly this reason -- one undo entry per
  menu click, never a silent partial state.
- Announcements are already generic. AppShell.tsx's commandAnnouncement(type) covers
  every command type this feature dispatches. No new announcement wiring was needed;
  opening/closing the menu itself dispatches nothing, so it never announces.
- Auto-run. Every action dispatches through the same history.dispatchCommand(s) the
  rest of the app already uses; useAnalysisQuery reacts to history.definition changes
  exactly as it does today. The context menu has no Auto-run-specific code at all.
- CrosstabGrid.tsx / compactRows.ts / drillLevels.ts. Compact layout already promotes a
  redundant ragged parent/leaf pair to a single row carrying the LEAF's own originalIndex/
  key (compactRows.ts's documented compression), so a member-scoped action resolved from a
  compact-layout row already acts on the promoted leaf for free -- no extra logic needed
  for that requirement. drillLevels.ts already has subtotalBoundary, collapseKeyFor,
  collapseKeysForLevel, isHiddenByCollapse; two new pure helpers were added there
  (branchDescendants, directChildren) for the member-scoped "expand/collapse entire
  branch" and "expand one level below" actions -- same module, same key encoding.
- features/common/ActionMenu.tsx. Anchor-relative, roving-tabindex keyboard model
  (ArrowUp/Down, Escape returns focus, Tab closes). Reused as the interaction MODEL for
  the new ContextMenu, but not reused as the component itself: ActionMenu has no concept
  of pointer position, viewport clamping, outside-click, or scroll-close. Building a
  second, purpose-built, still-reusable component (features/common/ContextMenu.tsx) was
  judged cleaner than overloading ActionMenu with an anchor-vs-position dual mode.
- AppShell.tsx. CrosstabPanel already owns rowLayout and wires onDrillDown/onDrillUp/
  onSetDrillLevel to history.dispatchCommand. It now also receives definition and
  dispatchCommands (history.dispatchCommands) and forwards both to CrosstabGrid, which is
  the only new plumbing AppShell needed.

## Design decisions

1. Action resolution is a pure module, separate from rendering.
   features/crosstab/crosstabContextMenu.ts exports resolveContextMenu(target, ctx),
   a pure function from a ClickTarget discriminated union plus the current
   AnalysisDefinition/QueryResult/rowLayout to a list of menu sections/items, each item
   holding a label, a disabled flag, and either commands: readonly AnalysisCommand[] or a
   copy: () => void side effect (the two copy actions touch no analysis state).
   features/common/ContextMenu.tsx only ever renders {label, disabled, onSelect} -- it has
   no idea what a "hierarchy member" or a "measure cell" is.
2. ClickTarget discriminated union (crosstabContextMenu.ts):
   {kind:"member", axis, member, fieldIndex} | {kind:"fieldHeader", axis, fieldIndex} |
   {kind:"measureCell", rowMember, columnMember, measure} |
   {kind:"measureHeader", measure}. fieldIndex is null on a member target for the Grand
   Total (boundary 0, no single field to act on) and on a fieldHeader target for Compact
   layout's one combined tree-column header (which represents every field of that axis at
   once, not one specific level).
3. Full semantic identity only. Every filter/sort/move/remove command is built from
   AxisFieldDescriptor.objectId/dataType (from QueryResult.rowFields/columnFields/
   measures, never from a caption) and AxisMember.values/rolledUpFields (never
   displayValues). FilterValue.key/type come from member.values[fieldIndex] and the
   field's own dataType, exactly mirroring what MemberPicker/handleInsertMember already
   send.
4. A genuinely-blank (real, non-rollup) member value cannot be filtered -- action
   disabled, not a fake filter. DaxLiteralSerializer.Serialize (server) throws on a null
   rawValue; there is no BLANK()-safe path in the existing FilterValue contract
   (Type/Key/Caption, Key is a non-nullable string both client- and server-side), and
   inventing one would be exactly the "parallel filter mechanism" the brief prohibits.
   "Keep only this value" / "Exclude this value" / "Add value to Context Filters" are
   therefore disabled (present, disabled: true, dispatch nothing) whenever the target
   field's own value is null and not a subtotal rollup (a real "(Blank)" member,
   compactRows.ts's "fact 3"). Expand/collapse/branch actions are unaffected -- they use
   the member's values prefix key, which already has a dedicated non-colliding NULL
   sentinel in drillLevels.ts's joinValuePrefix, so a real blank member's drill identity
   works correctly today and needed no change.
5. "Keep only this row member" / "Exclude this row member" (measure cell) act on the
   row's own deepest/most-specific field only, i.e. exactly what "Keep only/Exclude this
   value" does from a member's own context menu (fieldIndex = subtotalBoundary(rowMember)
   - 1). A full multi-field "exclude this exact row combination" cannot be expressed by the
   existing per-column FilterAxisItem contract: mode "exclude" on two different columns
   independently excludes any row matching EITHER column's value (a union), not the AND
   combination a single row actually represents. Building that would require either a new
   composite-filter contract (out of scope) or emitting DAX-shaped logic client-side
   (explicitly prohibited). Documented here rather than silently under-scoped.
6. Field header actions target one field in Tabular layout; the whole axis
   ("hierarchy") in Compact layout. Compact's combined header (compactColumnHeading)
   already collapses multiple levels of one hierarchy into a single caption for display;
   its context menu mirrors that by batching Move/Add-to-Filters/Remove across every field
   currently on that axis (one dispatchCommands call, one undo step) and by sorting on the
   OUTERMOST field (rows[0]/columns[0]) as the representative sort target, since the
   existing sorts[] contract only supports one label sort per axis by one field. The same
   "whole axis" batch actions (Move hierarchy to Rows/Columns, Add hierarchy to Context
   Filters, Remove hierarchy) are also offered from a MEMBER's context menu regardless of
   layout, since "hierarchy" is a property of the axis's field composition, not of any one
   visual row.
7. Measure header sort targets Rows if the analysis has row fields, else Columns.
   The existing sorts[] contract has one sort per axis; clicking a measure header's
   "Sort ascending" is the classic "sort rows by this column's values" pivot gesture, so it
   targets rows when available, falling back to columns only when the analysis has no row
   fields at all.
8. Expand-related member actions reuse collapseKeysForLevel/SetDrillCollapse wherever
   the requested scope is "a whole level", and two new pure helpers (branchDescendants,
   directChildren in drillLevels.ts) wherever the scope is "one member's own branch":
   "Expand entire branch"/"Collapse entire branch" add/remove the member's own key plus
   every subtotal-capable descendant's key; "Expand one level below" uncollapses the
   member itself and collapses exactly its direct children. All three still resolve to a
   single SetDrillCollapse command (one undo step), never a burst of per-member
   DrillDown/DrillUp commands.
9. No cell-level grid keyboard navigation was added. The brief's "Arrow keys, Home/End,
   Enter/Space" requirement is scoped to navigating the OPEN menu's own items (the standard
   APG menu pattern), not to adding arrow-key traversal across crosstab cells -- the grid's
   body td cells were not keyboard-focusable before this task and still are not. Instead,
   every eligible cell/header renders one small three-dot trigger button
   (crosstab-grid__context-trigger, revealed on hover/focus, always in the accessibility
   tree and tab order) that is the keyboard/touch path to the same menu a right-click opens;
   Shift+F10/the ContextMenu key are handled on that same button. Mouse right-click
   (onContextMenu) is attached to the cell/header itself and needs no focus at all.
10. Menu listeners are scoped, not global-until-unmount-of-the-app. ContextMenu is only
    mounted while open ({menuState && <ContextMenu ... />} in CrosstabGrid), so its
    outside-pointerdown/scroll-close document/window listeners are added on mount and
    removed on unmount by construction -- there is exactly one live listener pair at a
    time, never one per cell.
11. Query-change closes the menu. CrosstabGrid closes the menu (clears menuState) in an
    effect keyed on result.stateRevision, so a re-run (Auto-run or manual) never leaves a
    menu open over stale rows/columns.

## Out of scope (recorded in BACKLOG.md, not implemented here)

Drill-through/show details, measure formatting, advanced conditional filters, Top/Bottom N
from the menu, comments/annotations, export selected branch only, pin/freeze columns,
calculation creation, and full multi-field "exclude this exact row combination" (see
design decision 5).

## Probable files or modules

- src/Web/src/features/crosstab/drillLevels.ts (+ test) -- two new pure helpers.
- src/Web/src/features/crosstab/crosstabContextMenu.ts (+ test) -- new, action resolution.
- src/Web/src/features/common/ContextMenu.tsx (+ test) -- new, reusable rendering.
- src/Web/src/features/crosstab/CrosstabGrid.tsx (+ test) -- wiring, triggers, target
  construction.
- src/Web/src/features/crosstab/crosstab.css -- trigger/menu styles (tokens only).
- src/Web/src/features/workspace/AppShell.tsx -- pass definition/dispatchCommands through
  CrosstabPanel to CrosstabGrid.
- docs/tasks/BACKLOG.md, docs/tasks/CURRENT.md -- out-of-scope list, active-task index.

## Required validation

Implementation: complete. Automated validation: complete. Manual validation: pending.
Environment-blocked: one suite (below).

- [x] Unit tests -- menu component (12) + action resolver (20) + drill branch helpers (5)
- [x] Integration tests -- 23 added in CrosstabGrid.test.tsx, driving real DOM events
      (contextmenu, Shift+F10, ContextMenu key, Escape, outside pointerdown, click) and
      asserting the canonical commands actually dispatched; 3 of them drive a REAL
      useAnalysisHistory store so Undo/Redo is proven against canonical state, not a mock
- [x] lint, type_check, format_check
- [x] test_frontend, test_unit, test_persistence
- [x] build (backend + frontend)
- [x] docs_check + link check
- [x] security_check (dotnet vulnerable packages)
- [ ] BLOCKED BY ENVIRONMENT -- test_integration: 24 of 242 tests fail on
      SocketException/XmlaClient.GetTcpClient because tests/Ssas.IntegrationTests targets a
      localhost "Adventure Works Internet Sales" catalog that does not exist on this
      machine. 216 pass (pure validator/compiler), 2 skipped per ADR-010. Not caused by
      this task, which touches no backend code.
- [x] PO manual smoke validation: PASS -- context menu and principal actions verified in
      the real application; no visible defect observed.
      Scope note, stated deliberately: this was a smoke validation carried out by the PO
      against the running app at http://localhost:5173, NOT a scenario-by-scenario sign-off.
      The 15 checklist scenarios were handed over as a guide; there is no per-scenario
      evidence, and none is claimed here. No browser-automation tool is installed on this
      machine, so no automated end-to-end run backs it either.

## Result

Implemented and automatically validated; NOT committed, pending the manual browser gate.

### Recovery from the interrupted run

The first implementation attempt terminated on an API network error. Recovery found and
fixed four objective defects in what it left behind:

1. Four dead imports (`act`, `user`, `userEvent`, `createEmptyDefinition`) broke
   `type_check` outright -- the run stopped mid-edit while writing tests.
2. The task file claimed `[x]` for validations that never ran, with an empty evidence
   table. Corrected to state exactly what did and did not execute.
3. **Two sources of truth for drill state.** `resolveContextMenu` read
   `definition.drill` while the grid renders from its own `drill` prop. They agree in
   the app only because AppShell happens to feed both from `history.definition`; a caller
   passing `drill` alone would get "Collapse" offered on an already-collapsed row.
   `ResolveContextMenuContext` now takes the drill the grid is actually rendering.
4. **Unhandled Clipboard rejection.** `void navigator.clipboard?.writeText(...)` leaves
   an unhandled promise rejection when the API rejects (denied permission, insecure
   context). Now caught and ignored deliberately, with the reasoning recorded in code.

Also aligned menu labels to the required explicit scope: "Expand/Collapse this member",
"Remove from analysis", "Move measure left/right", "Remove measure".

### Deliberate deviations

- **Shift+F10 opens from the trigger button, not from a focused cell.** The brief asks for
  "from the focused cell", but this grid has no focusable cells: the project explicitly
  declined the treegrid roving-tabindex keyboard model (see STATE.md, accessibility slice).
  The always-present per-cell trigger button is the one keyboard stop, and it carries both
  Shift+F10 and the ContextMenu key. Adding `tabIndex` to every cell would create hundreds
  of tab stops for no navigation model.
- **Auto-run on/off has no menu-specific test.** The menu contains no Auto-run code path at
  all: every action goes through `history.dispatchCommands`, exactly like every existing
  gesture, and `useAnalysisQuery` reacts to the definition change as it always has.
  Testing it would re-test `useAnalysisQuery` through a large AppShell API harness. Listed
  in the manual checklist instead.

### Known residual risks

- **Axis sibling ordering is non-deterministic** without an explicit sort, because
  SUMMARIZECOLUMNS carries no ORDER BY guarantee. Menu actions are keyed on member values,
  so they resolve correctly regardless, but two runs can list siblings differently. Tracked
  as TASK-0018 (define the default axis ordering contract); deliberately NOT worked around
  inside this task.
- **`npm audit` reports 1 high finding in `nanoid`** -- a transitive DEVELOPMENT
  dependency pulled in through Vite. Pre-existing: no dependency was added, removed, or
  upgraded by this task, and `package.json`/`package-lock.json` are untouched here.
  Tracked as TASK-0020 for investigation before production.
- `test_integration` cannot run in this environment (see above). Nothing in this task
  touches backend, SSAS-adapter, persistence, authentication, or authorization code, so the
  suite's inability to run does not leave this feature unverified -- but it does mean the
  suite's own 24 connection-dependent proofs stayed unexecuted.
