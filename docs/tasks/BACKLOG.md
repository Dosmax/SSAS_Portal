# Backlog

> **Purpose:** List prioritized future tasks compactly without full task context.  
> **Read when:** Selecting or planning upcoming work.  
> **Related:** [README.md](README.md), [../project/ROADMAP.md](../project/ROADMAP.md), [CURRENT.md](CURRENT.md)  
> **Do not auto-load:** Completed task details and source reference.

## P0 / Phase 0–1

- TASK-0001 — Security viability and repository bootstrap.
- TASK-0002 — ASP.NET Core host, Problem Details, telemetry, and health skeleton.
- TASK-0003 — React application shell and design-system foundation.
- TASK-0004 — Administrator-managed connection/model catalog.
- TASK-0005 — Security-scoped Tabular metadata discovery.

## P0 / Phase 2–3

- TASK-0006 — Model Explorer search and semantic object information.
- TASK-0007 — Canonical analysis state and command/undo store.
- TASK-0008 — Rows/Columns/Filters/Measures shelves with keyboard parity.
- TASK-0009 — Validator and deterministic DAX compiler foundation.
- TASK-0010 — ADOMD execution and typed result transformer.
- TASK-0011 — Virtualized hierarchical crosstab and query lifecycle.

## P0 / Phase 4–6

- TASK-0012 — Lazy member picker and context filters.
- ~~TASK-0013 — Drill, sort, overall Top/Bottom, swap, totals, suppression.~~ Done, see
  `docs/tasks/TASK-0013-drill-sort-topbottom-swap-totals-suppression.md` (independent
  review pass still pending).
- ~~TASK-0014 — Save/open/rename/duplicate/delete with ETag.~~ Done, see
  `docs/tasks/TASK-0014-save-open-rename-duplicate-delete-with-etag.md` (structured
  self-review pass performed in place of an unavailable independent-reviewer sub-agent).
- ~~TASK-0015 — CSV/XLSX exports.~~ Done, see
  `docs/tasks/TASK-0015-csv-xlsx-exports.md` (independent security-reviewer/code-reviewer
  pass, 1 Blocking + 4 Medium/Low findings fixed).
- ~~TASK-0016 — Security, resilience, accessibility, performance, and pilot-readiness
  hardening.~~ Done, see `docs/tasks/TASK-0016-security-resilience-hardening.md` — all 4
  slices closed (holistic security+resilience audit; accessibility audit; performance/
  load audit; pilot-readiness audit closing the telemetry gap for success/failure
  logging). Full distributed tracing/metrics (OpenTelemetry/APM platform choice) remains
  open, but is a Production-ready-gate decision, not a Pilot-ready blocker.

## Open

- **TASK-0020 — Investigate and remediate the `nanoid` advisory before production.**
  `cd src/Web && npm audit` reports 1 high-severity finding: "nanoid: custom generators can
  loop indefinitely when size is zero". `nanoid` is a **transitive development dependency**,
  pulled in through Vite's own toolchain -- it is not a direct dependency, and it does not
  ship in the built bundle.
  Pre-existing and NOT introduced by TASK-0019: `package.json` and `package-lock.json` were
  not touched by that task, which deliberately changed no dependency. Recorded here rather
  than fixed in place, because a dependency bump is its own change with its own validation
  (lockfile update, build, full frontend suite) and does not belong inside a feature commit.
  Scope: confirm the advisory's real exposure for a dev-only transitive package, then either
  upgrade the dependency chain that pulls it in, or record an accepted-risk decision with
  the reasoning. Must be closed (either way) before a production deployment.

- ~~**TASK-0018 — Deterministic axis ordering.**~~ Implemented, pending PO validation; see
  `docs/tasks/TASK-0018-deterministic-axis-ordering.md`.
  **This entry's original premise was wrong and is corrected here:** it claimed the compiler
  emitted no `ORDER BY`. It always has, with every axis field appended ASC as a tie-breaker.
  The real defect was that those keys read only the grouping VALUES, so a rollup row and the
  deeper rows it summarizes could tie — ragged padding, all-blank members — and DAX orders
  tied rows arbitrarily. Fixed by adding the `IsSubtotal` flag columns ROLLUPADDISSUBTOTAL
  already emits to the `ORDER BY`, ahead of each field's own value key. Sort By Column is
  split out as TASK-0021.

