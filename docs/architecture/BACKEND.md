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

120-second query timeout, 300,000 source rows, 500,000 rendered cells, 100,000 max visible axis items, 10 measures, 6 fields per axis, 5 sort keys, 1,000 Top/Bottom count, 2 concurrent interactive queries per user, 15-minute metadata cache. All are configuration, not hard-coded UI assumptions.

The axis/cell/source-row trio was raised from its original 250/100,000/50,000 after measuring the real cost per row end to end against the local model (see `STATE.md`): the payload is linear at roughly **186 bytes per row**, so 100,000 rows is about 19 MB and ~1.1 s round trip on localhost, while 500,000 rows would be ~93 MB and is deliberately out of reach for an interactive request. `MaxRenderedCells` (500,000) is the real payload governor once the axis cap is high — it is what stops a 100,000-row axis from being multiplied by ten measures into an unservable response — so raise the two together or not at all.

`DefaultVisibleAxisItems` is declared here and in `appsettings.json` but read nowhere in the code; only `MaxVisibleAxisItems` is enforced. Exports share this same `QueryLimits` instance and the same transformer, so an export is bounded identically to an on-screen query — there is currently no separate, larger bulk-extraction budget.
