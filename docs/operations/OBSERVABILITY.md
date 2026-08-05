# Observability

> **Purpose:** Define trace spans, sanitized attributes, metrics, logs, and Query Details visibility.  
> **Read when:** Telemetry, errors, performance, diagnostics, or support workflow changes.  
> **Related:** [../architecture/API_CONTRACTS.md](../architecture/API_CONTRACTS.md), [../architecture/SECURITY.md](../architecture/SECURITY.md), [RUNBOOK.md](RUNBOOK.md)  
> **Do not auto-load:** Visual feature work with no operational impact.

## Distributed trace

One trace begins at the browser action and includes:

1. API receive/auth.
2. Application authorization and model catalog.
3. Metadata lookup/cache.
4. Analysis validation.
5. DAX compilation.
6. SSAS connection/open.
7. SSAS execution.
8. Result transformation.
9. Serialization/network.
10. Browser render completion where client telemetry is approved.

## Safe attributes

Correlation ID, model ID, analysis ID where permitted, query fingerprint, adapter, status, counts, configured limits, cache status, durations, error code, and deployment version.

Do not record connection secrets, generated DAX for ordinary telemetry, raw filters, member values, or result cells. Generated DAX is restricted diagnostics data.

## Metrics

- Query count/success/failure/cancel/timeout.
- p50/p95/p99 duration by stage/model.
- Result rows/cells and limit rejections.
- Metadata/member/query cache hit ratio by safe dimension.
- Active/concurrent queries and export queue.
- Save conflicts and model-object-changed errors.
- Browser time-to-first-result and render duration.
- Accessibility/client error signals according to privacy policy.

## Query Details visibility

- Authors: elapsed time, result counts, warnings, model, correlation ID.
- Support Diagnostics: generated DAX, compiler plan, cache status, safe server timing.
- Never show hidden metadata or another user's filter values.
- Support download is sanitized JSON.