- ~~**TASK-0022 — Hierarchy-aware nested measure sorting.**~~ Done, PO-validated; see
  `docs/tasks/TASK-0022-hierarchy-aware-nested-measure-sorting.md`. Original entry kept
  below for its evidence.

  P0, blocks hierarchical parity.
  **User problem:** sorting a hierarchy by a measure currently sorts every row globally by
  its own aggregated value, so parents land after descendants and branches interleave.
  Proven on the real server (`Account OCG Hierarchy`, 3 levels, 53 rows, `Actual`): DESC
  gave 12 parent-after-descendant positions and 3 branch re-entries; ASC gave 36 and 2.
  Compact masks it by rebuilding the tree client-side while Tabular, CSV and XLSX show the
  payload order — so the layouts disagree, which is itself a defect.
  **Outcome:** a measure sort orders SIBLINGS within each parent, the whole branch travels
  with the member it belongs to, and every consumer sees one sequence.
  **Scope:** a per-level ordering key in `SsasDaxCompiler` — for each axis level, the
  measure aggregated at that level's own ancestor path — composed as: ancestor path,
  `IsSubtotal DESC`, that level's measure key, then the existing semantic tie-breaker.
  Server-side only.
  **Non-goals:** moving ordering to the frontend or the transformer; letting Compact keep
  compensating for a different payload order; changing what TASK-0018 already fixed.
  **Dependencies:** TASK-0018.
  **Risk:** high — DAX compiler; architect and security-reviewer gates apply. Cost driver:
  one extra aggregated sort-key column per axis level, so a 6-level hierarchy adds 6
  `CALCULATE` projections. Needs measurement against the 100,000-member ceiling before
  acceptance.
  **Impact:** backend only. Frontend unchanged; `compactRows.ts` reverts to defence in
  depth rather than compensation.
  **Security:** sort keys keep resolving from the caller's own authorized metadata; no new
  request-supplied identifier.
  **Acceptance:** parent immediately precedes its descendants under measure ASC and DESC;
  two branches stay contiguous; ties fall back to the semantic key; Compact, Tabular, CSV
  and XLSX return the same semantic sequence.
  **Tests:** compiler tests for the composed key; payload-level contiguity assertions
  (parent-before-descendant count = 0, branch re-entries = 0) rather than ORDER BY string
  fragments; a real-SSAS proof on `Account OCG Hierarchy`.
  **Manual:** sort by `Actual` and confirm each parent keeps its own children beneath it.

- ~~**TASK-0021 — Model-defined semantic ordering (Sort By Column).**~~ ACCEPTED by the PO
  2026-08-13; see `docs/tasks/TASK-0021-model-defined-semantic-ordering.md`.
  Original entry kept below for its discovery notes.
  **User problem:** month names, fiscal periods, and any label whose alphabetical order is
  not its business order sort alphabetically today. TASK-0018 made ordering deterministic,
  but deterministic is not the same as semantically correct.
  **Outcome:** an axis field orders by the order its model author defined.
  **Scope:** read SortByColumn (TMSCHEMA_COLUMNS) in `AdomdSsasMetadataService`; add it to
  the `ModelMetadata` contract; resolve it in `AnalysisValidator` like any other authorized
  object; use it as the ordering expression in `SsasDaxCompiler` in place of the displayed
  column, falling back to TASK-0018 behavior when the model defines none.
  **Non-goals:** client-side ordering; user-chosen sort columns; any other metadata
  expansion (display folders, KPIs, translations) — separate P1 work.
  **Dependencies:** TASK-0018 committed first.
  **Risk:** high — DAX compiler plus metadata contract, so architect and security-reviewer
  gates apply.
  **Impact:** backend only (metadata service, contract, validator, compiler).
  **Security:** the sort column must be resolved from the caller's own authorized metadata
  snapshot, never accepted from the request, or it becomes a new way to reference a hidden
  or OLS-restricted column.
  **Acceptance:** a month-name or fiscal-period field orders by its model-defined key in
  both layouts and both export formats; a field with no Sort By Column keeps TASK-0018's
  deterministic fallback; ordering stays deterministic across repeated runs.
  **Tests:** compiler tests for the substituted ordering expression and for the fallback;
  a real-SSAS proof against a fiscal-period field on the corporate model.
  **Manual:** put Fiscal Period on Rows and confirm chronological, not alphabetical, order.
  **Discovery (read-only, corporate dev server, `IncomeStatementsCube`):** 40 of 293
  columns define a Sort By Column, and **all 40 sort targets are hidden** `(IsHidden=True)`.
  Visible display columns point at hidden sort columns — for example `Account OCG L1..L5`,
  `Department` and `Fund` each reference a dedicated `*_Sort` column. Two consequences
  that shape the design before any code is written:
  1. The sort column must influence ordering while staying UNDISCOVERABLE — never in
     Model Explorer, never selectable, never accepted as a request-supplied object ID.
     It is resolved server-side from the caller's own authorized snapshot only.
  2. The affected fields include the Account OCG levels this project has been testing
     against, so their current alphabetical order is very likely semantically wrong
     today. The task is worth more than the month-name case suggested.
  OLS remains the gate: if the hidden target is not authorized for the caller, fall back
  to the TASK-0018 deterministic order and surface a non-sensitive reason.

