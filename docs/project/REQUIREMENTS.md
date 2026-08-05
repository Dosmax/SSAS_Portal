# MVP Requirements

> **Purpose:** Define prioritized functional scope and explicit non-goals.  
> **Read when:** Planning, accepting, or reviewing a feature.  
> **Related:** [PRODUCT.md](PRODUCT.md), [MVP_ACCEPTANCE.md](MVP_ACCEPTANCE.md), [ROADMAP.md](ROADMAP.md)  
> **Do not auto-load:** Detailed implementation contracts unless the requirement is being implemented.


## P0 — required

- Authentication and administrator-managed model authorization.
- Connection/model catalog.
- Model Explorer with folders, tables, columns, hierarchies, levels, measures, search, descriptions, formats, and original icons.
- Pointer and keyboard insertion into Rows, Columns, Context Filters, and Measures.
- Reorder, move, replace, remove, hide/exclude where supported, and undo/redo.
- Member picker with lazy search, paging, include/exclude, single/multi-select, and selected-value persistence.
- Run/cancel/manual-run lifecycle with status, elapsed time, stale result, actionable error, and correlation ID.
- Virtualized hierarchical crosstab with sticky headers, formatted typed values, totals/subtotals, blank handling, and drill.
- Label/measure sorting, overall Top/Bottom N, visible-item limits, and row/column swap.
- Blank suppression and optional numeric-zero suppression.
- Save, open, rename, duplicate, delete personal analyses with optimistic concurrency.
- CSV and XLSX export.
- Authorized Query Details: generated DAX, timings, model, counts, fingerprint/correlation data.
- SSAS-authoritative RLS/OLS for metadata and data.
- Server-side query, result, cardinality, timeout, concurrency, and export limits.

## P1 — include unless P0 delivery is threatened

- Contextual Properties pane.
- Number/date format overrides.
- Favorites/recent semantic objects.
- Richer model information and diagnostics UX.

## P2 / post-MVP

- Chart and crosstab+chart modes.
- PDF/XML export.
- Shared/team analyses.
- Rich conditional formatting.
- Governed calculated-field library.
- Scheduled exports/subscriptions.
- SSAS Multidimensional/MDX adapter.

## Explicit non-goals

- Arbitrary standard-user DAX/MDX.
- SSAS model creation/editing, processing, role editing, relationships, partitions, or measure authoring.
- Writeback, planning, or data entry.
- Dashboard canvas or pixel-perfect report designer.
- Cross-model joins or file blending.
- Natural-language query generation.
- Offline/local cube download.
- Exact IBM menus, branding, proprietary icons, or legacy visual chrome.
