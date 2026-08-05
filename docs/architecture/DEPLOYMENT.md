# Deployment Architecture

> **Purpose:** Define the recommended MVP topology, configuration ownership, health checks, and deployment gates.  
> **Read when:** Deployment, infrastructure, authentication, configuration, or operations changes.  
> **Related:** [SECURITY.md](SECURITY.md), [../operations/RUNBOOK.md](../operations/RUNBOOK.md), [../operations/OBSERVABILITY.md](../operations/OBSERVABILITY.md)  
> **Do not auto-load:** Feature-level UI and task history.

## Recommended MVP topology

- React static assets and ASP.NET Core API on Windows Server behind IIS.
- Low-latency trusted path to on-prem SSAS Tabular.
- SQL Server for application persistence.
- In-process cache for one node; Redis only when multi-node requires it.
- Entra ID with approved domain mapping or Windows Integrated Authentication.
- Enterprise secret store.
- Approved centralized telemetry collector.

This recommendation remains proposed until Phase 0 proves the effective-identity flow.

## Configuration

Connection profiles contain IDs, display names, server/catalog references, authentication mode, allowed groups, limits, cache durations, and export capabilities. Passwords/keys are secret references, not inline configuration.

## Health

- Liveness: process only; no expensive SSAS query.
- Readiness: API configuration, application database/cache, and lightweight SSAS connectivity appropriate to policy.
- Dependency status is sanitized and access-controlled.

## CI/CD gates

Restore/install → lint/format/type → unit → integration/security where environment exists → build → package → vulnerability/dependency check → deployment to non-production → smoke/rollback evidence.

## Production controls

No automated production migration or identity change from agent workflows. Use reviewed deployment plans, backups/rollback, bounded configuration changes, and explicit owners.