- ~~**TASK-0023 — Decouple hierarchy levels from hidden physical columns.**~~ ACCEPTED by the
  PO 2026-08-13. P1, raised by
  TASK-0021 discovery; see `docs/tasks/TASK-0023-decouple-hierarchy-levels-from-hidden-columns.md`.
  **User problem:** a level's visibility is derived from its underlying column's, so on the
  corporate income statements model 19 of 86 levels and 9 of 18 visible hierarchies — every
  `Fiscal Period` one — never reach the Model Explorer at all.
  **Outcome:** levels are addressed by their own semantic identity; hidden columns leave the
  payload; the fiscal-period hierarchies become usable.
  **Risk:** high — public metadata contract, member-browsing authorization, saved-analysis
  compatibility. OLS-restricted must stay distinct from merely hidden.

## Milestone-aligned entries (2026-08-13 parity audit)

Shaped from [../project/FEATURE_PARITY.md](../project/FEATURE_PARITY.md) and sequenced by
[../project/ROADMAP.md](../project/ROADMAP.md). Capabilities the audit found Missing but not
yet task-shaped stay in the parity matrix until they are promoted here — an unshaped gap is
recorded honestly rather than given a false ID.

Still P0 and deliberately not task-shaped yet, because each needs a decision before scope
exists: two-identity RLS/OLS proof (deferred by ADR-010, blocked on controlled identities),
observability platform choice, load testing at the configured ceilings, deployment and
rollback validation.

- **TASK-0024 — Prove Kerberos constrained delegation end to end.**
  **User problem:** deployed behind IIS under a service account, every user would reach SSAS
  as that account and per-user RLS would silently stop applying. Nobody would see an error —
  they would see someone else's numbers.
  **Outcome:** a second user's query provably reaches SSAS as themselves through a deployed
  topology, not through the developer's own process identity.
  **Scope:** a delegation-capable host configuration; SPN and constrained-delegation setup;
  an end-to-end proof that `identitySource` is delegation rather than
  `ProcessIdentityFallback`; a runbook entry for diagnosing the failure mode.
  **Non-goals:** Entra ID; changing the authentication scheme; any application-layer
  security trimming as a workaround.
  **Dependencies:** a domain-joined environment and someone who can create SPNs. Neither is
  available on the development machine.
  **Risk:** high — the single largest production risk in the product.
  **Impact:** infrastructure and configuration; little or no application code.
  **Security:** this IS the security boundary. A partial pass is a fail: if delegation works
  for one identity and silently falls back for another, RLS is not enforced.
  **Acceptance:** two identities in different SSAS roles retrieve different authorized data
  through the deployed topology, with logs showing delegation for both.
  **Tests:** unskip `RlsOlsTwoIdentityProofTests`; assert the resolved identity source.
  **Manual:** sign in as a second user on a deployed instance and compare results.

