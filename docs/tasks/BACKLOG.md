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

- **TASK-0022 — Hierarchy-aware nested measure sorting.** P0, blocks hierarchical parity.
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

- ~~**TASK-0021 — Model-defined semantic ordering (Sort By Column).**~~ Implemented,
  pending PO validation; see `docs/tasks/TASK-0021-model-defined-semantic-ordering.md`.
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

- **TASK-0023 — Decouple hierarchy levels from hidden physical columns.** P1, raised by
  TASK-0021 discovery; see `docs/tasks/TASK-0023-decouple-hierarchy-levels-from-hidden-columns.md`.
  **User problem:** a level's visibility is derived from its underlying column's, so on the
  corporate income statements model 19 of 86 levels and 9 of 18 visible hierarchies — every
  `Fiscal Period` one — never reach the Model Explorer at all.
  **Outcome:** levels are addressed by their own semantic identity; hidden columns leave the
  payload; the fiscal-period hierarchies become usable.
  **Risk:** high — public metadata contract, member-browsing authorization, saved-analysis
  compatibility. OLS-restricted must stay distinct from merely hidden.

## User-requested features (beyond original backlog)

- ~~TASK-0017 — Hierarchy/Level browsing and "Run Query" button.~~ Done, see
  `docs/tasks/TASK-0017-hierarchy-level-browsing-and-run-query.md` (implementation +
  independent security-reviewer/code-reviewer pass; no blocking findings, 3 test-coverage
  gaps closed).

