# Feature Parity Matrix

> **Purpose:** Say what the product can actually do today, measured against the analysis
> workflows of IBM Cognos Analysis Studio and Excel PivotTables, so sequencing rests on
> evidence instead of impressions.
> **Read when:** Choosing the next milestone, shaping a backlog entry, or answering "do we
> already have X".
> **Related:** [ROADMAP.md](ROADMAP.md), [REQUIREMENTS.md](REQUIREMENTS.md), [../tasks/BACKLOG.md](../tasks/BACKLOG.md), [../PRODUCT_OWNER.md](../PRODUCT_OWNER.md), [../STATE.md](../STATE.md)
> **Do not auto-load:** Task bodies, archive, reference specification.

Audited 2026-08-13 by reading the implementation, not the documentation, and by exercising
the running API against the corporate development connection where a capability could be
observed end to end. The comparison target is functional parity with the *useful* workflows
of those two products — never pixel-level cloning.

## How to read a status

| Status | Means |
|---|---|
| **Complete** | A user finishes the workflow end to end today, with automated coverage |
| **Partial** | Works, but a named part of the workflow is missing or unproven |
| **Missing** | No implementation. A type, a comment or a backlog entry does not count |
| **Blocked** | Implemented or implementable, but unusable here for want of infrastructure |
| **Out of scope** | Deliberately excluded by the product boundaries |

A capability is never marked Complete because a type exists. Where the evidence is a
measurement, the measurement is named.

## Core analysis

| Capability | Status | Evidence / gap |
|---|---|---|
| Deterministic axis ordering | Complete | TASK-0018. Structural flag, explicit sort, model key, caption tie-break, all server-side in `ORDER BY` |
| Model-defined ordering (Sort By Column) | Complete | TASK-0021, committed `599bcfe`; PO manual validation still open |
| Hierarchy drill and ragged hierarchies | Complete | Compact tree, collapse/expand all and one level at a time, blank structural levels compressed, `(Blank)` preserved |
| Whole-hierarchy insertion | Complete | Drag or row menu inserts every level in order |
| Nested measure sorting, hierarchy-aware | Complete | TASK-0022. A branch sorts as a unit; parent/child contiguity holds |
| Totals and subtotals | Complete | `ROLLUPADDISSUBTOTAL`, evaluated by SSAS, never recomputed client-side |
| Blank and zero suppression | Complete | Server-side, on both axes |
| Top/Bottom N by count | Partial | Count only. Percentage and cumulative contribution are Missing. Genuine measure ties have a documented residual gap (TASK-0005) |
| Member include/exclude filters | Complete | Bounded, lazy, paged member picker |
| Filter by hierarchy level | Complete | Only since TASK-0023 slice A (`954fb43`); the picker used to be refused for every level |
| Advanced label, value and date filters | Missing | No operator-based filtering (contains, between, top-of-period) |
| Multi-select filtering | Complete | Member picker and explorer multi-selection both batch |
| Crosstab multi-selection | Missing | Single-cell context menu only; no range |
| Show Values As calculations | Missing | No implementation |
| Rank, percentile, comparison calculations | Missing | No implementation |
| Drill-through / Show Details | Missing | No implementation |
| Custom sets | Missing | No implementation |
| Arbitrary user DAX or MDX | Out of scope | Product boundary. Every query is compiled from authorized semantic IDs |

## SSAS metadata fidelity

| Capability | Status | Evidence / gap |
|---|---|---|
| Tables, columns, measures | Complete | `TMSCHEMA_*`, security-scoped per caller |
| Hierarchies and levels | Complete | Restored by TASK-0023 slice A: 86 of 86 levels and 18 of 18 hierarchies now reach the explorer, previously 67 and 9 |
| Hidden objects | Partial | Hidden objects are never insertable, but hidden COLUMNS are still serialized to the browser (165 of 273 on the corporate model) and filtered client-side. TASK-0023 slice B removes them |
| Sort By Column | Complete | TASK-0021 |
| Format strings | Complete | Measure `FormatString` drives display text |
| Data types | Complete | Fixed mapped vocabulary; an unmapped type excludes the column rather than guessing |
| Display folders | Missing | The explorer is flat within a table |
| Descriptions | Missing | Not read |
| Perspectives | Missing | Not read |
| KPIs | Missing | Not read |
| Dynamic format strings | Missing | Not read |
| Translations | Missing | Not read |
| Synonyms | Missing | Not read |
| Measure groups | Missing | Not read |
| Detail Rows Expressions | Missing | Prerequisite for drill-through |
| Compatibility-level differences | Missing | No detection or branching |
| Semantic-model editing | Out of scope | Product boundary |

## Excel-like usability