- **TASK-0025 — Decide and enforce the RBAC model.**
  **User problem:** `docs/architecture/SECURITY.md` specifies four roles gating generated DAX
  and technical metadata; the codebase has zero role or claims checking. It is safe today
  only because no endpoint exposes that data to anyone — a design-versus-implementation gap
  that will be filled by accident the first time someone adds a diagnostics endpoint.
  **Outcome:** either roles are enforced, or the design stops promising them.
  **Scope:** a scope decision first (implement now / remove from the design / schedule for
  v2), then the chosen path. If implemented: claims-based authorization, one gate per
  documented role, and the diagnostics surface those roles exist to protect.
  **Non-goals:** per-analysis sharing permissions (P3, and dependent on this decision);
  replacing SSAS as the authority for data security.
  **Dependencies:** none technically; the decision is the blocker.
  **Risk:** high — it changes what an authenticated user may see.
  **Impact:** backend authorization, and any future diagnostics UI.
  **Security:** roles must gate generated DAX, technical metadata and correlation-level
  diagnostics. They must never be used to trim result data — SSAS remains authoritative.
  **Acceptance:** every documented role is either enforced or removed from the design, with
  no third state.
  **Tests:** positive and negative authorization per role; a negative test proving an
  unauthorized role cannot read generated DAX.
  **Manual:** exercise the diagnostics surface as an unauthorized user.

- **TASK-0026 — SSAS metadata fidelity: folders, descriptions, perspectives, KPIs, measure groups.**
  **User problem:** the explorer is flat within a table. On a real model that means hundreds
  of fields in one list, with no way to find the ones a modeler grouped together, and no
  description to disambiguate two similar names.
  **Outcome:** the explorer reflects how the model was authored.
  **Scope:** read display folders, descriptions, perspectives, KPIs and measure groups from
  the `TMSCHEMA_*` rowsets; extend the public metadata DTO deliberately, one property at a
  time; render folders as tree structure and descriptions as accessible help text.
  **Non-goals:** translations and synonyms (separate, and they need a locale decision);
  Detail Rows Expressions (belongs with drill-through); any model editing.
  **Dependencies:** TASK-0023 slice B, so the payload is cleaned before it grows.
  **Risk:** medium — public contract expansion, and every new property is a potential leak.
  **Impact:** metadata service, DTO and mapper, explorer tree.
  **Security:** each new property is judged on its own: a description is authored prose and
  may be shown; anything that names an object the caller cannot otherwise see is not.
  Perspectives must never be used as a security boundary — they are a convenience view.
  **Acceptance:** a model with folders browses as a folder tree; hidden objects stay absent.
  **Tests:** reader tests per rowset; DTO boundary tests per added property; explorer tree
  tests for folder nesting and for a model that declares none.
  **Manual:** browse a folder-organized model and confirm the structure matches Excel's field
  list for the same model.

- **TASK-0027 — Advanced label, value and date filters.**
  **User problem:** filtering is member include/exclude only. "Accounts containing SALARY",
  "amounts over 1M", "the last three periods" all require picking members by hand.
  **Outcome:** operator-based filters alongside member selection.
  **Scope:** a typed operator vocabulary (contains, begins with, between, greater than, top
  of period, relative date) compiled server-side into DAX; UI per data type; filters
  participate in the existing analysis definition and undo history.
  **Non-goals:** arbitrary user expressions in any form; client-side filtering of results.
  **Dependencies:** none.
  **Risk:** high — it is DAX compilation, so the compiler and literal-serialization gates
  apply.
  **Impact:** validator, compiler, filter UI, persistence shape.
  **Security:** operators are a closed vocabulary; operands are typed literals serialized
  through the existing path. No operand ever reaches DAX as raw text.
  **Acceptance:** each operator returns the same rows the equivalent manual member selection
  would; an unknown operator is refused, not ignored.
  **Tests:** compiler tests per operator including special characters and type mismatches;
  negative tests for unknown operators.
  **Manual:** filter accounts by text, amounts by value, and periods by relative date.

