# Development Conventions

> **Purpose:** Define code ownership, implementation style, compatibility, and project invariants.  
> **Read when:** Any code implementation or refactor.  
> **Related:** [architecture/COMPONENTS.md](architecture/COMPONENTS.md), [architecture/FRONTEND.md](architecture/FRONTEND.md), [architecture/BACKEND.md](architecture/BACKEND.md)  
> **Do not auto-load:** Historical decisions, deployment detail, and source reference.


## General

- Prefer a small vertical slice over a broad horizontal framework.
- Inspect existing patterns before introducing abstractions.
- Keep changes within task scope; unrelated cleanup becomes a separate task.
- Avoid whole-file rewrites when a targeted edit is sufficient.
- Public contracts, stored definitions, and API payloads require compatibility analysis.
- Add tests in the same change as behavior.
- Every asynchronous operation supports cancellation where the framework allows it.
- Use structured logging and stable error codes; never log result values or sensitive filter contents.

## Recommended repository boundaries

```text
src/
  Web/                  # React + TypeScript
  Api/                  # ASP.NET Core host
  Application/          # Use cases, orchestration, validation
  Domain/               # Analysis state and engine-neutral contracts
  Infrastructure.Ssas/  # ADOMD.NET metadata/query adapter
  Infrastructure.Sql/   # Persistence
tests/
  Domain.Tests/
  Application.Tests/
  Api.IntegrationTests/
  Ssas.IntegrationTests/
  Web.Tests/
  E2E/
```

Use the existing repository layout if one already exists; do not reorganize only to match this example.

## React / TypeScript

- Enable strict TypeScript.
- Separate `analysisDefinition`, `queryResult`, and transient UI state.
- Use feature folders and typed API clients.
- User gestures that change analysis state should be commands suitable for undo/redo.
- Keep previous successful data visible during refresh and failure.
- Ignore stale query responses using `stateRevision`.
- Provide keyboard alternatives for drag/drop and grid actions.
- Use a dedicated hierarchical crosstab renderer rather than forcing the design into a flat editable grid.

## ASP.NET Core / C#

- Use dependency inversion around `IAnalysisEngineAdapter`.
- Keep validation, compilation, execution, and transformation separate.
- Propagate `CancellationToken` end-to-end.
- Use RFC 7807 Problem Details and stable application codes.
- Treat ADOMD connection/readers as short-lived operation resources.
- Avoid retries for expensive analytical queries; retries are only for proven transient connection-level cases.
- Persist semantic analysis definitions; do not persist generated DAX or query results as the saved analysis.

## DAX and metadata

- Resolve all identifiers from authorized metadata.
- Use one quoting utility and one typed literal serializer.
- Generate deterministic query plans and technical aliases.
- Request total flags from SSAS.
- Enforce model, row, cell, field, measure, timeout, and concurrency limits server-side.

## Definition of done for code

Task acceptance met; targeted tests added; mandatory commands passed or explicitly blocked; diff reviewed; affected docs updated; no unrelated changes or secrets.
