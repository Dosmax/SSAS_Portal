---
name: ssas-tabular-dax
description: Design or implement secure SSAS Tabular metadata, DAX compilation, execution, transformation, totals, filters, and security behavior.
paths:
  - "**/*.cs"
allowed-tools: Read Grep Glob Edit Write Bash
---
# SSAS Tabular and DAX

> **Purpose:** Preserve semantic correctness and security for Tabular metadata and query execution.  
> **Read when:** DAX compiler, metadata, members, SSAS connection, transformation, totals, filter, sort, drill, or query-limit changes.  
> **Related:** [../../../docs/architecture/DAX_COMPILER.md](../../../docs/architecture/DAX_COMPILER.md), [../../../docs/architecture/BACKEND.md](../../../docs/architecture/BACKEND.md), [../../../docs/architecture/SECURITY.md](../../../docs/architecture/SECURITY.md)  
> **Do not auto-load:** Frontend styling, historical documents, and MDX implementation.


## Inputs

Structured `AnalysisDefinition`, authorized metadata snapshot, limits, effective identity, and expected result shape.

## Context minimum

DAX compiler contract, backend execution contract, security contract, nearest code/tests, and relevant acceptance criteria.

## Steps

1. Validate model/object IDs, object types, hierarchy relationships, duplicate rules, typed values, and limits.
2. Resolve identifiers only from authorized metadata and quote them centrally.
3. Serialize literals by type; no string-built expressions from user text.
4. Produce deterministic DAX and stable technical aliases.
5. Request subtotal/grand-total flags from SSAS; never derive non-additive totals client-side.
6. Apply filters, sorting, Top/Bottom, drill, and suppression with explicit documented semantics.
7. Execute with timeout/cancellation and short-lived ADOMD resources.
8. Transform typed flat rows into compact axis dictionaries and cell intersections.
9. Log sanitized fingerprint/timings, not raw sensitive values.
10. Add golden and integration tests, including RLS/OLS/cache isolation.

## Done when

Compiler output is deterministic, validated, secure, test-covered, and matches reference model results.

## Forbidden

Arbitrary DAX endpoint, app-layer RLS/OLS trimming, shared cross-user security cache, connection/reader reuse across concurrent requests, or automatic retries of expensive queries.

## Output

Validated semantics, generated plan changes, tests, security impact, performance/limit impact, and remaining model-specific assumptions.

## May update

Backend/compiler/adapter code and tests; architecture docs only when delegated.
