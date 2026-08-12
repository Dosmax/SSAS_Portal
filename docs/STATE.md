# Current Project State

> **Purpose:** Describe only the current verified state, active phase, blockers, and immediate next action.
> **Read when:** Every task.
> **Related:** [project/ROADMAP.md](project/ROADMAP.md), [tasks/CURRENT.md](tasks/CURRENT.md), [../.vibe/commands.yaml](../.vibe/commands.yaml)
> **Do not auto-load:** Past changes, detailed rationale, completed tasks, and reference specification.


## Phase

**Phase 3 — query engine and base crosstab — done.** `TASK-0001` bootstrap and
`TASK-0002` Model Explorer/workspace shell were already done. `TASK-0003` added the
validator, DAX compiler, ADOMD query executor, typed result transformer,
`POST /api/v1/queries` (+ cancel), the `useAnalysisQuery` hook, and the `CrosstabGrid`
component, wired into `AppShell.tsx` (replacing the Phase 2 placeholder). A
security-reviewer pass found no High/Critical issues (DAX injection surface is sound,
authorization strictly scoped to the caller's own metadata snapshot). A code-reviewer
pass found two blockers (crosstab not actually wired into `AppShell.tsx`; `CrosstabGrid`
imported a nonexistent `crosstab.css`) plus a missing-test-coverage gap, a fingerprint
filter-ordering bug, and a cell-limit column-trim gap — all fixed and re-verified,
including adding `TypedValueFormatTests.cs` (the security-reviewer's one low-severity
finding). Independently verified (2026-08-02): `dotnet build` clean, `dotnet format
--verify-no-changes` clean, backend unit tests 12/12, SSAS integration tests 153/155
passed (2 skipped — RLS/OLS two-identity proof, expected per ADR-010) against a real
local SSAS instance, frontend type-check/lint/build clean, frontend tests 58/58 across
10 files. Beyond the automated suite, the app was actually run end to end in a real
headless-Chromium browser against `npm run dev` + `dotnet run` (Negotiate through the
Vite proxy): Model Explorer loaded real Adventure Works Internet Sales metadata, adding
"Internet Total Sales" as a measure and "Order Date" to Rows produced a real compiled-DAX
query executed against SSAS, rendered as a currency-formatted crosstab with sticky
headers, status "Query complete," zero browser console errors. Roadmap "Technical alpha"
gate (metadata tree -> shelves -> generated DAX -> result grid works for one model) is
met. Per ADR-010, the two-identity RLS/OLS proof (roadmap "Security viability" gate) is
deliberately deferred to the end of the project instead of gating further work.

## Current target

Phase 4 (analysis interactions: members/filters UI, drill, sort, swap, totals UI,
suppression, limits, properties) is functionally complete under a single identity, per
ADR-010. `TASK-0004` (lazy member picker and context filters), `TASK-0005` (DAX compiler
sorting/Top-N support), and `TASK-0013` (drill, sort UI, overall Top/Bottom N UI, swap
axes, totals UI, suppression -- including a real backend suppression implementation that
turned out to be an unimplemented gap, not just a UI slice) are all implemented, tested,
and independently reviewed (security-reviewer + code-reviewer), with all findings fixed
and re-verified. Phase 5 (persistence and export) is complete: `TASK-0014` (save/open/
rename/duplicate/delete with ETag) and `TASK-0015` (CSV/XLSX exports) are both
implemented, tested, and independently reviewed (security-reviewer + code-reviewer pass),
with all findings fixed and re-verified. Hardening Phase 1 (security + resilience/availability-controls
audit) is now complete: `TASK-0016`'s security+resilience slice is done (holistic
two-pass audit + independent code-reviewer pass; 2 gaps fixed, 1 architectural gap flagged
for docs). The accessibility slice is also now done (full audit against docs/ux/
ACCESSIBILITY.md's checklist; 1 test-coverage gap found and fixed in `ActionMenu.tsx`,
no Medium/High-severity findings), and so is the performance/load slice (frontend
rendering focus; a synthetic regression guard at the documented 50,000-row/100,000-cell
ceiling plus a real-browser spot check, no gaps found; backend concurrent-load testing
deliberately deferred pending a load-testing tool decision). The pilot-readiness slice is
also now done: limits/accessibility/security-review/runbook were all confirmed already
satisfied, and the one real gap found (no success/validation-failure log anywhere, only
SSAS-operation start/failure) was closed with structured `ILogger` completion logging in
`QueriesController`/`ExportsController` using only the documented safe attributes. **All
four `TASK-0016` slices are now closed**, closing the "Pilot ready" roadmap gate
(docs/project/ROADMAP.md: "Limits, telemetry, accessibility, security review, and runbook
complete"). Full distributed tracing/metrics (OBSERVABILITY.md's complete vision) remains
open but is a "Production ready" gate concern requiring a telemetry-platform choice, not a
Pilot-ready blocker. Revisit the deferred two-identity RLS/OLS proof near the end of the
project, before the "Security viability" gate can be considered closed.

## Active work

- `TASK-0001`: repository layout, ADOMD.NET connectivity, metadata discovery are done.
  Two-identity RLS/OLS proof is scaffolded and intentionally deferred (ADR-010), not a
  current blocker.
- `TASK-0002`: Model Explorer (search, virtualized tree, pointer/keyboard insertion),
  canonical analysis state with a 20-action undo/redo command history, Rows/Columns/
  Context Filters/Measures shelves (remove/reorder/move/replace with full keyboard
  equivalents), and the workspace shell (product bar, command toolbar, empty/loading/
  error states) are done, against the existing `GET /connections` and
  `GET /models/{modelId}/metadata` endpoints.
- `TASK-0003`: `AdomdSsasMetadataService` now sources columns/measures from
  `TMSCHEMA_COLUMNS`/`TMSCHEMA_MEASURES` (Tabular Object Model DMVs, via
  `TabularDataTypeMapper`) instead of hardcoding every column's `DataType` to
  `"string"`; `MeasureMetadata` gained `DataType`/`FormatString`. New
  `src/Domain/Query/` (validator, `QueryPlan`, typed value/filter contracts), new
  `src/Infrastructure.Ssas/Dax/` (`DaxIdentifierQuoting`, `DaxLiteralSerializer`,
  `SsasDaxCompiler` — the only code paths that build DAX text from a
  name/value, verified against the injection pattern found in the sibling reference
  project's `MembersController.cs`), `AdomdQueryExecutor` +
  `SsasQueryResultTransformer`, `QueriesController`
  (`POST /api/v1/queries`, `POST /api/v1/queries/{correlationId}/cancel`), the
  `useAnalysisQuery` frontend hook, and `CrosstabGrid` (virtualized via the existing
  `useWindowedList`, no new dependency, per ADR-012/013), composed together in
  `AppShell.tsx`. Manually verified end to end in a real browser (see Phase note).
- `TASK-0004`: implements `POST /api/v1/models/{modelId}/members/search`
  (`ColumnAuthorization`, `MemberSearchDaxBuilder`, `MemberKeyFormatter`,
  `AdomdMemberSearchService`, `MembersController`) — the endpoint
  `docs/architecture/API_CONTRACTS.md` already specified but that TASK-0003 did not
  implement. Every member value round-trips through the same
  `TypedValueFormat`/`DaxLiteralSerializer` typed validation a submitted filter value
  goes through. Frontend gained `ApplyFilter`/`ClearFilter` canonical commands, a
  `useMemberSearch` hook (debounced search, "load more" via a larger bounded page
  since DAX has no OFFSET-equivalent construct), and an accessible `MemberPicker`
  dialog wired into the Context Filters shelf (chip summaries, keyboard focus
  trap/return). New DAX-text-assembly code (`MemberSearchDaxBuilder`) made this a
  high-risk slice per `.vibe/risk-policy.yaml`; a follow-up independent
  security-reviewer pass (found no High/Critical issues — DAX injection surface
  closed, authorization fail-closed, no metadata cache to leak cross-user) and
  code-reviewer pass (found one medium finding — member list not virtualized — plus a
  low-medium "Load more" UX gap, a low defensive gap, and a missing focus-trap test)
  both ran; all findings were fixed (MemberPicker now uses `useWindowedList`, "Load
  more" now surfaces a clear message at the 500-row cap instead of silently
  plateauing, a defensive `key` prop was added, and a focus-trap regression test was
  added) and re-validated (frontend type-check/lint/build clean, 83/83 tests). See
  `docs/tasks/TASK-0004-analysis-interactions-lazy-member-picker-and-context-filters.md`
  "Risks"/"Result" for full detail.
  Verified: full automated suite green (backend 196/198 across both test projects
  including new real-SSAS `AdomdMemberSearchProofTests`; frontend 83/83; build/lint/
  type-check/format/dependency-check all clean) plus manual HTTP verification of the
  running app (real `dotnet run` + `npm run dev`, driven via Windows Integrated auth
  through the real Vite proxy — real Adventure Works category values, search
  filtering, and the unknown-object 400 path all confirmed against the real local
  SSAS instance). Not a full interactive browser session (no browser-automation tool
  available this session), unlike TASK-0003.
- `TASK-0005`: implements Sorting and Top/Bottom N in `SsasDaxCompiler` (`AnalysisDefinition`
  gained optional `Sorts`/`TopBottom`; `AnalysisValidator.ResolveSorts`/`ResolveTopBottom`
  enforce that a sort/Top-N `By` value must already be referenced elsewhere in the same
  analysis — never a fresh authorized-metadata lookup, so it can never become a new
  avenue to reference a hidden/OLS-restricted object). Label sorting orders by the
  resolved group-by column; measure sorting/Top-N project a named `__sortKeyN`
  aggregated across the *other* axis; Top/Bottom N is "overall" (MVP scope), ranked via
  a `DEFINE VAR __topBottom = TOPN(...)` block restricting the outer query via
  `TREATAS(...)`. Backend/compiler-only by design — no frontend sort/Top-N UI yet (that
  is backlog TASK-0013). New DAX-text-assembly code made this high-risk per
  `.vibe/risk-policy.yaml`; an independent security-reviewer pass found no High/Critical
  issues (the "no fresh lookup" safety property holds, proven by tests; DAX injection
  surface closed; `MaxSorts`/`MaxTopBottomCount` are real enforcement) and a
  code-reviewer pass found one real High-severity correctness bug — a measure-based
  sort/Top-N presentation key used `CALCULATE(measure, ALL(otherAxisColumns))`, which
  incorrectly cleared an active Context Filter's effect when the filtered column
  coincided with one of the other axis's own fields, producing a presentation order
  that didn't match the filtered totals — fixed by re-applying the overlapping filter
  as an additional `CALCULATE` modifier, and empirically re-verified against the real
  local SSAS instance (a Product Subcategory filter now correctly flips the category
  sort order to match filtered, not unfiltered, totals). Also closed: test gaps for
  Sort/Top-N + Totals and fingerprint stability under Sorts/TopBottom, and a stale
  `BACKEND.md` "Initial defaults" cross-reference. See
  `docs/tasks/TASK-0005-dax-compiler-sorting-and-top-bottom-n.md` "Result" for full
  detail. Verified: `dotnet build`/`format --verify-no-changes` clean, backend unit
  tests 20/20, SSAS integration tests 211/213 (2 skipped, ADR-010) against the real
  local SSAS instance, no vulnerable packages, docs audit clean.
- `TASK-0013`: implements the remaining Phase 4 backlog slice (drill, sort UI, overall
  Top/Bottom N UI, swap axes, totals UI, suppression). Discovery found Totals/Sorts/
  TopBottom were already backend-complete (TASK-0003/0005) and only needed UI; blank/zero
  suppression, however, turned out to be an unimplemented gap despite `SuppressionFlags`
  existing on `AnalysisDefinition`/`ValidatedAnalysis` since TASK-0003 (the flags were
  hashed into the fingerprint but never actually applied) -- closed by adding
  `QueryPlan.Suppression` and `SsasQueryResultTransformer.ApplySuppression` (blank/zero
  row/column suppression, evaluated per axis against the other axis full kept set,
  never suppressing subtotal/grand-total rows). Drill is implemented as expand/collapse
  of the crosstab existing multi-field axis nesting (a parent subtotal row/column
  hides/reveals its deeper detail members) using data SSAS already returns via
  `ROLLUPADDISSUBTOTAL` -- a client-only rendering decision, since `ModelMetadata` still
  has no SSAS-hierarchy concept (true attribute/user-hierarchy drill remains a
  pre-existing, unchanged gap). Frontend gained `ChangeSort`/`ClearSort`/`SetTopBottom`/
  `ClearTopBottom`/`ToggleTotals`/`ToggleSuppression`/`SwapAxes`/`DrillDown`/`DrillUp`
  canonical commands (`analysisState.ts`, undo/redo-tracked), a Rows/Columns chip
  sort-state indicator plus quick sort actions, and a new `AnalysisSettingsPanel` (fills
  the previously-placeholder Properties pane) for totals/suppression/sort-by-any-measure/
  Top-Bottom-N/swap.
  A follow-up independent security-reviewer/code-reviewer pass was performed (required
  since new logic in `SsasQueryResultTransformer` is DAX-compiler-adjacent, high-risk per
  `.vibe/risk-policy.yaml`) and found: one High finding (drill collapse state survived a
  totals/subtotals toggle-off, silently hiding real data rows -- `finalizeDefinition` now
  also clears an axis's drill state when its own totals/subtotals setting changes); one
  Medium security finding (the suppression pass was an unbounded O(rows x columns) scan
  before axis-count truncation -- `ApplySuppression` rewritten to a single pass over the
  actually-populated cells, bounded by `MaxSourceRows`, same semantics); one Medium
  finding (a subtotal-rollup placeholder and a genuinely-null detail value were both
  represented as `null`, indistinguishable to the frontend -- `AxisMember` gained an
  explicit per-field `FieldIsRolledUp`/`rolledUpFields` signal, and `CrosstabGrid.tsx` no
  longer infers subtotal-boundary-ness from value nullness); one Medium finding (measure-
  based sort had no chip indicator -- `AxisShelves.tsx` gained `measureSortIndicator`,
  wired to the Measures shelf); and one Low finding (a generic "Invalid drop: ..."
  announcement was wrong for new non-drop command failures -- reworded to "Action
  failed: ..."). All five findings, plus two flagged test gaps (both-axes-suppression-
  simultaneously; virtualization + mid-list collapse), were fixed and re-validated. See
  `docs/tasks/TASK-0013-drill-sort-topbottom-swap-totals-suppression.md` "Independent
  review findings and fixes" for full detail.
  Verified (follow-up session): `dotnet build SsasStudio.slnx --no-restore` clean (the
  prior session's stale locked `SsasStudio.Api.exe` process was gone), `dotnet test
  tests/Api.IntegrationTests` 20/20, SSAS integration tests 223/225 against the real
  local SSAS instance (2 skipped, ADR-010), `dotnet format --verify-no-changes` clean,
  frontend type-check/build clean, frontend tests 124/124 across 13 files (119
  pre-existing + 5 new).
- `TASK-0014`: implements save/open/rename/duplicate/delete with ETag (AC-12). New
  `src/Infrastructure.Sql/` project (EF Core, SqlServer provider for production, per
  docs/project/TECH_STACK.md) plus `Persistence/Sql/0001_CreateSavedAnalyses.sql` (a
  hand-written script, not an EF migration -- `Microsoft.EntityFrameworkCore.Design`
  10.0.0 was found to pull a vulnerable transitive `System.Security.Cryptography.Xml`
  9.0.0, confirmed by `dotnet list package --vulnerable --include-transitive` against an
  isolated scratch project; the SqlServer/InMemory providers actually used here have zero
  vulnerable transitive packages). New `AnalysesController`
  (`GET/POST /analyses`, `GET/PUT /analyses/{id}`, `POST /analyses/{id}/duplicate`,
  `DELETE /analyses/{id}`), `EfSavedAnalysisService` (ownership-scoped on every query --
  an id owned by a different caller is indistinguishable from a nonexistent one),
  `ANALYSIS_NOT_FOUND`/`ANALYSIS_CONFLICT` Problem Details codes. Frontend gained
  `loadDefinition` (historyStore.ts), `NamePromptDialog`/`OpenAnalysisDialog`, and
  Save/Save As/Open toolbar buttons in `AppShell.tsx`.
  A follow-up independent security-reviewer/code-reviewer pass was performed (new
  persisted-data/ownership surface, "save/open behavior" is explicitly medium-risk per
  `.vibe/risk-policy.yaml`) and found: one High finding (`Update` authorized and accepted
  a changed `ModelId` but never persisted it -- `entity.ModelId` was never set, silently
  corrupting `Get`'s "re-authorize model access on open" check against a stale column --
  `ISavedAnalysisService.UpdateAsync` gained an explicit `modelId` parameter, now
  persisted); one Medium security finding (no per-owner cap on saved-analysis count/bytes,
  allowing unbounded row growth -- new `QueryLimits.MaxSavedAnalysesPerOwner`, enforced
  before Create/Duplicate); one Medium finding (the `DbUpdateConcurrencyException` catch
  paths in `UpdateAsync`/`DeleteAsync` were untested, not just unexercised -- a
  deterministic test-only `SavedAnalysisDbContext` subclass now genuinely forces the
  exception via a real concurrent delete against the same InMemory database, after EF Core
  Sqlite was evaluated and rejected as a known-vulnerable transitive dependency and a real
  multi-threaded race was evaluated and rejected as unsafe/flaky); one Medium finding (two
  real path gaps: `DELETE` with a stale `If-Match` and `GET`'s `MODEL_OBJECT_CHANGED` path
  had zero controller-layer test coverage -- both added); one Low-Medium finding (the
  saved-definition size cap was documented/reported as bytes but enforced as UTF-16
  character count, undercounting non-ASCII content by ~3x -- now measured via
  `Encoding.UTF8.GetByteCount`); one Low finding (several new test identity literals like
  `"TESTHOST\alice"` contained unintended C# escape sequences -- `\a`/`\b`/`\t` -- instead
  of literal backslashes, converted to verbatim strings); and one Low finding (`
  OpenAnalysisDialog`/`NamePromptDialog` didn't restore focus to the invoking element on
  close, only on open -- fixed via a captured-element ref restored in each close path).
  All findings were fixed and re-validated; two Low/informational security findings
  (verifying `TrustServerCertificate` at actual production deploy time, and hardening
  `HttpCallerIdentityAccessor`'s non-`WindowsIdentity` fallback branch to fail closed) were
  explicitly deferred as pre-existing/deployment-time, project-level follow-ups, not
  blockers for this task. See
  `docs/tasks/TASK-0014-save-open-rename-duplicate-delete-with-etag.md` "Independent
  review findings and fixes" for full detail.
  Verified: `dotnet build`/`dotnet format --verify-no-changes` clean, `test_unit`
  (Api.IntegrationTests) 41/41, `test_persistence` (Sql.IntegrationTests) 18/18,
  `test_integration` (Ssas.IntegrationTests, real local SSAS instance) 223/225 (2 skipped,
  ADR-010, unaffected by this task), frontend type-check/lint/build clean, frontend tests
  148/148 across 15 files, zero vulnerable packages (backend and frontend).
- `TASK-0015`: implements CSV/XLSX exports (AC-13). Synchronous inline re-authorization +
  re-compilation + re-execution under the caller's own identity (reuses the exact same
  `IAnalysisValidator` → `IDaxCompiler` → `ISsasQueryExecutor` → `IQueryResultTransformer`
  pipeline as `POST /queries`), formats the authorized `QueryResult` into file bytes, and
  persists as an owner-scoped, TTL-bounded row (15-minute default TTL via `QueryLimits.
  ExportDownloadTtlMinutes`, 50-per-owner cap via `QueryLimits.MaxExportsPerOwner`).
  XLSX is hand-rolled minimal valid OOXML via ZipArchive (zero new NuGet dependency, per
  ADR-012/013; ClosedXML was evaluated and rejected for its dependency surface). CSV
  includes formula/DDE injection mitigation (CWE-1236: apostrophe prefixing for `=`/`+`/
  `-`/`@`/whitespace-prefixed fields, per OWASP recommendation). A follow-up independent
  security-reviewer/code-reviewer pass was performed and found: one Blocking CSV injection
  finding (fixed: apostrophe prefixing added); one Medium name-validation gap before
  pipeline runs (fixed: `RequireValidName` ≤200 chars, validates before SSAS work); one Low
  latent column-count mismatch in zero-measure edge case (fixed: data-row loop now symmetric
  with headers); one Medium test gap for multi-field column axes (fixed: added 2-field
  Country/City column axis with subtotals/grand total fixture); one Low expired-row cleanup
  gap (fixed: opportunistic per-owner lazy cleanup when reading/counting exports). Four
  pre-existing residual findings (TOCTOU on per-owner cap, unenforced
  `MaxConcurrentInteractiveQueriesPerUser`, missing `X-Content-Type-Options: nosniff`,
  missing RFC 6266 `filename*=` fallback) were noted but not required to fix. See
  `docs/tasks/TASK-0015-csv-xlsx-exports.md` "Independent review findings and fixes" for
  full detail.
  Verified: `dotnet build`/`dotnet format --verify-no-changes` clean, `test_unit`
  (Api.IntegrationTests) 76/76 (35 pre-existing + 41 new comprehensive CSV/XLSX/edge-case
  tests), `test_persistence` (Sql.IntegrationTests) 27/27 (export job lifecycle tests),
  `test_integration` (Ssas.IntegrationTests, real local SSAS instance) 223/225 (2 skipped,
  ADR-010, unaffected by this task), frontend type-check/lint/build clean, frontend tests
  151/151 across 15 files (144 pre-existing + 7 new), zero vulnerable packages (backend and
  frontend).
- `TASK-0016` (security + resilience slice): Holistic two-pass audit (security threat-vector
  review + resilience/availability-controls review) of the entire existing application,
  followed by independent code-reviewer pass. Findings: Query-cancellation registry had no
  owner isolation (fixed: composite `(ownerId, correlationId)` key); Correlation-ID header
  had no validation (fixed: regex validation, log injection CWE-610 mitigated);
  `MaxConcurrentInteractiveQueriesPerUser` was declared but unenforced (fixed: new
  `IQueryConcurrencyLimiter` singleton, CAS-based, per-user enforcement, returns 429
  `QUERY_CONCURRENCY_LIMIT`). Architectural gap flagged but not fixed: documented RBAC/
  Diagnostics-role model is entirely unimplemented (every authenticated Windows identity is
  treated identically; currently safe by omission, but a known architecture-vs-implementation
  gap requiring a scope decision — see "Blockers" below). Independent code-reviewer pass
  found 2 low-severity findings, both fixed (concurrency-limiter dictionary cleanup,
  `QUERY_CONCURRENCY_LIMIT` error code addition to API_CONTRACTS.md). Performance,
  accessibility, pilot-readiness slices remain open backlog work (user prioritization chose
  to defer them; they are explicitly NOT done). See
  `docs/tasks/TASK-0016-security-resilience-hardening.md` for full audit charter and
  evidence.
  Verified: `dotnet build`/`dotnet format --verify-no-changes` clean, `test_unit`
  (Api.IntegrationTests) 86/86 (41 pre-existing + 45 new tests for registry isolation,
  correlation-ID validation, concurrency enforcement, failure modes), `test_persistence`
  (Sql.IntegrationTests) 27/27 (pre-existing, unaffected), `test_integration`
  (Ssas.IntegrationTests) 224/226 (2 skipped, ADR-010, run once during audit; not re-run
  after low-severity code-reviewer fix since that touched only non-SSAS code),
  frontend all tests 151/151 (unchanged, frontend not modified), type-check/lint/build
  clean, zero vulnerable packages.
- `TASK-0016` (accessibility slice): Full audit against `docs/ux/ACCESSIBILITY.md`'s
  checklist (keyboard parity, focus, semantics, announcements) across every interactive
  component under `src/Web/src/features/**`. One confirmed gap: `ActionMenu.tsx` (shared
  by every ShelfChip and Model Explorer leaf row's "..." menu) had thin test coverage —
  its own keyboard implementation was already correct, but Arrow-navigation-skips-disabled,
  disabled-item-never-activates, Tab-closes-without-forcing-focus, and the
  `aria-expanded` state transition were all untested; fixed by extending the existing
  `ActionMenu.test.tsx` (3 → 8 tests), no production code change needed. Confirmed clean
  (checked, not assumed): dialog focus-trap/Escape/return-focus (NamePromptDialog/
  MemberPicker/OpenAnalysisDialog), focus persistence during query refresh (CrosstabGrid
  stays mounted, never remounts, while showing the stale result), global `:focus-visible`
  coverage (native controls via `index.css`; custom interactive elements each have their
  own rule), non-color-only state encoding (subtotal/grand-total/sort/stale/error all use
  text or glyphs, not color alone), and keyboard equivalents for every drag interaction
  added this session. No Medium/High-severity findings. Full ARIA-grid roving-tabindex
  cell-by-cell navigation inside the crosstab body was not attempted — out of scope (not a
  confirmed defect; ACCESSIBILITY.md itself scopes it "where practical," and native
  `<table>`/`<th scope>` semantics already expose row/column/header relationships).
  Verified: type-check/lint clean, frontend tests 209/209 (201 pre-existing + 8 in the
  extended ActionMenu.test.tsx).
- `TASK-0016` (performance/load slice, frontend rendering focus): No numeric SLA/latency
  target is documented anywhere, and `.vibe/commands.yaml`'s `test_e2e` is explicitly
  unconfigured, so backend concurrent-load testing was deliberately out of scope (would
  require adopting a new load-testing tool, a real infra decision — not invented
  unilaterally). User prioritization scoped this pass to the frontend crosstab render
  path against the one documented ceiling that exists (`QueryLimits`: 50,000 source rows,
  100,000 rendered cells). Analysis found no O(n²)-class pattern in the virtualization
  path (`useWindowedList.ts`'s windowed slice is O(k) in visible-window size; the one
  full-array pass per render, collapse-visibility resolution, is O(n × fieldCount), linear
  not quadratic). Added a synthetic Vitest regression guard at the exact documented
  ceiling (50,000 rows × 2 measures = 100,000 cells): render completes in well under 100ms
  (3s budget), rendered DOM stays under 200 row-header cells regardless of true row count,
  colgroup stays correct. Real-browser spot check (Playwright, ad hoc, against the real
  local SSAS instance) at the app's own default 250-visible-item cap: ~900ms query+render,
  27 DOM row-headers rendered (virtualized), ~72ms scroll response, zero console errors —
  confirms real-world responsiveness at the default operating point (does not by itself
  prove the full 50,000-row ceiling under real SSAS load, which the synthetic test
  covers). No performance regressions or gaps found. Backend concurrent-load testing
  remains open backlog work if picked up later.
  Verified: type-check/lint clean, frontend tests 210/210 (209 pre-existing + 1 new).
- `TASK-0016` (pilot-readiness slice): Checked each of the "Pilot ready" gate's 5
  components against actual repo state. Limits, accessibility, and security review were
  already closed by this task's earlier slices. The runbook (`docs/operations/
  RUNBOOK.md`) already existed and is substantively complete (first-response steps, a
  symptom/check/action table per documented error code, security-incident escalation,
  deploy/rollback guidance) — no gap, no change. Telemetry was the one real gap:
  `docs/operations/OBSERVABILITY.md` documents a full distributed-trace/metrics vision,
  but the codebase had `ILogger` in only 2 `src/Api` files (correlation middleware,
  global exception handler) plus 4 `src/Infrastructure.Ssas` files logging SSAS-operation
  START and FAILURE only — no log line existed anywhere for a request's SUCCESSFUL
  completion, and none at all for a validation failure (which returns directly rather
  than throwing, so it never reaches the global exception handler). The runbook's own
  "search trace by correlation ID" step would find nothing for the two most common real
  outcomes. Fixed: added `ILogger<QueriesController>`/`ILogger<ExportsController>` with
  structured completion/validation-failure logs using only the documented safe attributes
  (correlation ID, model ID, fingerprint, elapsed time, row/column/measure counts,
  truncation flags, warning count for queries; correlation ID, model ID, export ID,
  format, elapsed time, row count, byte count for exports) — never a filter, cell value,
  generated DAX, or raw identity, per `.claude/rules/backend.md` "Log fingerprints and
  timings, not raw sensitive filters or result values." Verified against the real running
  app: a real query through the actual UI produced the exact expected log line in the
  backend console. Full distributed tracing (`ActivitySource` spans) and aggregated
  metrics (p50/p95/p99, cache hit ratio) remain deliberately deferred — would need a real
  telemetry-platform choice (OpenTelemetry SDK + an exporter), a genuine infra/vendor
  decision not invented unilaterally, consistent with the performance slice's
  load-testing-tool deferral; this is a "Production ready" gate concern, not "Pilot
  ready." Also fixed, opportunistically: a pre-existing, unrelated whitespace-format
  violation in `src/Domain/Query/QueryResult.cs`, found while re-running `dotnet format
  --verify-no-changes` (not introduced this session, just never previously caught, and
  format_check must pass to commit).
  Verified: `dotnet build` clean (0 warnings/errors), `dotnet format --verify-no-changes`
  clean, Api.IntegrationTests 87/87, Sql.IntegrationTests 27/27, Ssas.IntegrationTests
  (real local SSAS instance) 234/236 (2 skipped, ADR-010, expected).
- **UX/UI review pass** (user-requested, not tied to a numbered task): added two new
  project agent definitions, `.claude/agents/ux-reviewer.md` and `.claude/agents/
  ui-reviewer.md` (read-only, recommendation-only, matching the existing architect/
  security-reviewer pattern), then ran both against the real running app (Playwright, ad
  hoc) to get concrete, screenshot-grounded findings. Implemented the findings both
  agents' own scoping flagged as in-scope (declined the two they themselves flagged as
  needing a separate, larger decision: saved-analysis list search/pagination, and a
  full secondary/danger button system across every dialog/toolbar). Fixes: Export
  toolbar button now has a visible text label, not just an icon (was `ActionMenu`'s
  icon-only trigger reused at toolbar level); Grand Total/subtotal rows, columns, AND
  value cells now actually render their shaded background (same CSS-specificity-loses-
  the-cascade bug class as this session's earlier sticky-corner fix — the modifier
  classes were losing to a more specific generic rule and had been silently no-op-ing);
  Model Explorer search narrows a table-name match to fields that also match instead of
  dumping every child unfiltered (falls back to all children only when the table name is
  the sole match); Properties panel gained a visible "Properties" heading and its
  collapse toggle now shows text in both states ("Hide ▸"/"◂ Show"), matching the
  shelves toggle's own convention; default crosstab column widths raised (160→190 row-
  header, 140→170 measure) to fit typical captions before resize is needed; Model
  Explorer leaf captions now ellipsis-truncate instead of wrapping to 2 lines (uneven row
  heights); Open-analysis dialog's Rename/Duplicate/Delete buttons now use new global
  `.button--secondary`/`.button--danger` classes (index.css) instead of looking
  identical to the primary "Open" action; Sort/Top-Bottom-N submit buttons no longer
  stretch full-width; Properties panel sections gained dividers; MemberPicker's list
  min-height reduced so a short list (e.g. Gender: M/F) doesn't leave a large blank
  rectangle; cleaned up several CSS `var(--x, <fallback>)` values whose fallback didn't
  match the real token in `:root` (dead code today since `:root` always defines them, but
  misleading to a future edit). One UX-reviewer finding (member-row indentation) was
  checked against real computed styles and found already correct (36px vs 20px padding-
  left) — not applied, since the agent's screenshot-based read didn't hold up under direct
  measurement. Verified: type-check/lint clean, frontend tests 212/212 (210 pre-existing +
  2 new: search narrowing/fallback, subtotal/grand-total cell shading), real-browser
  spot check of every fix together.
- **Member-search bug fix** (user-reported, not tied to a numbered task): the Model
  Explorer's member-value search box (e.g. typing into an expanded "Product Id" column's
  filter field) silently accepted input but never actually narrowed the list for any
  non-string column -- `MemberSearchDaxBuilder.Build` only ever added `CONTAINSSTRING` for
  `dataType == "string"`; every other type (int64, double, decimal, datetime, boolean)
  was a documented, scoped v1 simplification that returned the full unfiltered page
  regardless of search text, indistinguishable from a broken search from the user's own
  perspective. Fixed for int64/double/decimal/datetime by wrapping the column in DAX's own
  `FORMAT(column, "General Number"/"General Date")` before `CONTAINSSTRING` -- same
  substring semantics as a string column (searching "52" against a numeric Product Id
  column now matches 52, 152, 252, 520-529, 552, ...). No new injection surface: the only
  caller-influenced text (the search string) still goes through the same
  `DaxLiteralSerializer.Serialize` boundary as before; the format-string arguments
  ("General Number"/"General Date") are hardcoded, never derived from the request.
  `boolean` remains the one documented exception (only 2 possible members, no DAX-standard
  boolean-to-text format worth adding an untested shape for). Verified: real-SSAS proof
  test added (`AdomdMemberSearchProofTests.SearchAsync_SearchTextAgainstNumericColumn_
  FiltersToMatchingRealValues`) plus 5 new `MemberSearchDaxBuilderTests` unit cases;
  Ssas.IntegrationTests 240/242 (2 skipped, ADR-010), Api.IntegrationTests 87/87,
  Sql.IntegrationTests 27/27, `dotnet format --verify-no-changes` clean; confirmed against
  the real running app with Playwright (network-intercepted the actual filtered response).
- **Comprehensive functional QA + visual modernization pass** (user-requested, not tied to
  a numbered task): ran the `ux-reviewer` agent for a systematic functional test of every
  area in `docs/ux/INTERACTIONS.md` (Model Explorer, query building, run/undo/redo,
  crosstab, Context Filters, Save/Open, Export, panel collapse, edge states) and the
  `ui-reviewer` agent for a bold visual-modernization proposal (the user's own words: "the
  current design feels too plain"), both against the real running app with Playwright.
  QA result: overwhelmingly clean -- almost every area confirmed working exactly as
  documented, including several defensive-by-design behaviors (duplicate-add rejection,
  invalid-drop rejection, keyboard equivalents for every drag). Two real findings: (1) a
  structurally valid query result with genuinely zero matching rows/columns (e.g. a
  Context Filter excluding all fact rows) rendered as a totally blank grid body with no
  message, indistinguishable from a stuck query -- fixed with a "No results for the
  current filters." placeholder in `CrosstabPanel`, using `rowFields.length > 0 &&
  rowAxis.length === 0` (or the column equivalent) as the "genuinely empty, not just no
  axis fields configured" signal. (2) The Suppress-zero-rows/columns toggle's effect was
  inconclusive to the QA agent from live testing alone -- investigated directly: it IS
  correctly implemented, just not where first expected (in
  `SsasQueryResultTransformer.ApplySuppression`, a post-hoc client-adjacent filter over
  the raw SSAS result, not in `SsasDaxCompiler`'s DAX generation) and IS covered by 10
  passing dedicated tests (`Transform_ZeroRowSuppression_...`, etc.) -- no code change
  needed, the QA agent's own scenario just didn't happen to produce a
  genuinely-zero-with-at-least-one-real-zero row/column live. Also added a `title` tooltip
  clarifying "blank" (missing entirely) vs "zero" (a genuine 0 present) on all 4
  suppression checkboxes, since the distinction wasn't discoverable anywhere in the UI.

  Visual modernization: added a full elevation scale (`--shadow-xs/sm/md/lg`, slate-tinted
  rather than pure black), a radius scale (`--radius-xs/sm/md/lg/pill`), a 5-tier type
  scale (`--fs-display/heading/label/body/caption`, with `--fs-label` a new uppercase/
  letter-spaced micro-label tier for shelf/section titles and crosstab field-name corner
  cells), new surface tokens (`--panel-bg`/`--panel-bg-dark` deepened from ~3% luminance
  difference from white to a genuinely distinct tone; `--panel-bg-tint` new, for zebra
  striping), and activated the two design tokens that existed but were applied nowhere
  (`--navy` -> the product bar's new dark masthead background; `--accent` -> a new
  metadata-status dot in the status bar, always paired with its existing text label, never
  color-only). Applied: dark masthead + light workspace (the dominant modern SaaS toolbar
  pattern); real shadows on every dialog (previously none at all, just a border on a dim
  overlay) and on shelves/chips; Undo/Redo/Reset workspace/Refresh metadata demoted to the
  existing `.button--secondary` style with glyph prefixes (↶ ↷ ⟲ ⟳), leaving Run Query/
  Save/Save As/Open/Export as the visually primary toolbar actions; crosstab header band
  now genuinely distinct from the body (panel-bg + heavier bottom border, was
  indistinguishable white-on-white); zebra striping and row hover added to the crosstab
  body (previously neither existed), both excluding subtotal/grand-total cells via `:not()`
  -- exclusion, not a specificity race, is what keeps their own shading intact, avoiding
  the same class of cascade bug this file has already documented and fixed twice; native
  checkbox/radio `accent-color` tokenized (previously bare OS-default chrome, leaking
  whatever blue the browser defaults to). Explicitly out of scope, per the UI reviewer's
  own report: a dark-mode theme (the navy masthead is one dark band within an otherwise
  intentionally light-only app, not a step toward a theme toggle), a full SVG icon system
  (only 4 safe Unicode glyphs added, matching the app's existing glyph-only convention),
  and further toolbar-button priority decisions beyond the unambiguous Undo/Redo/Reset
  trio (a UX, not visual, call).
  Verified: type-check/lint clean, frontend tests 213/213 (212 pre-existing + 1 new for
  the empty-result message), real-browser visual + computed-style verification (header
  band background/border, zebra tint on non-total rows, grand-total shading preserved
  through hover, corner-label uppercase/letter-spacing, product-bar navy/white-text, shelf
  shadow/radius all confirmed via Playwright against the real running app).
- Executive teal/navy design system (user-supplied mockup "analysis-studio-teal-navy",
  applied as the strict default style per the user's explicit request): full retoken of
  `src/Web/src/index.css` (`--primary` teal #0e8388, `--navy`/`--navy-deep` masthead pair,
  `--canvas` gray page vs `--bg` white surfaces, navy-tinted shadows, 13.5px body /
  11px-uppercase micro-label type scale, Inter-first LOCAL font stack — no external font
  loading) plus a codified button hierarchy (bare `<button>` = the ONE teal primary per
  surface; `.button--secondary` outlined, `.button--ghost` quiet toolbar commands,
  `.button--navy` Export, `.button--danger`). Shell restructured in `AppShell.tsx/.css`:
  navy gradient masthead with teal brand-mark tile + uppercase subtitle and right-aligned
  translucent connection selector; white toolbar with divider-separated command groups
  (Undo/Redo | Refresh/Reset | Run Query + Auto-run | Save/Save As/Open | Export); the
  Auto-run checkbox restyled as a real-checkbox switch (`appearance:none`, semantics
  untouched); the four shelves grouped into a raised "Query builder" card whose header
  keeps an uppercase title, the collapse toggle, and (while collapsed) a live
  "N rows · N columns · N filters · N measures" summary; NEW Model Explorer collapse
  (previously none) — both side panels now collapse to thin rails with vertical uppercase
  labels (never icon-only); shelves render as dashed-dropzone wells with a 3px top accent
  strip that turns teal when populated (`shelf--active`, Shelf.tsx) plus an aria-hidden
  item-count badge; field chips are solid-navy pills, Measures chips solid-teal
  (`.shelf--measures` override); metadata-load failure renders as a soft red left-accent
  chip; navy-deep status bar bookends the shell. Codified as a STRICT rule doc
  `.claude/rules/design-system.md` (tokens-only colors, palette roles, one-teal-primary
  rule, micro-label typography, no frameworks, no external assets). Verified: type-check/
  lint clean, 213/213 frontend tests (all pre-existing accessible names/roles deliberately
  preserved — collapse buttons keep their aria-labels, count badges are aria-hidden),
  real-browser Playwright computed-style checks (masthead gradient navy-800→900, teal Run
  Query/switch/measure-pill, navy field pill/Export, canvas workspace, white panels,
  11px-uppercase panel titles, status bar navy-deep) and 3 screenshots including a real
  populated crosstab (Calendar Year × Internet Total Sales against local SSAS).
- Model Explorer multi-selection (user request: "só dá pra arrastar 1 por 1"): Ctrl/Cmd+click
  toggles, Shift+click selects a contiguous range, plain click collapses to one; keyboard
  parity is Space/Shift+Arrow/Escape (project rule: every drag action needs a keyboard
  equivalent). Selection is homogeneous by family (objects vs member values) so a drop is
  never ambiguous, and is pruned whenever rows leave the tree. Dragging a selected row
  carries the whole selection on NEW batch MIME types
  (`application/x-ssas-object-batch`, `application/x-ssas-member-batch`) written alongside
  the existing single-item payloads, so every pre-existing drop path keeps working
  untouched. A selection action bar gives the same action without a pointer. Core state
  change: `historyStore` gained `dispatchCommands` (an `apply-many` reducer action) so a
  multi-object gesture is ONE undo step instead of N — a 6-field drop no longer burns 6 of
  the 20 history slots — with per-command validation preserved (rejected commands are
  skipped, `lastAppliedCount` lets AppShell announce "4 items added, 1 skipped" honestly).
  Also added `gestureId`, a monotonic per-gesture counter the announcement effects key on,
  so per-gesture context can never leak into a later gesture and a repeated identical
  failure announces twice instead of being swallowed as "unchanged". Bug found by the new
  tests and fixed: a multi-value drag onto Rows/Columns/Measures fell through every branch
  of `Shelf.handleDrop` and was silently ignored, where a single-value drag correctly
  reported why it was refused — the axis check now happens before payload selection, since
  the rule is identical for both. Nothing here hardcodes table/column names: selection keys,
  drag payloads, and batch inserts are all objectIds resolved through the live model's
  `ObjectAuthorization`, so a different model works unchanged (names appear only in test
  fixtures). Verified: type-check/lint clean, 227/227 frontend tests (213 pre-existing + 14
  new), and a real-browser Playwright run against local SSAS — Ctrl+click 3, Shift+click
  range 5, "Add" produced 5 Rows chips with a "5 items added." announcement, and ONE Undo
  cleared all 5.
- Model Explorer legibility pass (user request: friendlier font, colored backgrounds per
  kind, folder icons, a kind filter). Font stack now puts `"Segoe UI Variable Text"` ahead
  of `"Segoe UI"`: measured in the real browser on the target machine, Inter is NOT
  installed (it silently fell back), while Segoe UI Variable Text — Windows 11's current UI
  face — is, so this is what actually changes the rendered glyphs, at zero dependency and
  with no external font loading. Object kind is now a tint BEHIND the field name (teal for
  measures, amber for levels; columns stay plain) instead of a repeated "column"/"measure"
  badge beside it: the badge cost ~50px of a 280px panel and truncated most real field
  names ("Internet Total Dis…"), which the tint removes entirely — verified in-browser,
  full names like "Country Region Name" now fit. Each table carries an inline-SVG folder
  icon (no external asset) tinted teal when the table contributes measures and amber when
  it is a pure dimension. New kind filter (All / Columns / Measures / Hierarchies) as a
  radiogroup — one tab stop plus arrow keys rather than four — which composes with the
  existing search box and drops tables left with nothing to show. Color is never the sole
  carrier: every row's aria-label still names its kind. Verified: type-check/lint clean,
  231/231 frontend tests (+4 for the kind filter), real-browser computed-style checks and
  screenshots against local SSAS.
- Silently truncated results fixed (found while answering a user question about row
  limits). The backend has always produced `QueryResult.warnings` for axis truncation
  (`MaxVisibleAxisItems`, default 250), source-row truncation (`MaxSourceRows`, 50k),
  rendered-cell truncation (`MaxRenderedCells`, 100k), and suppression-hidden rows/columns,
  and `warnings: string[]` existed on the frontend type — but NOTHING rendered it, so a
  result cut at 250 members looked identical to a complete one. Reproduced live: a
  4-field Geography row axis returned `rowAxisCount: 250`, `truncatedByRowLimit: true`,
  warning "Row axis truncated to 250 members (configured limit)", none of it visible.
  `CrosstabPanel` now renders every warning as an amber advisory banner above the grid
  (advisory, not the red error treatment — the result is usable, just not the whole
  picture). Also removed a duplicated font-family declaration: `.app-shell`'s `font:`
  shorthand restated an older stack and silently pinned the shell to it, so `index.css`
  `:root` is now the single source of truth for the family and `.app-shell` sets only
  metrics. Related finding, NOT changed: `QueryLimits.DefaultVisibleAxisItems` (50) is
  dead config — declared and present in appsettings but read nowhere; only
  `MaxVisibleAxisItems` is enforced. Confirmed at the same time that totals are correct as
  built: SSAS returns the Grand Total row inside the SAME query (`ROLLUPADDISSUBTOTAL`
  in `SsasDaxCompiler`, arriving as `cells[0]` with `isGrandTotal: true`) evaluated over
  the FULL row set, so it stays right even when the displayed rows are truncated; and a
  "no column totals" report was correct behavior, since an empty Columns shelf leaves a
  single measure column with nothing to total across. Verified: type-check/lint clean,
  233/233 frontend tests (+2), real-browser check showing the banner and a Grand Total of
  60,398 over all rows while only 250 were listed.
- Query limits raised from 250 to 100,000 visible axis members, after measuring the real
  end-to-end cost rather than guessing (user decision, for a project whose model has ~15M
  rows at the lowest grain). Measured against the local model by replaying a real request
  body at increasing cardinalities: 250 rows / 0.05 MB / 49 ms round trip; 18,485 / 3.15 MB
  / 216 ms; 27,660 / 4.56 MB / 280 ms; 46,144 / 8.8 MB / 559 ms; 88,058 / 15.58 MB /
  1,087 ms. Cost is linear at **~186 bytes per row** (~8 µs/row in SSAS, ~12 ms JSON parse
  per 10k rows). Browser side at 88k rows: first paint ~1.4 s, a full ten-jump scroll sweep
  ~1 s, **30 DOM rows** and a flat 117 MB heap — the existing `useWindowedList`
  virtualization holds up without change, so the 250 cap was the only thing limiting scale.
  500,000 rows was rejected on the same evidence: ~93 MB payload, ~6 s round trip on
  localhost with no network at all, and a projected ~660 MB heap per tab.
  New values (`appsettings.json` AND the C# defaults in `QueryLimits`, kept in sync so
  `CreateDefault()` and deployed config tell one story): `MaxVisibleAxisItems` 100,000,
  `MaxRenderedCells` 500,000, `MaxSourceRows` 300,000, `QueryTimeoutSeconds` 120.
  `MaxRenderedCells` is the real payload governor once the axis cap is high — it is what
  stops a 100k-row axis being multiplied by ten measures — so the two must move together.
  Key framing for capacity questions: on-screen rows track the CARDINALITY of the fields on
  the axis, not the size of the model; 15M facts grouped by product category is 4 rows.
  Known and accepted: exports share the same `QueryLimits` instance and transformer
  (`ExportsController` line ~129), so this raises the export ceiling identically — there is
  still no separate bulk-extraction budget, which the user chose to leave as is for now.
  Verified: 354/354 backend tests (Sql 27, Ssas 240, Api 87; 2 ADR-010 skips), and real-
  browser runs at 27k and 88k rows.
- Truncation modal (`TruncationDialog.tsx`, user request: "add a message popup if user
  filters return more than the max line"). The amber banner alone was too easy to miss for
  what is silent data loss, so a truncated result now also raises a modal naming how many
  rows are shown, which limit was hit, the server's own warning strings verbatim (they name
  the exact configured limit an administrator would raise), and how to narrow the result.
  It explicitly states that totals stay correct, since they are evaluated by SSAS over the
  full result before truncation — the single most likely misreading of a partial grid.
  Fires ONLY on the complete -> truncated transition, tracked by a ref: with auto-run on,
  every shelf change re-runs the query, and popping a modal on each still-truncated result
  would make the workspace unusable. The banner remains the persistent indicator. Reuses
  NamePromptDialog's focus-trap/Escape/focus-restore conventions and its shared stylesheet.
  Verified: 241/241 frontend tests (+5), and a real-browser run with the limit temporarily
  lowered via an env var to force truncation against live SSAS — modal shown with
  `aria-modal="true"`, focus landing on "Got it", Escape dismissing it, and the banner plus
  the live-region announcement both present behind it.
- `TASK-0017` (hierarchy/level browsing and "Run Query" button): Users can now browse SSAS
  Tabular natural/user hierarchies and their levels in the Model Explorer tree (Table >
  Hierarchy > Level, a new tree depth added to existing Table > Column/Measure structure);
  insert a Level as a single Rows/Columns/Filters field exactly like a Column; and browse a
  Level's member values reusing the existing lazy-loaded member-picker, driven off the
  level's underlying column's object ID. Added: explicit "Run Query" toolbar button wired to
  pre-existing `useAnalysisQuery.runNow()` (no new request path). Core design decision:
  every Tabular hierarchy level resolves to its underlying column BEFORE reaching axis
  validation (inside `AnalysisValidator.BuildAuthorizedObjects`); from that point on, a
  Level is `AnalysisObjectKind.Column` to every downstream consumer (DAX compiler,
  authorization, member browsing, duplicate-detection). No `AnalysisObjectKind.Level` enum
  value exists; DAX compiler has zero Level-specific code (verified by independent security-
  and code-reviewer via grep+read). Required correctness fix: duplicate-detection now
  compares resolved `(TableName, MemberName)` tuples, not raw object IDs, preventing a
  Column and Level that resolve to the same physical column from silently collapsing two
  `QueryPlanColumn` entries. Backend: `AdomdSsasMetadataService` gained TMSCHEMA_HIERARCHIES/
  TMSCHEMA_LEVELS DMV reads; `HierarchyMetadata`/`LevelMetadata` records; `TableMetadata.
  Hierarchies` collection; new level-authorization loop in validator (sits inside existing
  hidden-table guard). Frontend: new `levelObjectId` builder; new `ExplorerHierarchyNode`/
  hierarchy tree in `ExplorerTableNode`; level leaves carry `memberSearchObjectId` set to
  underlying column's `column::` ID (member search never sends `level::` IDs). Independent
  security-reviewer pass: no blocking findings (hidden tables' hierarchies are hidden,
  hidden levels produce identical rejection to columns, duplicate-detection fix is complete,
  DAX compiler unchanged, member-browsing fallback is fail-safe). Independent code-reviewer
  pass: no correctness defects (3 low-severity test-coverage gaps closed: measures physical-
  key collision proof, cross-kind member-list stale-data flash, HTTP-level hierarchy/level
  serialization in camelCase JSON).
  Verified: `dotnet build`/`dotnet format --verify-no-changes` clean, `test_unit`
  (Api.IntegrationTests) 87/87 (41 pre-existing + 46 new), `test_persistence`
  (Sql.IntegrationTests) 27/27 (pre-existing, unaffected), `test_integration`
  (Ssas.IntegrationTests) 234/234 passed, 2 skipped (ADR-010, including new real-SSAS
  hierarchy/level resolution and member-browsing proofs), frontend all tests 193/193 across
  16 files (151 pre-existing + 42 new), type-check/lint/build clean, zero vulnerable
  packages.

## Verified facts

- MVP engine: SSAS Tabular with server-generated DAX.
- Frontend: React + TypeScript, bootstrapped with Vite (`src/Web`). Automated test
  runner is Vitest + Testing Library + jest-axe + jsdom (ADR-011); run with
  `cd src/Web && npm run test`.
- Backend: ASP.NET Core Web API + ADOMD.NET (`src/Api`, `src/Domain`,
  `src/Infrastructure.Ssas`), solution file `SsasStudio.slnx`.
- Identity approach chosen for this spike: Windows Integrated Authentication
  (Negotiate/Kerberos), not EffectiveUserName and not Entra ID. Implemented in
  `src/Api/Program.cs` + `src/Api/Identity/HttpCallerIdentityAccessor.cs`; per-user
  delegation requires Kerberos constrained delegation, which is unverified (see
  Blockers).
- A local SQL Server Analysis Services instance is running on this machine
  (`MSSQLServerOLAPService`) and hosts a reachable `Adventure Works Internet Sales`
  catalog. `dotnet test tests/Ssas.IntegrationTests` connects to it for real (process
  identity) and passes.
- Standard users must never submit arbitrary DAX. Enforced in this bootstrap: the only
  DAX executed is one fixed, whitelisted statement per known connection id
  (`src/Infrastructure.Ssas/Diagnostics/ReferenceDaxQueries.cs`); no code path accepts
  DAX, table names, or column names from a request.
- SSAS is authoritative for RLS and OLS. Metadata is read only from MDSCHEMA_* schema
  rowsets, which SSAS itself filters by the connecting identity; no app-layer filtering
  is applied to that result. The Model Explorer additionally never renders or allows
  insertion of any table/column/measure with `isVisible: false` (modeler-hidden), on
  top of SSAS's own OLS filtering.
- The `ModelMetadata` contract (`src/Domain/Metadata/ModelMetadata.cs`) now includes
  hierarchies and levels (TASK-0017): `TableMetadata.Hierarchies` collection with
  `HierarchyMetadata` records containing `LevelMetadata` records. Each level carries
  the name of its underlying column (`ColumnName`), used for resolution before validation.
  Display folders, descriptions, and synonyms remain unimplemented; hierarchy browsing
  and member-value inspection are now supported (TASK-0017). `ColumnMetadata.DataType`/
  `MeasureMetadata.DataType` are populated from real Tabular Object Model types (TASK-0003),
  not hardcoded.
- Canonical analysis state (`src/Web/src/state/analysisState.ts`) is independent of
  transient UI/result state, and every axis gesture is an explicit, invertible-by-
  construction command with a bounded (20-action) undo/redo history
  (`src/Web/src/state/historyStore.ts`). Query execution works end to end:
  `src/Web/src/state/useAnalysisQuery.ts` runs whenever the analysis is queryable (at
  least one measure and one row-or-column field), preserving the last successful
  `CrosstabGrid` result during refresh/error per `.claude/rules/frontend.md`. Drill,
  sort, Top/Bottom N, totals, suppression, and swap are now modeled (TASK-0013): see
  `docs/tasks/TASK-0013-drill-sort-topbottom-swap-totals-suppression.md`.
- DAX is compiled only from authorized semantic IDs, never accepted as text from a
  request: `SsasDaxCompiler` (`src/Infrastructure.Ssas/Dax/`) is the only place DAX
  text is assembled, and every table/column/measure name and every filter literal
  passes through one tested quoting/serialization utility
  (`DaxIdentifierQuoting`/`DaxLiteralSerializer`) — the fix modeled directly on the
  injection vulnerability found in the sibling reference project's
  `MembersController.cs`. `AnalysisValidator` resolves every object ID against the
  caller's own freshly fetched, security-scoped metadata snapshot before compilation.
- MDX is post-MVP but adapter boundaries must remain engine-neutral.
- Recommended first deployment: Windows Server behind IIS near on-prem SSAS (still
  proposed; not built or exercised in this spike, which runs locally).

## Blockers / decisions still needed

- **RBAC/Diagnostics-role model — documented but not implemented. Scope decision needed.**
  `docs/architecture/SECURITY.md` documents a role-based access control (RBAC) model
  with four roles (Viewer, Author, Model Administrator, Support Diagnostics) and
  specifies that the Diagnostics role gates access to generated DAX and technical
  metadata. The codebase has zero role/claims checking anywhere; every authenticated
  Windows identity is treated identically (per-user cancellation/export caps apply, but
  no role-based permissions exist). Currently safe by omission (no endpoint exposes
  generated DAX or diagnostics data to anyone), but it's a real architecture-vs-
  implementation gap. Unlike ADR-010 (RLS/OLS two-identity proof), which is a deferred
  proof with an explicit re-visit trigger, this is an unimplemented feature that was
  designed but never scoped for the MVP. Flag for a product/architecture decision:
  (a) implement RBAC enforcement before exposing any diagnostics endpoints, (b)
  remove the RBAC design from SECURITY.md if roles are permanently deferred (v2+), or
  (c) add a v2 roadmap item. Not a code bug; documented as a gap, not silently absent.
  See `docs/tasks/TASK-0016-security-resilience-hardening.md` "Pass 1, finding 3" for
  full detail.
- **Two-identity RLS/OLS proof (AC-02, AC-16, TASK-0001) — deferred, not blocking.**
  Per ADR-010, intentionally postponed to the end of the project rather than resolved
  now. When resumed it still needs (a) two controlled Windows identities in two
  different SSAS roles on a non-production model with an RLS filter and an OLS-hidden
  object configured, and (b) a way to obtain a delegation-capable `WindowsIdentity` for
  each in-process. This machine is a non-domain (`WORKGROUP`) sandbox, so Kerberos
  constrained delegation cannot be configured or proven here. Scaffolded and documented
  in `tests/Ssas.IntegrationTests/RlsOlsTwoIdentityProofTests.cs` (both tests
  `[Fact(Skip=...)]`).
- Whether same-machine impersonation of two local Windows accounts (no domain) is a
  sufficient stand-in for the two-identity proof, or whether a domain-joined
  environment is required, is unresolved — needs an infrastructure/security decision
  before the deferred proof is resumed.
- Final Entra ID vs. Windows Integrated/Kerberos decision for production remains
  provisional; this spike only implements and locally exercises Windows Integrated.
- ~~SQL persistence target and migration strategy (no persistence code exists yet)~~ --
  partially resolved by TASK-0014: technology/provider is EF Core with SqlServer
  (docs/project/TECH_STACK.md), implemented and tested (InMemory provider for automated
  tests, since no live SQL Server instance is confirmed reachable in this sandbox). Still
  open: no real SQL Server instance has actually been provisioned/verified anywhere for
  this project (unlike the confirmed-running local SSAS instance), and real EF Core
  migrations remain blocked on a `Microsoft.EntityFrameworkCore.Design` dependency
  vulnerability (a hand-written SQL script is the interim schema-provisioning path -- see
  `docs/tasks/TASK-0014-save-open-rename-duplicate-delete-with-etag.md` "Design
  decisions").
- CI/CD platform and deployment ownership.
- dnd-kit/TanStack Query/Zustand (docs/project/TECH_STACK.md "planned stack") were
  deferred in TASK-0002 in favor of native HTML5 drag-and-drop and plain component
  state (ADR-012); revisit when Phase 3/4 interaction complexity outgrows this.
- ~~TASK-0013 independent security-reviewer/code-reviewer pass~~ — done; see
  `docs/tasks/TASK-0013-drill-sort-topbottom-swap-totals-suppression.md` "Independent
  review findings and fixes". All findings fixed and re-validated.
- ~~Stale `dotnet run` process (`SsasStudio.Api.exe`) locking `src/Api/bin/Debug`~~ —
  resolved; the follow-up session's `dotnet build SsasStudio.slnx --no-restore` and
  `dotnet test tests/Api.IntegrationTests` both ran clean.

## Next action

TASK-0017 (hierarchy/level browsing and "Run Query" button) is complete, including a
full implementation with independent security-reviewer and code-reviewer passes, all
findings closed (see "Active work" above and `docs/tasks/TASK-0017-hierarchy-level-browsing-
and-run-query.md`). All four TASK-0016 slices (security + resilience, accessibility,
performance/load, pilot-readiness) are now complete (see "Active work" above), closing
the roadmap "Pilot ready" gate (docs/project/ROADMAP.md: "Limits, telemetry,
accessibility, security review, and runbook complete"). What remains, deliberately
deferred pending decisions this session did not make unilaterally: backend concurrent-
load testing (needs a load-testing tool choice) and full distributed tracing/metrics
(needs a telemetry-platform choice) — both "Production ready" gate concerns, not "Pilot
ready" blockers. Next work should be guided by user prioritization: whether to tackle
either of those platform decisions, the "Production ready" gate's other components
(deploy/rollback tested, ownership/SLA agreed), additional user-requested features, or
other roadmap items.
`.vibe/commands.yaml` has verified, working commands — see that file rather than re-
detecting them. Note: TOPN's own tie-break behavior for genuinely tied measure values
remains a documented, non-blocking residual gap (see TASK-0005 "Result") worth revisiting
if it becomes a real product concern. Flag the RBAC/Diagnostics-role unimplemented-design
gap in the product/architecture decision queue (see "Blockers / decisions still needed" above).
Revisit `RlsOlsTwoIdentityProofTests` and the deferred RLS/OLS acceptance criteria (ADR-010)
near project end, before declaring the roadmap "Security viability" gate closed.
