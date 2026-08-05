# Technology Stack

> **Purpose:** Define approved technology direction and package-selection constraints without inventing exact versions.  
> **Read when:** Adding dependencies, bootstrapping the solution, or changing infrastructure.  
> **Related:** [../architecture/SYSTEM_OVERVIEW.md](../architecture/SYSTEM_OVERVIEW.md), [../architecture/FRONTEND.md](../architecture/FRONTEND.md), [../architecture/BACKEND.md](../architecture/BACKEND.md)  
> **Do not auto-load:** Feature requirements and historical rationale.


## Planned stack

| Area | Choice | Purpose |
|---|---|---|
| Frontend | React + TypeScript | Desktop-first analytical workspace |
| UI system | Fluent UI or organization design system | Accessible controls and enterprise consistency |
| Drag/drop | dnd-kit | Pointer interactions with explicit keyboard alternatives |
| Server state | TanStack Query | Metadata/query/save/export request lifecycle |
| Client state | Zustand or Redux Toolkit | Canonical workspace commands, undo/redo, panes |
| Crosstab | Custom virtualized renderer | Two hierarchical axes, merged headers, totals, sparse cells |
| Backend | ASP.NET Core Web API | Authentication, validation, orchestration, persistence |
| SSAS client | ADOMD.NET | Metadata and DAX execution |
| Persistence | SQL Server | Saved analyses, preferences, audit, export jobs |
| Cache | In-process initially; Redis for multi-node | Security-context-bound metadata/member/result cache |
| Telemetry | OpenTelemetry + approved collector | End-to-end traces, metrics, sanitized logs |
| Hosting | Windows Server + IIS for MVP | On-prem SSAS and enterprise authentication compatibility |

## Selection rules

- Exact framework/package versions come from verified manifests after bootstrap.
- Prefer maintained, accessible, testable libraries with clear licenses.
- Do not adopt a generic grid if it cannot model hierarchical row/column axes.
- Do not add a DAX parser/editor dependency for standard-user arbitrary queries.
- New dependencies require purpose, alternatives, security/license review, lock-file update, and tests.
- Keep the domain and API contracts independent of React, ADOMD.NET, and future MDX implementation details.
