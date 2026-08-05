# System Overview

> **Purpose:** Define logical boundaries, dependency direction, and the MVP topology.  
> **Read when:** Cross-layer changes, new components, or architecture review.  
> **Related:** [COMPONENTS.md](COMPONENTS.md), [DATA_FLOW.md](DATA_FLOW.md), [SECURITY.md](SECURITY.md)  
> **Do not auto-load:** Detailed UI interactions, task history, and source reference.

## Context

The application is a governed web client over existing SSAS Tabular models. It owns user experience, semantic analysis state, query orchestration, persistence, and diagnostics. SSAS owns model logic, relationships, formats, measures, RLS, and OLS.

```mermaid
flowchart LR
    U[Browser user] --> W[React workspace]
    W --> A[ASP.NET Core API]
    A --> C[Application services]
    C --> M[Metadata service]
    C --> Q[Query orchestration]
    C --> P[Persistence]
    M --> S[SSAS Tabular via ADOMD.NET]
    Q --> V[Validator]
    V --> D[DAX compiler]
    D --> X[SSAS executor]
    X --> T[Result transformer]
    P --> DB[(SQL Server)]
    C --> CA[(Cache)]
    C --> O[OpenTelemetry]
```

## Dependency direction

- `Domain` contains engine-neutral analysis concepts and no React/ADOMD/SQL dependency.
- `Application` orchestrates use cases using interfaces.
- `Infrastructure.Ssas` implements metadata/query adapter for Tabular/DAX.
- `Infrastructure.Sql` implements persistence/audit/export storage.
- `Api` owns transport, authentication, authorization policies, Problem Details, and composition.
- `Web` consumes versioned HTTP contracts and never depends on SSAS client libraries.

## Engine adapter boundary

```csharp
public interface IAnalysisEngineAdapter
{
    Task<ModelMetadata> GetMetadataAsync(EngineContext context, CancellationToken ct);
    Task<MemberPage> GetMembersAsync(MemberRequest request, EngineContext context, CancellationToken ct);
    Task<QueryPlan> CompileAsync(AnalysisDefinition analysis, EngineContext context, CancellationToken ct);
    Task<QueryResult> ExecuteAsync(QueryPlan plan, EngineContext context, CancellationToken ct);
}
```

The MVP implementation is `ssas-tabular-dax`. A future MDX adapter may differ internally but must return the same semantic metadata/state/result contracts where capabilities overlap.

## Non-negotiable boundaries

- Browser input is structured semantic state, never arbitrary DAX.
- Metadata and data requests use the same effective identity.
- Security trimming is not performed after query execution.
- Saved analyses contain semantic state only.
- Totals/subtotals are produced by SSAS.
- Query/result/export limits are server-enforced.
