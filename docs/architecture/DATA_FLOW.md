# Data Flows

> **Purpose:** Describe authoritative end-to-end metadata, query, persistence, and export flows.  
> **Read when:** Changing orchestration, identity, caching, or response behavior.  
> **Related:** [SYSTEM_OVERVIEW.md](SYSTEM_OVERVIEW.md), [API_CONTRACTS.md](API_CONTRACTS.md), [SECURITY.md](SECURITY.md)  
> **Do not auto-load:** Component styling and unrelated task history.

## 1. Metadata

1. Browser requests authorized connection/model list.
2. API applies application group policy.
3. Metadata service builds an effective security context.
4. ADOMD.NET reads schema rowsets/DMVs under that identity.
5. OLS-hidden objects never enter the DTO/cache.
6. Response returns stable semantic IDs, captions, types, folders, descriptions, formats, hierarchy relationships, and capabilities.

Cache key includes connection, model, metadata version, locale, and effective security context.

## 2. Member browsing

1. Browser sends authorized semantic field ID, search text, selected keys, paging, sort, and optional parent context.
2. API resolves the field from security-scoped metadata.
3. Member service issues a bounded query.
4. Response returns typed key/caption pairs, selected items even if outside the page, and `hasMore`.
5. Cache includes field, context, search, paging, locale, model version, and security context.

## 3. Query

```mermaid
sequenceDiagram
    participant UI as React
    participant API
    participant VAL as Validator
    participant CMP as DAX Compiler
    participant SSAS
    participant TR as Transformer

    UI->>API: AnalysisDefinition + stateRevision
    API->>VAL: state + authorized metadata + limits
    VAL->>CMP: normalized analysis
    CMP->>SSAS: deterministic DAX under effective identity
    SSAS-->>TR: typed forward-only rows
    TR-->>API: axes + cells + totals + warnings
    API-->>UI: result + stateRevision + correlationId
```

The UI keeps the previous successful result while the new request runs. It accepts a response only if its `stateRevision` matches the submitted revision.

## 4. Save/open

- Save persists `DefinitionJson`, schema version, metadata version, owner, timestamps, and ETag.
- Open re-authorizes model access and resolves stable object IDs.
- Removed/hidden objects produce a recoverable `MODEL_OBJECT_CHANGED`; no silent substitution.
- Stale update returns 409 conflict with current metadata.

## 5. Export

- Request references an exact authorized analysis snapshot/query fingerprint.
- Service re-executes or reuses only a short-lived result bound to the same user/security context.
- CSV/XLSX includes visible hierarchy, filters metadata, measures, totals, and formats.
- Large exports use bounded background jobs, cancellation, expiry, and authorized download.
