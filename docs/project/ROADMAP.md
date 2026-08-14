# Delivery Roadmap

> **Purpose:** Sequence the work into risk-first milestones with exit gates, and record which
> MVP phases are already behind us.
> **Read when:** Selecting or sequencing work and release planning.
> **Related:** [FEATURE_PARITY.md](FEATURE_PARITY.md), [REQUIREMENTS.md](REQUIREMENTS.md), [MVP_ACCEPTANCE.md](MVP_ACCEPTANCE.md), [../tasks/BACKLOG.md](../tasks/BACKLOG.md), [../PRODUCT_OWNER.md](../PRODUCT_OWNER.md)
> **Do not auto-load:** Detailed implementation files or historical completion.


## Where we are

The MVP phase plan below (Phases 0–6) is delivered up to and including analysis
interactions, persistence and export. What remains is not "finish the MVP" — it is closing
the trust and production gaps, then earning analysis parity. That is what the milestones
express, and they supersede the phase table for sequencing.

Milestone priorities use the same P0–P3 meaning as
[PRODUCT_OWNER.md](../PRODUCT_OWNER.md) §7. Status per capability lives in
[FEATURE_PARITY.md](FEATURE_PARITY.md) and is not repeated here.

## Milestone P0 — Trust, consistency and production foundations

Nothing in P1–P3 is worth building on an engine a user cannot trust, or on a deployment
that silently drops per-user security.

| Item | State |
|---|---|
| Deterministic axis ordering | Done (TASK-0018) |
| Model-defined ordering | Done and accepted (TASK-0021) |
| Hierarchy-aware nested measure sorting | Done (TASK-0022) |
| Hierarchy levels reachable at all | Done and accepted (TASK-0023 slice A) |
| Hidden columns off the wire | Done and accepted (TASK-0023 slice B) |
| Rollup shape follows the totals state | Done and accepted (TASK-0030) |
| Kerberos constrained delegation proof | Open — the single largest production risk |
| Two-identity RLS/OLS proof | Open, blocked on controlled identities. Also carries the rollup-shape verification transferred from TASK-0030: the grouped and no-grand-total rollups have only ever been proven under an unrestricted identity |
| SQL persistence provisioning beyond one dev machine | Open |
| RBAC decision and enforcement | Open — decide scope before building any diagnostics surface |
| `nanoid` advisory remediation | Open |
| Observability platform decision | Open |
| Load testing at the configured ceilings | Open |
| Deployment and rollback validation | Open |

**Exit gate.** A second user reaches SSAS as themselves through a deployed topology; the
same analysis run twice is byte-identical in grid and both exports; no known open advisory.

## Milestone P1 — Analysis parity

The workflows an Analysis Studio user expects and cannot currently perform.

| Item | Notes |
|---|---|
| Richer SSAS metadata | Display folders, descriptions, perspectives, KPIs, measure groups. Also the prerequisite for drill-through (Detail Rows Expressions) |
| Advanced filters | Label, value and date operators; not just member include/exclude |
| Typed Show Values As | % of parent, % of total, difference from — declared kinds, never user DAX |
| Rank and comparison calculations | Same constraint |
| Drill-through / Show Details | Bounded, authorized, exportable |
| Crosstab multi-selection | Range selection and selected-member actions |
| Advanced Top/Bottom | Percentage and cumulative contribution; resolve the tie-break gap |

**Exit gate.** An analyst completes a real monthly review — filter, rank, compare, drill to
detail — without leaving for Excel.

## Milestone P2 — Excel-like usability

Everything here is presentation. None of it may change a number.

| Item | Notes |
|---|---|
| Outline layout | Third layout beside Compact and Tabular |
| Repeat labels and subtotal placement | User choices, not fixed behavior |
| Freeze, resize, auto-fit, persisted widths | Persisted per analysis |
| Cell/range selection and TSV clipboard | Paste into Excel without an export |
| Slicers | Visible, direct-manipulation filters |
| Fiscal timeline | Now buildable — the fiscal-period hierarchies only became reachable in TASK-0023 slice A |
| Custom sets | Named reusable member sets |
| Conditional formatting | Presentation only |
| Quick PivotChart | One chart from the current crosstab, not a dashboard designer |

**Exit gate.** A PivotTable user works a full session without asking where a familiar
control went.

## Milestone P3 — Collaboration and enterprise operation

| Item | Notes |
|---|---|
| Read-only sharing | Depends on the RBAC decision from P0 |
| Folders, favorites, recent, tags, descriptions | Persisted-record expansion |
| Version history and restore | Requires a compatibility decision on the analysis definition |
| Enhanced export | Formatted XLSX, analysis-information worksheet, visible filters, hierarchy indentation |
| Support diagnostics | Role-gated; never exposes filters, values or generated DAX to an unauthorized role |
| Stable URLs | Route state for an analysis |
| Operational ownership and SLA | Not a code deliverable |

**Exit gate.** A team shares analyses without emailing files, and support diagnoses a
report without seeing anyone's data.

## Permanently out of scope

Unless the PO changes the product direction: arbitrary user-written DAX; arbitrary MDX;
semantic-model editing; writeback or planning; a generic dashboard designer; unrestricted
calculated measures; reconstruction of totals in JavaScript.

## MVP phase plan (historical)

| Phase | Indicative duration | Deliverables |
|---|---:|---|
| 0. Discovery and security spike | 1–2 weeks | Auth path, ADOMD connection, metadata proof, DAX execution under two roles, OLS proof, UX prototype |
| 1. Foundation and catalog | 1–2 weeks | Solution, CI/CD, ASP.NET host, React shell, identity, catalog, telemetry, Problem Details |
| 2. Metadata and workspace shell | 2 weeks | Explorer/search, shelves, pointer/keyboard insertion, canonical state, undo/redo, empty states |
| 3. Query engine and base crosstab | 2–3 weeks | Validator, DAX compiler, executor, transformer, grid, formats, run/cancel/stale result |
| 4. Analysis interactions | 2 weeks | Members/filters, drill, sort, swap, totals, suppression, limits, properties |
| 5. Persistence and export | 1–2 weeks | Save/open/rename/duplicate/delete, ETag, CSV/XLSX, audit |
| 6. Hardening and pilot | 2 weeks | Security, performance, accessibility, browser tests, runbook, pilot fixes |

## Epics

- E1 Identity and connection
- E2 Semantic metadata
- E3 Workspace authoring
- E4 Query execution
- E5 Analysis operations
- E6 Persistence and export
- E7 Production readiness

## Gates

| Gate | Exit |
|---|---|
| Security viability | Two users produce different SSAS-authorized metadata/data; no app-layer trimming |
| Technical alpha | Metadata tree → shelves → generated DAX → result grid works for one model |
| Feature complete | All P0 interactions and save/export; acceptance suite passes |
| Pilot ready | Limits, telemetry, accessibility, security review, and runbook complete |
| Production ready | Pilot defects resolved, deploy/rollback tested, ownership/SLA agreed |
