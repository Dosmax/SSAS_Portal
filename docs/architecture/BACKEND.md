# Backend Architecture

> **Purpose:** Define ASP.NET Core services, orchestration, ADOMD resource handling, persistence, limits, and exports.  
> **Read when:** Backend implementation or review.  
> **Related:** [DAX_COMPILER.md](DAX_COMPILER.md), [API_CONTRACTS.md](API_CONTRACTS.md), [SECURITY.md](SECURITY.md)  
> **Do not auto-load:** Detailed UI interactions and screenshot references.

## Core services

- `IConnectionCatalog`
- `IEffectiveIdentityResolver`
- `IModelMetadataService`
- `IMemberLookupService`
- `IAnalysisValidator`
- `IDaxCompiler`
- `ISsasQueryExecutor`
- `IQueryResultTransformer`
- `ISavedAnalysisService`
- `IExportService`
- `IQueryAuditWriter`

## Query orchestration

```csharp
var metadata = await metadataService.GetAsync(user, request.Analysis.ModelId, ct);
var validated = validator.Validate(request.Analysis, metadata, limits);
var plan = daxCompiler.Compile(validated, metadata, limits);

using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
timeout.CancelAfter(limits.QueryTimeout);

await using var result = await executor.ExecuteAsync(user, plan, timeout.Token);
var response = await transformer.TransformAsync(plan, result, limits, timeout.Token);
auditWriter.Enqueue(QueryAudit.Sanitized(user, request, plan, response));

return response with { StateRevision = request.StateRevision };
```

## ADOMD handling

- Open a short-lived connection per operation or a carefully proven abstraction.
- Do not share a connection across concurrent readers.
- Set catalog/model and application name explicitly.
- Apply the approved effective-identity pattern.
- Dispose reader before connection.
- Classify authentication, authorization, connection, timeout, memory, syntax, model-change, and cancellation failures.
- Do not blindly retry analytical queries.

## Persistence

`ConnectionProfile`, `SavedAnalysis`, optional `AnalysisShare`, `UserPreference`, `QueryAudit`, and `ExportJob`. No inline passwords; no result values in audit; saved definition is semantic JSON.

## Initial defaults

60-second query timeout, 50,000 source rows, 100,000 rendered cells, 50 default/250 max visible axis items, 10 measures, 6 fields per axis, 5 sort keys, 1,000 Top/Bottom count, 2 concurrent interactive queries per user, 15-minute metadata cache. All are configuration, not hard-coded UI assumptions.
