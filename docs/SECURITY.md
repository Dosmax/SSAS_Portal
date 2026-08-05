# Secure Development and Agent Operations

> **Purpose:** Define operational safety rules for agents and developers, distinct from product security architecture.  
> **Read when:** High-risk tasks, command execution, secrets, migrations, dependencies, or production operations.  
> **Related:** [architecture/SECURITY.md](architecture/SECURITY.md), [testing/SECURITY_TESTS.md](testing/SECURITY_TESTS.md), [../.vibe/risk-policy.yaml](../.vibe/risk-policy.yaml)  
> **Do not auto-load:** Unrelated UX detail and historical records.


## Operational rules

- Do not execute destructive commands without explicit approval.
- Do not remove unknown files or overwrite user changes.
- Do not access, print, summarize, or commit secrets.
- Do not modify production infrastructure, identity configuration, or irreversible migrations automatically.
- Use dry-run/plan modes where available.
- Do not lower security, timeout, query, export, or cache-isolation controls merely to pass tests.
- Dependency changes require manifest/lock review and vulnerability checks.
- Commands absent from `.vibe/commands.yaml` are pending, not guessed.

## Project-specific non-negotiables

- Standard users cannot send arbitrary DAX or MDX.
- API inputs are structured semantic IDs and typed values.
- Metadata and data access use the same effective identity.
- SSAS enforces RLS/OLS; the web layer does not emulate it by filtering.
- Security-sensitive caches include effective security context and model/metadata version.
- Logs/audits do not contain result values, connection secrets, or raw sensitive filters.
- Export access is bound to the requesting user and exact authorized analysis/result.
- Hidden OLS objects are absent, not disabled or named in errors.

## Approval gates

Identity-strategy changes, arbitrary query capability, production deployment, irreversible migration, reduced limits, secret access, and destructive/history-changing Git require explicit approval.
