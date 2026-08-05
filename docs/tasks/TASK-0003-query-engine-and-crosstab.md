# TASK-0003 — Query engine and base crosstab

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0003.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md), [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: completed
Owner: Unassigned
Risk: high
Acceptance IDs: AC-02 (extended), AC-04 (extended)
Created: 2026-08-02
Updated: 2026-08-02

## Objective

Implement the Phase 3 "Query engine and base crosstab" roadmap slice: compile the
canonical analysis state (built in TASK-0002) into a validated `EVALUATE
SUMMARIZECOLUMNS(...)` DAX query from authorized semantic IDs only, execute it against
SSAS under the caller's effective identity, transform the typed result, and render it
as a virtualized hierarchical crosstab — with the anti-DAX-injection contract from
`docs/architecture/DAX_COMPILER.md` as the binding requirement throughout. This is a
HIGH-risk task per `.vibe/risk-policy.yaml` (DAX compiler / query-shaped capability),
so it went through architect, developer, security-reviewer, and code-reviewer passes
before being marked done.

## Context required

docs/architecture/DAX_COMPILER.md, docs/architecture/SECURITY.md,
docs/architecture/BACKEND.md, docs/architecture/FRONTEND.md ("Query lifecycle",
"Crosstab"), .claude/rules/backend.md, .claude/rules/frontend.md, .claude/rules/tests.md,
docs/project/ROADMAP.md (Phase 3), the sibling reference project's
`AnalysisPortal/Controllers/MembersController.cs` (read-only — the injection
anti-pattern this task's compiler design must not reproduce).

## Acceptance criteria

- [x] DAX is compiled only from authorized semantic object IDs; no code path accepts
      DAX text, a table name, or a column name directly from a request
      (`AnalysisValidator` resolves every ID against the caller's own freshly fetched
      metadata snapshot before `SsasDaxCompiler` ever runs).
- [x] Every table/column/measure name and every filter literal passes through exactly
      one tested quoting/serialization utility (`DaxIdentifierQuoting`,
      `DaxLiteralSerializer`) — verified by security-reviewer to be the only DAX-text
      assembly path, with sound escaping (adversarial tests included).
- [x] Filter values are type-checked against the target column's real metadata
      `DataType` before serialization; type mismatches and malformed values fail
      validation (400 `INVALID_ANALYSIS`), never reach the compiler.
- [x] `AdomdSsasMetadataService` reports real per-column/measure `DataType` (and
      measure `FormatString`) from `TMSCHEMA_COLUMNS`/`TMSCHEMA_MEASURES`, not a
      hardcoded `"string"` constant (the blocking gap found during discovery).
- [x] Totals (row/column, with/without subtotals) use SSAS's own
      `ROLLUPADDISSUBTOTAL` rollup — no total value is ever computed by summing
      visible child cells (ADR-006).
- [x] Query execution supports cancellation and a server-side timeout end to end
      (`CancellationToken` propagated through `QueriesController` → executor → ADOMD
      reader loop); `POST /api/v1/queries/{correlationId}/cancel` is best-effort and
      does not leak whether a correlation ID exists.
- [x] Row/column/cell/measure limits (`QueryLimits`) are enforced by the transformer,
      including the single-row-many-columns edge case (fixed during code review).
- [x] The crosstab renders hierarchical row/column axes with total-flag styling,
      typed/display cell values, and sticky headers, virtualized via the existing
      `useWindowedList` hook (no new dependency, per ADR-012/013).
- [x] The full pipeline (Model Explorer → shelves → generated DAX → result grid) works
      for one model, in the running app, under a single identity — manually verified in
      a real browser, not just via automated tests (see Result).
- [ ] Sorting and Top/Bottom N (`DAX_COMPILER.md` "Sorting and Top/Bottom") —
      intentionally out of scope, deferred to Phase 4.
- [ ] Two-identity RLS/OLS proof — deliberately deferred to end of project (ADR-010),
      unchanged by this task.

## Probable files or modules

src/Domain/Query/*, src/Infrastructure.Ssas/Dax/*, src/Infrastructure.Ssas/Query/*,
src/Infrastructure.Ssas/Metadata/AdomdSsasMetadataService.cs,
src/Api/Controllers/QueriesController.cs, src/Web/src/state/useAnalysisQuery.ts,
src/Web/src/features/crosstab/*, src/Web/src/features/workspace/AppShell.tsx.

## Risks

- The metadata `DataType` bug (hardcoded `"string"`) was a prerequisite architecture
  gap, not something to patch inside the compiler: fixed first by switching
  `AdomdSsasMetadataService` from `MDSCHEMA_HIERARCHIES`/`MDSCHEMA_MEASURES` to the
  Tabular Object Model `TMSCHEMA_COLUMNS`/`TMSCHEMA_MEASURES` DMVs (joined on
  `TableID`), with a dedicated `TabularDataTypeMapper` for the TOM `DataType` enum
  (distinct from the MDX/OLE-DB `DATA_TYPE` codes used elsewhere).
- A background implementation agent was interrupted mid-task by a session/API usage
  limit partway through; the interrupted state was independently re-verified (build,
  full test suite, file-by-file read) rather than trusted, before continuing.
- The first code-reviewer pass found that the query engine and the crosstab component
  were both fully built and unit-tested in isolation but never actually composed into
  `AppShell.tsx` — a real gap between "unit tests pass" and "the feature works," caught
  only because review explicitly checked wiring, not just test results. See Result.
- `CrosstabGrid` virtualizes only the row axis, not the column axis (bounded by
  `MaxVisibleAxisItems`); documented as a scoped simplification, not fixed in this task.
- `QueryLimits.MaxConcurrentInteractiveQueriesPerUser` is defined and documented but not
  yet enforced anywhere — tracked, not fixed in this task (no observed impact without a
  multi-user test environment).

## Plan

1. Fix `AdomdSsasMetadataService` to source real `DataType`/`FormatString` from
   `TMSCHEMA_*` DMVs (architect-decided prerequisite).
2. `src/Domain/Query/`: `AnalysisDefinition`, `QueryLimits`, `AnalysisValidator`,
   `ValidationResult`, `QueryPlan`, `QueryResult`, `TypedValueFormat`, `Naming` — pure,
   adapter-neutral (ADR-002).
3. `src/Infrastructure.Ssas/Dax/`: `DaxIdentifierQuoting`, `DaxLiteralSerializer` (the
   only two places DAX text is ever assembled from a name/value), `SsasDaxCompiler`
   (`EVALUATE SUMMARIZECOLUMNS` baseline shape, `ROLLUPADDISSUBTOTAL` totals,
   deterministic fingerprint).
4. `src/Infrastructure.Ssas/Query/`: `AdomdQueryExecutor` (mirrors
   `AdomdReferenceQueryService`'s connection/impersonation/timeout/cancellation
   pattern), `SsasQueryResultTransformer`, `MeasureFormatter`.
5. `src/Api/Controllers/QueriesController.cs`: `POST /api/v1/queries` (+ cancel),
   orchestrating validate → compile → execute → transform, sanitized error responses.
6. `src/Web/src/state/useAnalysisQuery.ts`: query-lifecycle hook extending
   `useModelMetadata.ts`'s revision-guard/stale-rejection pattern.
7. `src/Web/src/features/crosstab/CrosstabGrid.tsx` + `crosstab.css`: virtualized
   hierarchical crosstab (row virtualization via `useWindowedList`).
8. Wire `useAnalysisQuery`/`CrosstabGrid` into `AppShell.tsx`, replacing the Phase 2
   placeholder.
9. Security-reviewer and code-reviewer passes (required, HIGH risk); fix findings.

## Required validation

- [x] Targeted tests (compiler, quoting, literal serializer, validator, executor,
      transformer, controller, hook, crosstab component)
- [x] Lint
- [x] Type check
- [x] Unit tests
- [x] Integration tests (real local SSAS instance)
- [x] Security review
- [x] Code review
- [x] Build
- [x] Documentation audit
- [x] Manual browser verification (real `dotnet run` + `npm run dev`, real query
      executed end to end)

## Result

### Backend

- `src/Infrastructure.Ssas/Metadata/AdomdSsasMetadataService.cs` — `ReadColumnsByTable`/
  `ReadMeasuresByTable` now query `TMSCHEMA_COLUMNS`/`TMSCHEMA_MEASURES` (joined on
  `TableID`) instead of `MDSCHEMA_HIERARCHIES`/`MDSCHEMA_MEASURES`, resolving real
  `DataType` via the new `TabularDataTypeMapper` (fails closed — excludes, does not
  guess — on an unmapped TOM type code) and reporting real `FormatString`.
  `ModelMetadata`'s `ColumnMetadata`/`MeasureMetadata` gained real, non-hardcoded
  `DataType`, plus additive `MeasureMetadata.FormatString`.
- `src/Domain/Query/` — `AnalysisDefinition`/`AnalysisObjectId`/`QueryLimits`/
  `ValidationResult`/`QueryPlan`/`RawQueryResult`/`QueryResult`/`Naming`/
  `TypedValueFormat`/`AnalysisValidator`. `AnalysisValidator` resolves every row/
  column/measure/filter object ID against the caller's own authorized metadata
  snapshot, rejects hidden objects (collapsed into the same `UnknownObject` failure as
  truly-nonexistent IDs, avoiding an existence-enumeration side channel), rejects
  cross-axis duplicates, and type-checks every filter value via `TypedValueFormat`
  before a `ValidatedAnalysis` can exist.
- `src/Infrastructure.Ssas/Dax/DaxIdentifierQuoting.cs` /
  `DaxLiteralSerializer.cs` — the sole DAX-text assembly utilities (single-quote
  doubling for table names, bracket doubling for identifiers, double-quote doubling for
  string literals; numeric/boolean/datetime literals are reformatted from parsed CLR
  values, never passed through as raw text). Modeled directly against the injection
  pattern in the sibling reference project's `MembersController.cs`.
- `src/Infrastructure.Ssas/Dax/SsasDaxCompiler.cs` — baseline `EVALUATE
  SUMMARIZECOLUMNS(...)` shape; totals via `ROLLUPADDISSUBTOTAL` over the whole axis;
  deterministic SHA-256 fingerprint (semantic state + model-structure hash), with
  filters and filter values sorted before hashing so reordering the same logical filter
  set doesn't change the fingerprint (code-review fix).
- `src/Infrastructure.Ssas/Query/AdomdQueryExecutor.cs` +
  `SsasQueryResultTransformer.cs` + `MeasureFormatter.cs` — short-lived
  connection/impersonation/timeout/cancellation pattern mirroring
  `AdomdReferenceQueryService`; transformer correctly discards intermediate per-level
  subtotal rows when `Totals.Subtotals` is false while preserving the grand total; cell
  limit enforcement trims columns too once row-trimming bottoms out at one row
  (code-review fix).
- `src/Api/Controllers/QueriesController.cs` — `POST /api/v1/queries` (validate →
  compile → execute → transform, with a request-scoped timeout and cancellation
  registry) and `POST /api/v1/queries/{correlationId}/cancel` (always `202`, no
  existence probing). Error responses echo back only the caller's own submitted object
  IDs and stable failure codes.

### Frontend

- `src/Web/src/state/useAnalysisQuery.ts` — runs whenever the analysis is queryable (at
  least one measure and one row-or-column field), preserves the last successful result
  during refresh/error, rejects stale responses by state revision (same pattern as
  `useModelMetadata.ts`).
- `src/Web/src/features/crosstab/CrosstabGrid.tsx` + `crosstab.css` — one real
  `<table>` with sticky header rows/leftmost row-header column, row virtualization via
  `useWindowedList`, subtotal/grand-total styling, numeric right-alignment, blank-cell
  handling. Documented scoped simplification: column headers are not colSpan-merged
  across repeated parent values, and only the row axis is virtualized (bounded by
  `MaxVisibleAxisItems`).
- `src/Web/src/features/workspace/AppShell.tsx` — new `CrosstabPanel` replaces the
  Phase 2 placeholder: "select a connection" → "add at least one measure and one row or
  column field" (mirroring `AnalysisValidator`'s own rules) → "Running query..." → the
  grid, with a non-blocking "Refreshing..." banner during refetch and a stale-result
  banner (`role="alert"`) on a failed refresh, keeping the prior successful
  `CrosstabGrid` mounted throughout.

### Review passes

- **Security-reviewer**: no High/Critical findings. The injection pattern from the
  sibling reference project is not reproduced anywhere in this code path;
  authorization is strictly scoped to the caller's own freshly-fetched metadata
  snapshot; no app-layer RLS/OLS simulation exists. One low finding (missing
  `TypedValueFormatTests.cs` adversarial coverage, non-exploitable since the literal
  serializer reformats rather than passes through raw text) — fixed by adding that
  test file. RLS/OLS two-identity proof noted as a tracked, pre-existing gap
  (unchanged by this task, ADR-010).
- **Code-reviewer**: found two blockers — (1) the crosstab was built and unit-tested
  but never wired into `AppShell.tsx`, so the feature did not actually work end to end
  in the running app despite every automated check passing; (2) `CrosstabGrid.tsx`
  imported a `crosstab.css` that did not exist, which would break the moment anything
  rendered it. Both fixed (see Frontend, above). Also found and fixed: zero
  `CrosstabGrid` test coverage (added `CrosstabGrid.test.tsx`, 6 tests including
  jest-axe — which itself surfaced and fixed a real pre-existing accessibility defect,
  an empty-but-not-`aria-hidden` corner header cell), the fingerprint filter-ordering
  bug, and the cell-limit column-trim gap (both above).

### Manual browser verification

Automated checks alone do not prove a frontend feature works (per
`.claude/CLAUDE.md`'s "start the dev server and use the feature in a browser" rule) —
this is exactly what the code-reviewer's wiring-gap finding demonstrated. After fixes,
`dotnet run --project src/Api` and `npm run dev` (from `src/Web`) were run together and
driven with a real headless-Chromium session (Negotiate through the Vite dev proxy):
Model Explorer loaded real Adventure Works Internet Sales metadata; adding "Internet
Total Sales" to Measures and "Order Date" to Rows produced a real
validator-approved → compiler-generated → SSAS-executed query, rendered as a
currency-formatted crosstab (`Order Date` rows × `Internet Total Sales` column, sticky
header, e.g. `2010-12-29 → $14,477.34`), status "Query complete," zero browser console
errors.

## Validation evidence

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build SsasStudio.slnx --no-restore` | pass — 0 Warning(s), 0 Error(s) |
| Backend format | `dotnet format SsasStudio.slnx --verify-no-changes --no-restore` | pass — clean |
| Backend unit tests | `dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore` | pass — 12/12 |
| SSAS integration tests (real local instance) | `dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore` | pass — 153/155 (2 skipped: `RlsOlsTwoIdentityProofTests`, expected per ADR-010) |
| Frontend type check | `cd src/Web && npm run type-check` | pass — clean |
| Frontend lint | `cd src/Web && npm run lint` | pass — clean (oxlint) |
| Frontend unit/component tests | `cd src/Web && npm run test -- --run` | pass — 58/58 across 10 files |
| Frontend build | `cd src/Web && npm run build` | pass — `dist/` produced, no errors |
| Manual browser end-to-end | `dotnet run --project src/Api` + `npm run dev`, headless-Chromium session | pass — real query executed, crosstab rendered, zero console errors |

## Documentation

Updated: docs/STATE.md, this file. `docs/tasks/CURRENT.md` and `docs/DECISION_LOG.md`
were checked; no new durable architectural decision was made beyond what
`docs/architecture/DAX_COMPILER.md` already specifies (the TMSCHEMA_* metadata source
switch and the fingerprint-ordering fix are implementation-detail bug fixes, not new
ADRs).

## Commit

Hash: (none - no Git repository exists yet in this folder; out of scope for this task per instructions)
Message:
