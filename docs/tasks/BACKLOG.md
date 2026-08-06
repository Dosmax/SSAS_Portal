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

## User-requested features (beyond original backlog)

- ~~TASK-0017 — Hierarchy/Level browsing and "Run Query" button.~~ Done, see
  `docs/tasks/TASK-0017-hierarchy-level-browsing-and-run-query.md` (implementation +
  independent security-reviewer/code-reviewer pass; no blocking findings, 3 test-coverage
  gaps closed).