| Capability | Status | Evidence / gap |
|---|---|---|
| Compact layout | Complete | Single row-header column, indentation, no repeated parent values |
| Tabular layout | Complete | Same semantic sequence as Compact |
| Outline layout | Missing | Third layout not built |
| Repeat / do-not-repeat labels | Missing | Compact never repeats; not a user choice |
| Subtotal placement choice | Missing | Placement is fixed (rollup ahead of its branch) |
| Contextual grid actions | Complete | Context menu with expand/collapse, sort, filter, keyboard equivalents |
| Undo and Redo | Complete | Every axis gesture is invertible by construction, bounded 20-action history |
| Auto-run | Complete | Real checkbox control, restyled |
| Virtualized rendering | Complete | Crosstab body, metadata and member lists |
| Freeze headers, resize, auto-fit, persisted widths | Missing | No implementation |
| Cell/range selection and TSV clipboard | Missing | No implementation |
| Slicers | Missing | No implementation |
| Fiscal/date timeline | Missing | No implementation. The fiscal-period hierarchies it would drive only became reachable in TASK-0023 slice A |
| Conditional formatting | Missing | No implementation |
| Quick PivotChart | Missing | No implementation |
| Generic dashboard designer | Out of scope | Product boundary |

## Persistence and collaboration

| Capability | Status | Evidence / gap |
|---|---|---|
| Save, Open, Rename, Duplicate, Delete | Complete | With ETag optimistic concurrency, owner-checked before the ETag comparison |
| Analysis ownership | Complete | Every operation is scoped to `ownerId` |
| SQL provisioning | Partial | LocalDB provisioned locally (`cb77e93`) from the hand-written scripts; EF Core migrations still blocked on a `Microsoft.EntityFrameworkCore.Design` transitive advisory, and no server-side environment is provisioned |
| Folders, favorites, recent, tags, descriptions | Missing | The persisted record carries none of them |
| Read-only sharing | Missing | Every analysis is private to its owner |
| User/group permissions | Missing | Depends on the RBAC decision below |
| Version history and restore | Missing | One current version per analysis |
| Stable URLs | Missing | The workspace holds no route state |
| Writeback / planning | Out of scope | Product boundary |

## Export and diagnostics

| Capability | Status | Evidence / gap |
|---|---|---|
| CSV export | Complete | Same pipeline and ordering contract as the grid |
| XLSX export | Partial | Produced, but unformatted: no number formats, no hierarchy indentation, no analysis-information worksheet, no visible-filter sheet |
| Export selection or detail export | Missing | Whole result only |
| Correlation ID | Complete | On every response and every problem detail |
| Query duration and result size | Complete | Logged as fingerprints and timings, never raw filters or values |
| Truncation warnings | Complete | Explicit dialog; nothing is silently truncated |
| Cancel a running query | Complete | `IQueryCancellationRegistry`, `CancellationToken` through every async boundary |
| Support diagnostics without exposing values | Partial | The logging discipline holds, but the role-gated diagnostics surface in `SECURITY.md` does not exist |

## Production readiness

| Capability | Status | Evidence / gap |
|---|---|---|
| Windows Integrated authentication | Complete | Negotiate, fail-closed connection catalog |
| RLS/OLS authority in SSAS | Complete by design | Never simulated by trimming results; metadata and data run under one effective identity |
| Two-identity RLS/OLS proof | Blocked | Scaffolded and skipped. Needs two controlled Windows identities in different SSAS roles; open sub-decision on whether same-machine impersonation suffices |
| Kerberos constrained delegation | Blocked | The biggest production risk. Local Negotiate resolves to NTLM, so SSAS sees the developer only because the API runs as them. Behind IIS under a service account without delegation, per-user RLS would silently stop applying |
| Integration test infrastructure | Blocked | 24 `RequiresSsas` tests need a local Adventure Works instance no machine here hosts. Reported BLOCKED, never as passing |
| RBAC | Missing | `SECURITY.md` specifies four roles; the codebase has zero role or claims checking. Safe by omission today because no endpoint exposes role-gated data. Needs a scope decision, not just implementation |
| Telemetry | Partial | Structured success/failure logging exists; distributed tracing and metrics await an exporter decision |
| Load testing | Missing | The 100,000-visible-item and 500,000-cell ceilings have never been exercised |
| Deployment and rollback | Missing | Windows/IIS topology is proposed, never built or exercised |
| `nanoid` advisory | Missing | Still open: `nanoid <3.3.17`, high severity, `npm audit fix` available and unapplied |

## What the audit changed

Two entries were re-measured rather than inherited, and both were wrong in the documents:

- hierarchy levels were recorded as present; 19 of them, and 9 whole hierarchies, were
  invisible (fixed in TASK-0023 slice A);
- SQL persistence was recorded as an absolute blocker; LocalDB was available on the
  development machine all along.

Treat any row here as a claim with a date on it. Re-measure before building on one.
