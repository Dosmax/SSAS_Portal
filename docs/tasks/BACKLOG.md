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

- **TASK-0018 — Define the default row/column axis ordering when no explicit sort is
  active.** `SUMMARIZECOLUMNS` + `ROLLUPADDISSUBTOTAL` is compiled without an `ORDER BY`
  unless the user asked for a sort, and DAX guarantees no order in that case. Measured
  against the real server (`IncomeStatementsCube`, Account OCG Hierarchy): rollup and
  detail rows arrive interleaved, depths in arrival order `6 4 0 2 3 1 5 1 2 4 5 3 6 ...`.
  The Compact tree builder (`src/Web/src/features/crosstab/compactRows.ts`) already groups
  members into a real parent-before-children arrangement, but it deliberately preserves the
  RECEIVED order among siblings so that an explicit sort still wins — which means sibling
  order is currently non-deterministic when there is no explicit sort. Two runs of the same
  analysis can legitimately list the same siblings differently, and Tabular layout and
  exports inherit the same non-determinism.
  Scope: decide the expected ordering contract first (natural key order per level? the
  hierarchy's own `ordinal`? a documented default `ORDER BY`?), then implement. Do NOT
  change the compiled DAX before that contract is agreed — an `ORDER BY` added to every
  query has a real cost at the row counts this project now allows (100,000 visible axis
  members), and the right answer may be a client-side sort instead.
  Raised by the Compact-layout investigation; see `docs/CHANGELOG.md` "Blank rows in the
  Compact layout".

## User-requested features (beyond original backlog)

- ~~TASK-0017 — Hierarchy/Level browsing and "Run Query" button.~~ Done, see
  `docs/tasks/TASK-0017-hierarchy-level-browsing-and-run-query.md` (implementation +
  independent security-reviewer/code-reviewer pass; no blocking findings, 3 test-coverage
  gaps closed).
