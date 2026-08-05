---
paths:
  - "src/**/*.cs"
  - "api/**/*.cs"
  - "backend/**/*.cs"
  - "tests/**/*.cs"
---
# Backend Rules

> **Purpose:** Apply backend, API, DAX, SSAS, and persistence constraints when C# files are opened.  
> **Read when:** ASP.NET Core, ADOMD.NET, query compilation, persistence, or export work.  
> **Related:** [../../docs/architecture/BACKEND.md](../../docs/architecture/BACKEND.md), [../../docs/architecture/DAX_COMPILER.md](../../docs/architecture/DAX_COMPILER.md), [../../docs/architecture/SECURITY.md](../../docs/architecture/SECURITY.md)  
> **Do not auto-load:** Frontend UX detail, source screenshots, or archived tasks.


- Accept structured semantic IDs and typed values, never arbitrary user query text.
- Resolve and authorize every identifier against metadata before compilation.
- Propagate `CancellationToken` through every async boundary.
- Use short-lived ADOMD connections; never share a reader/connection across concurrent requests.
- Return RFC 7807 Problem Details with stable application codes.
- Keep metadata and data access under the same effective identity.
- Log fingerprints and timings, not raw sensitive filters or result values.
- Add deterministic compiler tests and integration tests for security-sensitive behavior.
