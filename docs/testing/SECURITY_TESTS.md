# Security Test Requirements

> **Purpose:** Define mandatory positive and negative tests for SSAS identity, metadata, DAX safety, caches, ownership, diagnostics, and exports.  
> **Read when:** High-risk work or security acceptance.  
> **Related:** [../architecture/SECURITY.md](../architecture/SECURITY.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md), [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md)  
> **Do not auto-load:** Low-risk visual changes.

## Identity and authorization

- User A can see an allowed model; User B cannot.
- Unauthorized direct model-ID access returns `MODEL_ACCESS_DENIED`.
- Saved analysis ownership is enforced on list/read/update/delete/duplicate.
- Diagnostics role gates generated DAX and technical metadata.

## RLS and OLS

- Two controlled identities return different data exactly as SSAS roles define.
- OLS-hidden table/column/measure is absent from metadata.
- OLS-hidden hierarchy/level is absent from metadata (TASK-0017).
- Hidden object ID submitted directly is rejected without revealing its name, including a hidden hierarchy's level even when the hierarchy itself is visible (TASK-0017), and a level under a hidden table (TASK-0017).
- Metadata and data use the same effective identity.
- No post-query app-layer filtering is used as security evidence.

## DAX injection and validation

- Unknown and cross-model IDs.
- Strings containing quotes, delimiters, Unicode, line breaks, and DAX-like text.
- Type-incompatible dates/numbers/booleans.
- Duplicate invalid fields and hierarchy conflicts.
- Excess fields/measures/members/cells/rows.
- Arbitrary expression/query fields are not accepted.

## Cache isolation

- Privileged metadata is not returned to restricted identity after cache warm-up.
- RLS result cache is not reused across users/security contexts.
- Member pages and selected values are isolated.
- Locale/model version/metadata version changes invalidate or separate entries.

## Exports and files

- Another user cannot access an export job or download URL.
- Expired/cancelled/deleted exports fail safely.
- Export content matches current authorization, not stale ownership.
- File names/content disposition do not permit path or header injection.

## Secrets and telemetry

- Logs/audits contain no connection strings, secrets, result values, or raw sensitive filters.
- Problem Details and diagnostics do not disclose hidden names or stack traces.
- Correlation IDs are non-secret and sufficient for support lookup.

## Availability controls

Timeout, cancellation, cardinality estimation, hard row/cell caps, concurrency limits, bounded export queue, and safe behavior during SSAS/cache/database failure.
