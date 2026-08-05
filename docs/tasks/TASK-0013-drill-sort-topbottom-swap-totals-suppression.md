# TASK-0013 -- Drill, sort, overall Top/Bottom, swap, totals, suppression

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0013.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md), [../architecture/ANALYSIS_STATE.md](../architecture/ANALYSIS_STATE.md), [TASK-0005-dax-compiler-sorting-and-top-bottom-n.md](TASK-0005-dax-compiler-sorting-and-top-bottom-n.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: implementation + validation complete; independent security-reviewer/
code-reviewer pass performed in a follow-up session, and all findings from that pass have
been fixed and re-validated -- see "Independent review findings and fixes" below. TASK-0013
is now fully closed against `.vibe/risk-policy.yaml`'s high-risk requirement.
Owner: Unassigned
Risk: high (new logic in `Infrastructure.Ssas`/`SsasQueryResultTransformer`, adjacent to
the DAX compiler, per `.vibe/risk-policy.yaml`); the frontend-only slices (sort/Top-Bottom
UI, totals/suppression UI, swap axes, drill) are individually medium risk but the task as
a whole inherits the backend suppression piece high-risk classification
Acceptance IDs: AC-08, AC-09, AC-10 (new); AC-04, AC-07 (touched, no regression)
Created: 2026-08-03
Updated: 2026-08-03 (independent review findings fixed)

## Objective

Close the remaining Phase 4 backlog slice: drill (expand/collapse), sort UI, overall
Top/Bottom N UI, swap axes, totals UI, and suppression -- both the UI to control the
already-existing `Totals`/`Sorts`/`TopBottom` backend support (TASK-0003/0005), and the
suppression feature itself, which turned out to be unimplemented past flag-plumbing (see
"Scope discovery" below).

## Scope discovery (before implementation)

Discovery found the backlog line description assumed more backend-done-ness than was
actually true:

- **Totals** (`ROLLUPADDISSUBTOTAL`) was already fully implemented in `SsasDaxCompiler`/
  `SsasQueryResultTransformer` since TASK-0003. Only its UI was missing.
- **Sorts**/**TopBottom** were fully implemented in TASK-0005. Only their UI was missing.
- **Suppression** was NOT implemented despite `SuppressionFlags` existing on
  `AnalysisDefinition`/`ValidatedAnalysis` since TASK-0003: the flags were hashed into the
  fingerprint but `QueryPlan` never even carried them, and
  `SsasQueryResultTransformer` had no suppression logic at all. This was a genuine gap,
  not a UI-only slice, and is why this task is classified high-risk.
- **Drill** (AC-08 "expand/collapse hierarchy") cannot mean SSAS attribute/user-hierarchy
  drill: `ModelMetadata` (`src/Domain/Metadata/ModelMetadata.cs`) is still Table >
  Column/Measure only, with no hierarchy concept (a known, documented gap since TASK-0002/
  0003). Implemented instead as expand/collapse of the crosstab existing multi-field
  axis nesting (a parent subtotal row/column hides/reveals its deeper detail members),
  using only data SSAS already returns via `ROLLUPADDISSUBTOTAL` when
  `totals.subtotals` is on -- a purely client-side rendering decision requiring zero
  backend/DAX change. True SSAS-hierarchy drill remains blocked on the metadata contract
  gaining hierarchies, unchanged from before this task.

## Context required

`docs/architecture/DAX_COMPILER.md` ("Totals/subtotals", "Suppression"),
`docs/architecture/ANALYSIS_STATE.md` (commands list, now includes `ClearSort`/
`ClearTopBottom`), `docs/ux/INTERACTIONS.md` ("Axis shelves", "Crosstab", "Settings"),
`docs/project/MVP_ACCEPTANCE.md` (AC-08/09/10), the TASK-0005 compiler/validator shape,
existing frontend state/shelf/crosstab components from TASK-0002/0003/0004.

## Acceptance criteria

- [x] Blank/zero row and column suppression is actually applied server-side, after
      execution, per documented distinct semantics (blank = real `BLANK`/no fact; zero =
      every non-blank cell is a genuine numeric zero) -- never corrupting subtotal/grand
      total rows, which are never suppression candidates regardless of their own value.
- [x] Sort UI: a Rows/Columns field chip can set/clear an ascending or descending label
      sort on its own axis directly from its action menu, with a visible sort-state
      indicator on the chip (docs/ux/INTERACTIONS.md "Chips show ... sort state"); the
      analysis settings panel can additionally sort either axis by any measure.
- [x] Overall Top/Bottom N UI: settings panel form (axis, measure, direction, count) wired
      to the existing `SetTopBottom`/`ClearTopBottom` backend contract.
- [x] Totals UI: three checkboxes (row totals, column totals, subtotals) wired to the
      existing `Totals` backend contract.
- [x] Suppression UI: four checkboxes (blank rows/columns, zero rows/columns) wired to the
      now-implemented backend suppression.
- [x] Swap axes: one command/button exchanges Rows <-> Columns and correctly remaps any
      active sort/Top-Bottom-N target and drill collapse state to keep referring to the
      same underlying fields.
- [x] Drill: expand/collapse toggle on a subtotal row/column header hides/reveals its
      deeper detail members while preserving the subtotal own context; undo/redo-tracked
      like every other axis gesture (AC-08 "preserving context and undoability").
- [x] Every new/changed command is a pure, invertible-by-construction function in
      `analysisState.ts` (no direct mutation), matching the existing command-model
      convention; stale sorts/Top-Bottom-N referencing a since-removed field/measure are
      pruned automatically (`finalizeDefinition`).
- [x] Independent security-reviewer/code-reviewer pass -- performed in a follow-up
      session; all findings fixed and re-validated. See "Independent review findings and
      fixes" below.
- [ ] True SSAS attribute/user-hierarchy drill -- out of scope, blocked on `ModelMetadata`
      gaining a hierarchy concept (unchanged pre-existing gap).
- [ ] Two-identity RLS/OLS proof -- unchanged, still deliberately deferred (ADR-010); none
      of this task changes touch identity/RLS/OLS.

## Probable files or modules

Backend: `src/Domain/Query/QueryPlan.cs`, `src/Infrastructure.Ssas/Dax/
SsasDaxCompiler.cs`, `src/Infrastructure.Ssas/Query/SsasQueryResultTransformer.cs`,
`tests/Ssas.IntegrationTests/SsasQueryResultTransformerTests.cs`, `tests/
Ssas.IntegrationTests/SsasDaxCompilerTests.cs`, `tests/Ssas.IntegrationTests/
AdomdQueryExecutorProofTests.cs` (constructor update only).

Frontend: `src/Web/src/state/analysisState.ts` (+ test), `src/Web/src/features/shelves/
ShelfChip.tsx`, `src/Web/src/features/shelves/Shelf.tsx`, `src/Web/src/features/shelves/
AxisShelves.tsx` (+ test), `src/Web/src/features/crosstab/CrosstabGrid.tsx` (+ test),
`src/Web/src/features/crosstab/crosstab.css`, `src/Web/src/features/workspace/
AnalysisSettingsPanel.tsx` (new, + test), `src/Web/src/features/workspace/AppShell.tsx`,
`src/Web/src/features/workspace/AppShell.css`.

## Design decisions

- **Suppression is evaluated per-axis against the OTHER axis full kept set,
  independently, not cascaded**: `SsasQueryResultTransformer.ApplySuppression` computes
  row suppression using every column (before any column suppression is applied) and vice
  versa, so suppressing rows can never change which columns are considered for
  suppression. This avoids order-dependent, hard-to-reason-about interactions between the
  two axes suppression settings.
- **Blank vs. zero are structurally distinct checks**: a member is "all blank" only if
  every one of its cells (across the other axis and every measure) has `CellValue.IsBlank
  == true`; it is "zero-suppressible" only if it is NOT all-blank and every one of its
  non-blank cells is a genuine numeric zero (`Raw == 0` for `int64`/`double`/`decimal`).
  A row that is entirely blank is therefore governed only by `BlankRows`, never
  `ZeroRows`, even if `ZeroRows` alone is enabled -- proven by a dedicated test
  (`Transform_ZeroRowSuppression_NeverHidesAPurelyBlankRow_WhenZeroRowsIsTheOnlyFlagSet`).
- **Subtotal/grand-total entries are never suppression candidates**, regardless of their
  own computed value, matching `DAX_COMPILER.md` "without corrupting total semantics" --
  proven by a dedicated test with a contrived zero-valued grand total.
- **Drill state lives in the canonical, undo/redo-tracked `AnalysisDefinition`
  (`drill: { collapsedRowKeys, collapsedColumnKeys }`) but is deliberately NOT part of the
  server `AnalysisDefinition`/`QueryPlan` C# contracts**: it never changes the compiled
  DAX (SSAS already returns full subtotal data whenever `totals.subtotals` is on), so
  there is nothing for the server to validate or use. The extra JSON field the browser
  still sends as part of the whole `AnalysisDefinition` payload is harmlessly ignored by
  System.Text.Json default unknown-member handling; verified this does not trip
  `INVALID_ANALYSIS` by inspection of `AnalysisValidator`/`QueryRequest` (no unknown-field
  rejection is configured anywhere in `src/Api/Program.cs`).
- **A collapsed group identity is a value-prefix key**, not a field/index reference:
  `collapseKeyFor` joins a member own leading non-null values (its "boundary", the count
  of fields before the first server-rolled-up/null value) with a private separator. This
  is why `finalizeDefinition` clears all drill state whenever the row/column field
  composition changes (add/remove/reorder/replace) but deliberately preserves it across
  `SwapAxes` (which reuses the very same array references, letting `finalizeDefinition`
  distinguish a coordinated swap from any other rows/columns edit).
- **One active sort per axis in the UI**, though the server `Sorts` contract itself is
  an array (up to `QueryLimits.MaxSorts`, unchanged from TASK-0005): `ChangeSort` always
  replaces any prior sort for the same target axis. This is a deliberate UI simplification
  (documented, not silently dropped) -- the common case does not need compound sorts yet,
  and the array server contract still allows revisiting this without another backend
  change.
- **Quick chip-level sort vs. the analysis settings panel**: a Rows/Columns field chip
  own action menu only offers a label sort on its own axis by its own value (the most
  frequent gesture, matching `docs/ux/INTERACTIONS.md` "Chips show ... sort state").
  Sorting by ANY measure, on either axis, plus Top/Bottom N, totals, suppression, and swap
  all live in one new `AnalysisSettingsPanel` (filling the previously-placeholder
  Properties pane), matching `docs/ux/INTERACTIONS.md` "Settings" grouping these together.

## Result

### Implementation

- `src/Domain/Query/QueryPlan.cs` -- gained `SuppressionFlags Suppression` (pass-through
  from `ValidatedAnalysis.Suppression`, set by `SsasDaxCompiler`).
- `src/Infrastructure.Ssas/Query/SsasQueryResultTransformer.cs` -- new
  `ApplySuppression`/`IsAxisEntrySuppressed`/`IsZeroValue`, applied after subtotal-level
  filtering and before axis-limit truncation; adds a warning when any row/column was
  actually hidden by suppression.
- `src/Web/src/state/analysisState.ts` -- `SortSpec`/`TopBottomSpec`/`DrillState` types;
  `ChangeSort`/`ClearSort`/`SetTopBottom`/`ClearTopBottom`/`ToggleTotals`/
  `ToggleSuppression`/`SwapAxes`/`DrillDown`/`DrillUp` commands; `finalizeDefinition`
  prunes stale sorts/Top-Bottom-N and clears stale drill state after every command.
- `src/Web/src/features/shelves/ShelfChip.tsx`/`Shelf.tsx`/`AxisShelves.tsx` -- chip
  sort-state indicator (triangle glyph) and quick sort-ascending/sort-descending/
  clear-sort actions on Rows/Columns field chips.
- `src/Web/src/features/workspace/AnalysisSettingsPanel.tsx` (new) -- totals/suppression
  checkboxes, a sort-by-any-field-or-measure form, a Top/Bottom N form, and a swap-axes
  button; replaces the Properties pane placeholder in `AppShell.tsx`.
- `src/Web/src/features/crosstab/CrosstabGrid.tsx` -- expand/collapse toggle rendered on
  subtotal row/column headers; visible-row/column index remapping so virtualization
  (`useWindowedList`) and cell lookups stay correct under collapse.

### Independent review

Not performed. This session had no security-reviewer/code-reviewer sub-agent or
delegation mechanism available (the orchestrator persona was invoked, but only direct
file/shell tools were actually available, so implementation, testing, and this
self-review were all done by the same agent in the same session). Per
`.vibe/risk-policy.yaml`, high-risk work requires an independent security-reviewer and
code-reviewer pass; this has NOT happened for the suppression change and should be
treated as a real open item, not a formality.

Self-assessment in place of that review (informational, not a substitute for it):

- The suppression change introduces no new DAX text assembly, no new identifier/literal
  interpolation, and does not touch RLS/OLS, identity, or authorization. It operates
  strictly on `CellValue`s already computed by the existing, already-reviewed
  `SsasDaxCompiler`/`AdomdQueryExecutor` pipeline, filtering which already-authorized
  axis members are exposed to the caller -- structurally similar to the pre-existing
  `FilterSubtotalLevel`/axis-limit-truncation logic already in the same class and already
  covered by the TASK-0003 security review.
- Suppression can only ever narrow (never broaden) what the caller sees relative to no
  suppression, since it strictly removes detail entries and never adds/relabels one, and
  it never touches subtotal/grand-total rows.
- All new backend logic is covered by unit tests (blank rows/columns, zero rows/columns,
  mixed blank+zero, all-flags-off baseline, and a same-file test asserting subtotal/grand
  total immunity), and the full real-SSAS integration suite (219 passed, 2 skipped per
  ADR-010) still passes with these changes present.

A follow-up task or the next session should still schedule the actual independent
security-reviewer/code-reviewer pass before this is considered fully satisfying the
risk-policy high-risk bar. (Done -- see "Independent review findings and fixes" below.)

### Independent review findings and fixes (follow-up session)

The independent security-reviewer and code-reviewer pass flagged above as pending was
performed in a follow-up session. Findings and fixes:

1. **(High, code-reviewer) Drill collapse state survived a totals/subtotals toggle-off,
   silently hiding real data rows.** `ToggleTotals` only mutated `definition.totals`,
   never `rows`/`columns`, so `finalizeDefinition`'s existing drill-clearing rule (keyed
   off `rows`/`columns` reference changes) never fired, letting a stale collapse key hide
   ordinary detail rows once subtotal rows stopped being returned. Fixed: `finalizeDefinition`
   (`src/Web/src/state/analysisState.ts`) now also clears an axis's own drill collapse
   keys whenever `totals.subtotals` changes (both axes) or that axis's own
   `totals.rows`/`totals.columns` changes. See `docs/architecture/ANALYSIS_STATE.md`
   "Validation rules". Tests added: `src/Web/src/state/analysisState.test.ts` ("clears
   row drill collapse state when subtotals are toggled off with an active collapse",
   "clears only the affected axis's drill collapse state when that axis's own
   grand-total setting changes").
2. **(Medium, security-reviewer) Unbounded O(rows x columns) suppression pass, before
   axis-count truncation, with no cancellation.** `ApplySuppression`/
   `IsAxisEntrySuppressed` iterated every member of the other axis for every axis entry --
   a sparse, wide crosstab (many distinct row/column values, few actual fact rows) could
   drive this into a very large number of dictionary lookups. Fixed:
   `src/Infrastructure.Ssas/Query/SsasQueryResultTransformer.cs`'s `ApplySuppression` now
   does a single pass over `cellsByKey` (the actually-populated cells, bounded by
   `QueryLimits.MaxSourceRows`) instead of the full row x column cross product, preserving
   exact prior semantics (blank-vs-zero distinction, subtotal/grand-total immunity,
   independent-per-axis evaluation against the original other-axis set). Tests added:
   `tests/Ssas.IntegrationTests/SsasQueryResultTransformerTests.cs`
   (`Transform_RowAndColumnSuppressionBothActive_EachEvaluatedAgainstTheOriginalOtherAxis_NotCascaded`,
   `Transform_SparseWideCrosstabWithSuppressionActive_CompletesQuicklyAndSuppressesCorrectly`).
   CancellationToken propagation into `IQueryResultTransformer.Transform` was raised in
   the finding as context but is a separate, larger interface change across the whole
   query pipeline; out of scope for this fix (not requested) and not made.
3. **(Medium, code-reviewer) Null ambiguity between a subtotal-rollup placeholder and a
   genuine blank dimension value.** `AxisMember.Values`/`DisplayValues` used `null` for
   both a SSAS-rolled-up field and a genuinely-null detail value, and the frontend
   inferred subtotal-boundary-ness from nullness alone. Fixed: `AxisMember`
   (`src/Domain/Query/QueryResult.cs`) gained `FieldIsRolledUp` (positional, per-field,
   from the same total-flag columns already computed in `BuildAxisEntry`), mirrored in
   `src/Web/src/api/types.ts`; `CrosstabGrid.tsx`'s `subtotalBoundary`/`rowHeaderLabel`
   now use `rolledUpFields` instead of inferring from value nullness (`isHiddenByCollapse`'s
   now-unnecessary null-inference guard was also removed). Tests added:
   `SsasQueryResultTransformerTests.cs` (`Transform_GenuinelyNullDetailValue_
   IsNotFlaggedAsRolledUp`, `Transform_SubtotalRow_FlagsOnlyTheRolledUpFieldAsRolledUp`),
   `CrosstabGrid.test.tsx` ("does not treat a genuinely-null detail-level value as a
   subtotal boundary").
4. **(Medium, code-reviewer) Measure-based sort had no chip indicator, and a stale doc
   comment referenced a nonexistent `sortIndicatorFor`.** Fixed: `AxisShelves.tsx` gained
   `measureSortIndicator` (analogous to the existing `labelSortIndicator`), wired to the
   Measures shelf's chip data; `ShelfChip.tsx`'s doc comment now references the two real
   functions. Test added: `AxisShelves.test.tsx` ("shows a sort indicator on a Measures
   chip when an axis is sorted by that measure").
5. **(Low, code-reviewer) Generic "Invalid drop: ..." announcement wording was wrong for
   new non-drop command failures** (e.g. `AnalysisSettingsPanel` form submissions).
   Fixed: `AppShell.tsx`'s `history.lastError` announcement now reads "Action failed:
   ..."; the genuinely drop-specific `handleInvalidDrop` announcement is unchanged. No
   existing test asserted the old exact string against this path.

Test gaps also closed: `SsasQueryResultTransformerTests.cs` now has a test proving
`BlankColumns`/`ZeroRows` suppression flags active on both axes simultaneously don't
cascade into each other (see finding 2 above); `CrosstabGrid.test.tsx` now has a test
combining the virtualization threshold with an active mid-list collapse ("keeps
virtualized row index remapping correct when a mid-list collapse hides rows above the
virtualization threshold").

### Risks / pending

- ~~Independent security-reviewer/code-reviewer pass not performed this session~~ --
  resolved; see "Independent review findings and fixes" above.
- ~~`dotnet build`/`dotnet test tests/Api.IntegrationTests` could not be run to
  completion~~ -- resolved in the follow-up session (the stale locked process was gone);
  both now run clean, see "Validation evidence".
- `.vibe/commands.yaml` `lint` command (`cd src/Web && npm run lint`) surfaced a
  harness-level artifact unrelated to actual lint output ("ESLint output (JSON parse
  failed...)", exit 1) in this session shell tool; direct invocation of the same
  underlying command (`npx oxlint`) exits 0 with zero findings. Flagging this
  transparently rather than either hiding the discrepancy or reporting a false failure;
  worth a human re-check with a normal terminal.
- One active sort per axis in the UI (see "Design decisions") is a documented
  simplification, not a limitation of the underlying server contract; revisit if compound
  multi-key sorting becomes a real product need.
- True SSAS attribute/user-hierarchy drill remains blocked on `ModelMetadata` gaining a
  hierarchy concept -- unchanged, pre-existing gap, not newly introduced by this task.

## Validation evidence

Initial implementation session:

| Check | Command | Result |
|---|---|---|
| Backend unit tests (compiler/validator/transformer, no SSAS needed) | `dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore --filter "..."` | pass -- 26/26 (9 new suppression tests + 1 new pass-through test) |
| SSAS integration tests (real local instance) | `dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore` | pass -- 219/221 (2 skipped: `RlsOlsTwoIdentityProofTests`, expected per ADR-010) |
| Backend format | `dotnet format SsasStudio.slnx --verify-no-changes --no-restore` | pass -- clean, 0 changes |
| Backend build (full solution) | `dotnet build SsasStudio.slnx --no-restore` | blocked -- stale locked `SsasStudio.Api.exe` process (PID 33324); zero compiler errors, only file-lock copy errors; see "Risks" |
| Backend unit tests (`Api.IntegrationTests`) | `dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore` | blocked -- same file-lock issue |
| Frontend type-check | `cd src/Web && npm run type-check` | pass -- clean |
| Frontend lint | `cd src/Web && npm run lint` | harness artifact (see "Risks"); direct `npx oxlint` exits 0, zero findings |
| Frontend tests | `cd src/Web && npm run test` | pass -- 119/119 across 13 files (83 pre-existing + 36 new) |
| Frontend build | `cd src/Web && npm run build` | pass -- clean |
| Frontend dependency check | `cd src/Web && npm audit` | pass -- 0 vulnerabilities |
| Docs audit | `python scripts/audit-vibe-kit.py` | run after doc updates -- see STATE.md/CURRENT.md |

Follow-up session (independent review findings fixed), commands per `.vibe/commands.yaml`:

| Check | Command | Result |
|---|---|---|
| Backend build (full solution) | `dotnet build SsasStudio.slnx --no-restore` | pass -- clean, 0 errors/warnings (stale locked process from the prior session was gone) |
| test_unit (`Api.IntegrationTests`) | `dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore` | pass -- 20/20 |
| test_integration (`Ssas.IntegrationTests`, real local SSAS instance) | `dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore` | pass -- 223/225 (2 skipped: `RlsOlsTwoIdentityProofTests`, expected per ADR-010) |
| format_check | `dotnet format SsasStudio.slnx --verify-no-changes --no-restore` | pass -- clean, 0 changes |
| type_check | `cd src/Web && npm run type-check` | pass -- clean |
| test_frontend | `cd src/Web && npm run test` | pass -- 124/124 across 13 files (119 pre-existing + 5 new) |
| build (frontend half) | `cd src/Web && npm run build` | pass -- clean |

## Documentation

Updated: `docs/architecture/ANALYSIS_STATE.md` (commands list gained `ClearSort`/
`ClearTopBottom`; added a note on `DrillDown`/`DrillUp` being the one command whose state
is not shared with the API/persistence contract), `docs/STATE.md` (current target /
active work / next action), `docs/tasks/CURRENT.md` (pointer row), `docs/tasks/
BACKLOG.md` (TASK-0013 line removed/marked done), this file.
`docs/architecture/DAX_COMPILER.md` "Suppression" was checked against the implementation
and needed no change -- it already documents blank/zero/formatted-empty/error distinction
and "apply ... after server evaluation without corrupting total semantics" at the level
of abstraction it is written at, and this task implementation follows it exactly.
`docs/ux/INTERACTIONS.md` was checked and needed no change (already specified all of
these as "reversible commands").

## Commit

Hash: (none -- no Git repository exists in this working tree; not requested for this task)
Message:
