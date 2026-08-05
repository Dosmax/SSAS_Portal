# Product Security Architecture

> **Purpose:** Define authentication, authorization, SSAS security fidelity, cache isolation, query safety, secrets, exports, and auditing.  
> **Read when:** Identity, metadata, DAX, cache, persistence, export, diagnostics, or deployment changes.  
> **Related:** [DATA_FLOW.md](DATA_FLOW.md), [DAX_COMPILER.md](DAX_COMPILER.md), [../testing/SECURITY_TESTS.md](../testing/SECURITY_TESTS.md)  
> **Do not auto-load:** Pure UI presentation and historical records.

## Primary rule

Every metadata and data request executes with the same effective identity/security context. SSAS remains authoritative for RLS and OLS.

## Identity decision

Phase 0 must prove one approved approach for the environment: Windows Integrated/Kerberos delegation or Entra-authenticated application with an approved effective-user mapping. Do not finalize by assumption.

## Application authorization

- Application groups control access to the app and connection catalog.
- Roles: Viewer, Author, Model Administrator, Support Diagnostics. **Note (TASK-0016): This role-based access control (RBAC) model is documented but currently NOT implemented in the codebase.** Every authenticated Windows identity is treated identically (per-user query/export concurrency and row/cell limits apply, but no role-based permissions exist). Currently safe by omission (no endpoint exposes role-guarded data such as generated DAX or diagnostics metadata). Before exposing any role-guarded data or endpoints, RBAC enforcement must be implemented or the design must be formally revised. See `docs/STATE.md` "Blockers / decisions still needed" and `docs/tasks/TASK-0016-security-resilience-hardening.md` for scope decision notes.
- Model catalog restricts which profiles are visible.
- SSAS makes the final metadata/data decision.
- Saved-analysis ownership/sharing is app-level; execution always re-checks current model access.
- Export permission equals query permission under the same identity.

## Query safety

- API accepts semantic IDs and typed values.
- Resolve identifiers from authorized metadata.
- Quote identifiers and serialize literals centrally.
- No arbitrary query endpoint for normal users.
- Admin diagnostics, if added, has separate permission, audit, and network controls.

## Cache isolation

| Cache | Required key |
|---|---|
| Metadata | connection + model + metadata version + locale + effective security context |
| Member | metadata key + field + parent/filter/search/sort/page |
| Query | normalized analysis + model version + culture/format + user/security key |
| Export | user + exact fingerprint/result binding + format |

Never share privileged metadata or RLS results through broad global caches.

## Secrets and telemetry

Secrets live in an enterprise store and are never returned/logged. Telemetry uses user ID according to policy or a stable hash; logs contain model ID, fingerprint, counts, timings, status, and safe error code—not result values or raw sensitive filters.

## Exports/downloads

Authorize by authenticated user/job ownership and short-lived server-side reference. A URL alone is never authority.
