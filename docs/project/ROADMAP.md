# Delivery Roadmap

> **Purpose:** Sequence the MVP into risk-first phases, epics, and exit gates.  
> **Read when:** Selecting or sequencing work and release planning.  
> **Related:** [REQUIREMENTS.md](REQUIREMENTS.md), [MVP_ACCEPTANCE.md](MVP_ACCEPTANCE.md), [../tasks/BACKLOG.md](../tasks/BACKLOG.md)  
> **Do not auto-load:** Detailed implementation files or historical completion.


## Phases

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