- **TASK-0028 — Typed Show Values As calculations.**
  **User problem:** every comparison — share of parent, share of total, difference from last
  period — has to be done outside the tool.
  **Outcome:** a measure can be presented as a declared calculation without anyone writing
  DAX.
  **Scope:** a closed set of calculation kinds (% of parent row/column, % of grand total,
  difference from, running total), compiled server-side and evaluated by SSAS; the crosstab
  shows the calculated presentation alongside or in place of the base measure.
  **Non-goals:** user-authored expressions; unrestricted calculated measures; recomputing
  anything in JavaScript.
  **Dependencies:** deterministic ordering (done) — a running total is meaningless without it.
  **Risk:** high — compiler work, and a wrong result here is invisible to the user.
  **Impact:** validator, compiler, transformer, crosstab, exports.
  **Security:** the kind is an enum, never text; the base measure must already be authorized.
  **Acceptance:** each kind matches the equivalent PivotTable calculation on the same model;
  grid and both exports agree.
  **Tests:** compiler tests per kind; a percentage-of-parent test on a ragged hierarchy;
  export-agreement tests.
  **Manual:** apply each kind and reconcile one row against Excel.

- **TASK-0029 — Drill-through / Show Details.**
  **User problem:** a user who spots an odd number cannot see what makes it up without
  leaving for another tool.
  **Outcome:** the rows behind a cell, bounded and authorized.
  **Scope:** read Detail Rows Expressions where the model defines them, fall back to the
  model's default detail behavior where it does not; a bounded, cancellable, exportable
  detail result; explicit truncation.
  **Non-goals:** unbounded extraction; a general table browser; any path that returns rows
  the caller's RLS would not allow.
  **Dependencies:** TASK-0026 (Detail Rows Expressions come with the metadata slice).
  **Risk:** high — it returns row-level data, which is exactly what RLS governs.
  **Impact:** metadata, a new query path, a new result surface, exports.
  **Security:** the detail query runs under the same effective identity as everything else;
  RLS does the filtering; the row cap is explicit and surfaced, never silent.
  **Acceptance:** detail rows for a cell reconcile to that cell's value; a restricted user
  sees fewer rows without being told why.
  **Tests:** authorization tests; truncation tests; a reconciliation test.
  **Manual:** drill a cell, export the detail, reconcile the total.

