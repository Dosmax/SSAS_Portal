# Component Responsibilities

> **Purpose:** Assign behavior to components and prevent duplicated ownership.  
> **Read when:** Locating code ownership or adding a component/service.  
> **Related:** [SYSTEM_OVERVIEW.md](SYSTEM_OVERVIEW.md), [FRONTEND.md](FRONTEND.md), [BACKEND.md](BACKEND.md)  
> **Do not auto-load:** Detailed endpoint payloads and visual reference.

## Frontend

| Component | Responsibility | Must not own |
|---|---|---|
| App shell | Identity/model/title/menu/panes/status layout | Analytical semantics |
| Model Explorer | Browse/search authorized metadata and initiate insertion | Member enumeration or OLS filtering |
| Axis shelves | Ordered Rows/Columns/Filters/Measures chips and commands | DAX generation |
| Member picker | Lazy search/page/select/include/exclude | Loading an entire high-cardinality column |
| Crosstab renderer | Hierarchical headers, totals, cells, selection, virtualization | Recomputing measure totals |
| Properties pane | Contextual semantic/format settings | Editing the SSAS model |
| Workspace command store | Canonical analysis state, undo/redo, state revision | Query results or remote cache |
| Query client | Submit/cancel, stale-response rejection, result/error state | Compiling DAX |
| Saved analysis client | Save/open/rename/duplicate/delete with ETag | Silent object substitution |

## Backend

| Service | Responsibility | Must not own |
|---|---|---|
| Connection catalog | Approved model profiles, groups, limits, capabilities | Inline passwords |
| Metadata service | Authorized model metadata and security-scoped cache | Broad admin metadata reuse |
| Member service | Typed key/caption pages and selected-value hydration | Unbounded scans |
| Analysis validator | Object/type/model/hierarchy/value/limit validation | Execution |
| DAX compiler | Deterministic server-owned query plan | Authorization decisions independent of metadata |
| SSAS executor | Effective identity, timeout, cancellation, ADOMD lifecycle | Query semantics |
| Result transformer | Typed flat rows → axes/cells/totals/warnings | Re-evaluating measures |
| Saved analysis service | Ownership, schema migration, ETag, CRUD | Storing generated DAX/results |
| Export service | Authorized CSV/XLSX generation and jobs | URL-only authorization |
| Audit/telemetry | Sanitized trace and event evidence | Result values/secrets |

## Cross-cutting ownership

- Stable application error codes: Application/API.
- Localization/culture: explicit request/user preference, applied consistently to query/result/export.
- Capabilities: adapter/model profile, surfaced through API.
- Limits: model profile plus application policy; frontend only provides early warnings.
