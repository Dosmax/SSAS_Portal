# Operational Runbook

> **Purpose:** Provide concise diagnosis and recovery paths for common production/pilot failures.  
> **Read when:** Operations readiness, incident response, or support diagnosis.  
> **Related:** [OBSERVABILITY.md](OBSERVABILITY.md), [../architecture/DEPLOYMENT.md](../architecture/DEPLOYMENT.md), [../architecture/SECURITY.md](../architecture/SECURITY.md)  
> **Do not auto-load:** Routine implementation and historical source.

## First response

1. Obtain correlation ID, user-visible code, time, model, and action.
2. Confirm service health and deployment version.
3. Search trace by correlation ID.
4. Identify failing stage: authorization, metadata, compile, connection, SSAS, transform, persistence, export, or browser.
5. Avoid asking users to send sensitive result/filter screenshots unless approved.

## Common categories

| Code/symptom | Check | Safe action |
|---|---|---|
| `MODEL_ACCESS_DENIED` | App group mapping and model profile | Correct policy; do not expose hidden metadata |
| `MODEL_OBJECT_CHANGED` | Metadata version and stable IDs | Guide user to repair affected shelf/filter |
| `QUERY_TOO_LARGE` | Estimate, fields, visible limits | Add filter/reduce axes; inspect limit config |
| `QUERY_TIMEOUT` | Stage timing, SSAS activity, cardinality | Narrow query; investigate model/performance |
| `SSAS_UNAVAILABLE` | Network, identity, service, client library | Restore dependency; no blind expensive retries |
| Stale result persists | Client revision/request cancellation | Inspect query lifecycle and API response revision |
| Wrong security result | Effective identity and cache key | Treat as security incident; disable unsafe cache path |
| Export unavailable | Queue, storage, expiry, ownership | Retry job only after authorization/root cause |

## Security incident trigger

Any cross-user result, hidden metadata exposure, secret in logs, unauthorized export, or identity mismatch is escalated immediately. Preserve evidence, stop affected cache/export capability if safe, and follow organizational incident policy.

## Deployment/rollback

Use reviewed deployment plan, backup/migration evidence, smoke tests, and documented rollback. Agents never execute production rollback or irreversible migration automatically.
