# Completed Task Index

> **Purpose:** Keep a one-line index of completed tasks without loading detailed history.  
> **Read when:** Looking for whether work was completed or locating a specific archived task.  
> **Related:** [archive/README.md](archive/README.md), [CURRENT.md](CURRENT.md), [../CHANGELOG.md](../CHANGELOG.md)  
> **Do not auto-load:** Normal task execution.

All ten numbered tasks below are complete. Each was implemented, validated, and put through
an independent security-reviewer and code-reviewer pass, with findings fixed and re-verified;
detail lives in the task's own file, not here.

| Task | Delivered |
|---|---|
| [TASK-0001](TASK-0001-security-viability-and-bootstrap.md) | Bootstrap, ADOMD.NET connectivity, metadata discovery. Two-identity RLS/OLS proof scaffolded and deferred (ADR-010) |
| [TASK-0002](TASK-0002-metadata-explorer-and-workspace-shell.md) | Model Explorer, canonical state with undo/redo, shelves, workspace shell |
| [TASK-0003](TASK-0003-query-engine-and-crosstab.md) | Validator, DAX compiler, executor, transformer, `POST /queries`, crosstab |
| [TASK-0004](TASK-0004-analysis-interactions-lazy-member-picker-and-context-filters.md) | Member search endpoint, lazy member picker, context filters |
| [TASK-0005](TASK-0005-dax-compiler-sorting-and-top-bottom-n.md) | Sorting and overall Top/Bottom N in the DAX compiler |
| [TASK-0013](TASK-0013-drill-sort-topbottom-swap-totals-suppression.md) | Drill, sort/Top-N/totals UI, swap axes, and the real suppression implementation |
| [TASK-0014](TASK-0014-save-open-rename-duplicate-delete-with-etag.md) | Saved analyses with ETag concurrency; EF Core persistence project |
| [TASK-0015](TASK-0015-csv-xlsx-exports.md) | CSV/XLSX export, re-authorized inline, TTL-bounded and capped |
| [TASK-0016](TASK-0016-security-resilience-hardening.md) | Security+resilience, accessibility, performance, and pilot-readiness hardening |
| [TASK-0017](TASK-0017-hierarchy-level-browsing-and-run-query.md) | Hierarchy/level browsing and the explicit Run Query button |

Work not tied to a numbered task is recorded in [../CHANGELOG.md](../CHANGELOG.md).