- ~~**TASK-0030 — Stop asking SSAS for subtotals nobody asked for.**~~ ACCEPTED by the PO
  2026-08-13, all four totals states; see `docs/tasks/TASK-0030-rollup-shape-follows-subtotals.md`.
  Original entry kept below for its measurements.

  Stop asking SSAS for subtotals nobody asked for.
  **User problem:** an 11-level hierarchy with 3 measures and one context filter takes 13-15
  seconds, and roughly 10 of those seconds buy nothing. Turning "Show subtotals" OFF does not
  make it faster, because it does not change the query at all.
  **Measured** on `income-statements-cube`, `Responsibility Hierarchy` (11 levels), Actual +
  Budget + YTD Budget, filtered to FY 2026/27, through the running API:

  | Shape | End to end | SSAS | Rows |
  |---|---:|---:|---:|
  | 11 levels, no totals | 2.7 s | ~1.5 s | 2,937 |
  | 11 levels, row totals ON (today) | 11-15 s | ~9.8-29 s cold | 19,085 |
  | 1 / 3 / 5 / 6 / 11 levels, totals ON | 1.1 / 1.25 / 2.3 / 3.5 / 13 s | | |

  Cost tracks the LEVEL COUNT only. Dropping from 3 measures to 1 changed nothing (11.2 s vs
  14.2 s); removing the context filter made it SLOWER (15.4 s), as expected. TASK-0021's model
  sort keys cost nothing measurable (2,290 ms vs 2,297 ms with them suppressed), and the
  captured DAX confirms none is even emitted for this hierarchy.
  **Root cause:** `SsasDaxCompiler.AppendAxis` branches on `Totals.Rows`/`Totals.Columns`
  only -- it never reads `Totals.Subtotals`. With totals on it emits
  `ROLLUPADDISSUBTOTAL(c1, "__rowTotal0", ... c11, "__rowTotal10")`, asking SSAS for twelve
  granularities. The transformer then discards the subtotal rows when the user has them off.
  16,148 of the 19,085 returned rows are rollup rows.
  **Outcome:** a grand total costs one extra granularity, not eleven.
  **Scope:** when subtotals are off, roll the axis up as ONE group --
  `ROLLUPADDISSUBTOTAL(ROLLUPGROUP(c1, ..., cn), "__rowTotal0")` -- with the matching single
  flag column and a single structural ORDER BY key. Both axes. A probe of exactly this shape
  measured **2.8 s end to end, ~1.5 s in SSAS**, against 11.1 s today. The probe was a timing
  instrument only: it was NOT verified to place the grand-total row correctly (it returned the
  same 2,937 rows as the no-totals shape, so the total row's presence is unconfirmed), and it
  has been reverted. Confirming that is the first job of this task, not an assumption to
  inherit.
  **Non-goals:** changing what subtotals mean when they ARE on -- twelve granularities is then
  what the user asked for; client-side aggregation of any kind.
  **Dependencies:** none. TASK-0018's structural ordering must keep working with one flag.
  **Risk:** high -- DAX compiler, and a wrong rollup silently changes displayed totals.
  **Impact:** compiler, query-result transformer, the ordering contract.
  **Security:** none new; no identifier or literal handling changes.
  **Acceptance:** with subtotals off, the grand total is present and equals today's value, no
  subtotal row is returned, and the same analysis runs in a small fraction of the time. With
  subtotals on, behavior and ordering are byte-identical to today.
  **Tests:** compiler tests for both shapes on rows and on columns; a transformer test that
  the grand total survives with one flag; a regression test that subtotals ON is unchanged.
  **Manual:** the 11-level Responsibility analysis with subtotals off, timed, and its grand
  total reconciled against the same analysis with subtotals on.

  **Deeper limit, not in this task:** even with subtotals ON and legitimately needed, 13-15
  seconds is poor. That is SSAS computing twelve granularities over three measures, and the
  only remedies are model-side (aggregations, a flattened parent-child column) or product-side
  (query on demand per expanded branch). Worth its own investigation once this one lands.

- **TASK-0032 — Security-scoped metadata cache.** DONE, see
  `docs/tasks/TASK-0032-security-scoped-metadata-cache.md`. The setting existed and did
  nothing; every request re-read the whole model. App-side cost per query fell from 700 ms to
  48 ms at 341 rows and from 2,098 ms to 94 ms at 2,938 rows.

- **TASK-0033 — Result pipeline profiling.** PROFILING DONE, no optimization implemented, see
  `docs/tasks/TASK-0033-result-pipeline-profiling.md`. The profile disqualified four of the
  five proposed optimizations: **the query is 97% SSAS**, and everything the application does
  with the result costs about 230 ms of 10,600. The ~12,000 ms TASK-0032 attributed to a
  super-linear transform was the PowerShell client consuming a 13 MB body slowly -- with a
  streaming consumer, serialization and the write take 85-103 ms and transformation 130 ms.
  Only response compression remains worth considering (22x for 10 ms of CPU), and its benefit
  is argued from compressibility, not measured over a real link.

- **TASK-0035 — Response compression.** DONE, see
  `docs/tasks/TASK-0035-response-compression.md`. 13,621,003 bytes go out as 348,326 (Brotli)
  or 632,022 (gzip); the decompressed payload is proved equivalent by a gate that carries its
  own control. Codec CPU is below the noise of a ~1,750 ms per-request baseline. Two measured
  surprises: Brotli at CompressionLevel.Fastest is WORSE than gzip over HTTP (1,194,895 bytes)
  because quality 1 does not survive the flush boundaries of a streamed response — an isolated
  codec benchmark predicts the opposite — and the first equivalence gate could not fail, since
  it compared raw bytes across requests that each carry their own correlationId. The real-link
  benefit remains expectation, not evidence, and IIS double-compression is guarded by a new
  web.config but not verified against a real IIS.

- **TASK-0034 — Incident: eight source files were never in the repository.** CLOSED, see
  `docs/tasks/TASK-0034-untracked-source-incident.md`. Two unanchored `.gitignore` rules
  (`exports/`, `diagnostics/`) matched four source folders at depth, so eight files — including
  the SSAS error-sanitization path that three security reviews had reasoned about — were never
  committed and a clean clone did not build. Every build, suite and audit passed throughout,
  because all of them read the working tree. Rules anchored, files committed and reviewed as
  new code, clean clone built and tested, and `scripts/audit-repo-integrity.py` added to the
  commit gate; it was proved to fail against the pre-fix state before being trusted.

  **Follow-ups from reviewing the eight files** (pre-existing behavior, none blocking):
  `AdomdConnectionException` is classified as `ConnectionFailed` without the message-based
  sub-classification the other ADOMD exception shapes get, so an access-denied at connection
  time reads as a 503 rather than a denial; `SsasErrorCode.ModelChanged` is wired end to end
  but no code path ever returns it, and BACKEND.md's "memory" category has no code at all; the
  access-denied match requires both "access" and "denied" in the message, which common SSAS
  phrasing ("does not have access to") would miss; `POST /reference-query` does not go through
  the per-user concurrency limiter that `QueriesController` uses; and there is no negative
  authorization test for that endpoint mirroring the existing `GetMetadata` one.

- **TASK-0031 — Make deep hierarchies usable when subtotals ARE wanted.** Discovery COMPLETE
  and REMEASURED 2026-08-18, see
  `docs/tasks/TASK-0031-deep-hierarchy-performance-discovery.md`. Both application-only wins it
  originally proposed are now done (metadata cache, TASK-0032; compression, TASK-0035) and its
  own timing split was wrong — the "9.7 s of serialization" was mostly the metadata read, and
  the 20.7 s baseline was a buffering HTTP client. **The "12x" is withdrawn.** Remeasured with
  one streaming consumer and a warm cache: incremental loading is **23.7x faster to the first
  usable screen** (461 ms against 10,949 ms) and **0.9x — slightly SLOWER — to reach the same
  end state** (12,499 ms across 11 requests). Also measured: at
  MaxConcurrentInteractiveQueriesPerUser = 2, six simultaneous queries give 2x HTTP 200 and
  4x HTTP 429, so any UI that expands branches in parallel meets that limit. Lazy loading is
  still NOT approved for production.
  Original entry below.
  **User problem:** with subtotals legitimately on, an 11-level hierarchy still takes 13-20
  seconds. TASK-0030 removed the work nobody asked for; this is the work that was asked for,
  and it is still too slow to explore with.
  **Outcome:** a deep hierarchy with subtotals is workable interactively.
  **Scope: technical discovery FIRST -- no compiler change until it concludes.** Compare, with
  measurements rather than argument: loading branches on demand (query what the user opened,
  not the whole tree); computing subtotals only for expanded branches; several smaller queries
  instead of one large one; a parent-child model shape; model-side aggregations. Judge each on
  cost, on what it does to the query lifecycle, and on whether grid and exports can still
  agree. Only then propose an implementation.
  **Non-goals:** modifying the corporate model as part of the investigation; client-side
  aggregation; removing subtotals the user asked for.
  **Dependencies:** TASK-0030, whose measurements are the baseline.
  **Risk:** high if it changes the query lifecycle; a per-branch strategy changes when
  queries run, which touches Auto-run, undo/redo, drill state and export consistency.
  **Impact:** potentially compiler, executor, transformer, drill state and exports.
  **Security:** any per-branch query must authorize its branch the same way a full query
  does; a branch identifier must never widen the authorized field set.
  **Acceptance:** an 11-level hierarchy with subtotals is explorable without a wait the user
  would call broken, and grid and exports still agree.
  **Tests:** whatever the chosen strategy needs, plus a benchmark against TASK-0030's numbers.
  **Manual:** the same Responsibility analysis the PO reported, with subtotals on.

## User-requested features (beyond original backlog)

- ~~TASK-0017 — Hierarchy/Level browsing and "Run Query" button.~~ Done, see
  `docs/tasks/TASK-0017-hierarchy-level-browsing-and-run-query.md` (implementation +
  independent security-reviewer/code-reviewer pass; no blocking findings, 3 test-coverage
  gaps closed).

