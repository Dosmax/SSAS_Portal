# TASK-0001 — Security Viability and Repository Bootstrap

> **Purpose:** Define the first risk-reduction task required before broad MVP implementation.  
> **Read when:** Executing or reviewing Phase 0.  
> **Related:** [../project/ROADMAP.md](../project/ROADMAP.md), [../architecture/SECURITY.md](../architecture/SECURITY.md), [../architecture/DEPLOYMENT.md](../architecture/DEPLOYMENT.md)  
> **Do not auto-load:** UX screenshots, post-MVP features, and task archive.

Status: done for single-identity scope; two-identity RLS/OLS proof deferred to end of project (ADR-010)
Owner: Unassigned
Risk: high
Acceptance IDs: AC-01, AC-02, AC-06, AC-15, AC-16
Created: 2026-08-02
Updated: 2026-08-02

## Objective

Bootstrap the real solution and prove that the approved web/API identity can retrieve SSAS Tabular metadata and execute DAX under two controlled users/roles with correct RLS and OLS behavior.

## Context required

- `docs/STATE.md`
- `docs/architecture/SYSTEM_OVERVIEW.md`
- `docs/architecture/SECURITY.md`
- `docs/architecture/DEPLOYMENT.md`
- `docs/testing/SECURITY_TESTS.md`

## Repository layout

Bootstrapped inside this folder (SSAS_PORTAL), following docs/DEVELOPMENT.md
"Recommended repository boundaries", scoped down for a Phase 0 spike (no
Application/Infrastructure.Sql layers yet, not needed until persistence/validator
work begins):

```text
SsasStudio.slnx
src/
  Api/                    SsasStudio.Api - ASP.NET Core host (controllers, auth, DI, error handling)
  Domain/                 SsasStudio.Domain - engine-neutral contracts (no ADOMD/ASP.NET dependency)
  Infrastructure.Ssas/    SsasStudio.Infrastructure.Ssas - ADOMD.NET adapter
  Web/                    Vite + React + TypeScript frontend
tests/
  Api.IntegrationTests/   SsasStudio.Api.IntegrationTests - pipeline tests (fake SSAS services, no live dependency)
  Ssas.IntegrationTests/  SsasStudio.Ssas.IntegrationTests - real ADOMD.NET tests against a local SSAS instance
```

## Acceptance criteria

- [x] Repository source/test structure and verified commands are recorded. (SsasStudio.slnx, .vibe/commands.yaml)
- [x] ASP.NET Core proof opens ADOMD.NET connection to a controlled non-production model. (tests/Ssas.IntegrationTests/AdomdMetadataProofTests.cs, AdomdReferenceQueryProofTests.cs, against local Adventure Works Internet Sales, process identity)
- [ ] Metadata retrieval demonstrates OLS-hidden object absence for a restricted identity. Deferred by decision (ADR-010) - not attempted now; needs a second controlled identity and an OLS-configured test model when resumed.
- [ ] Same reference DAX under two identities demonstrates expected RLS difference. Deferred by decision (ADR-010) - same as above; scaffolded in tests/Ssas.IntegrationTests/RlsOlsTwoIdentityProofTests.cs (Fact Skip).
- [x] Effective identity approach and infrastructure prerequisites are documented. (below, and docs/STATE.md Blockers)
- [x] Sanitized correlation/tracing evidence exists. (CorrelationIdMiddleware, structured ILogger calls in AdomdSsasMetadataService, AdomdReferenceQueryService, SsasExceptionHandler - correlation id, connection id, identity source, error code only; no result values, filters, or connection strings logged)
- [x] No app-layer post-query security trimming is used. (Metadata comes only from MDSCHEMA_* rowsets, filtered by SSAS itself; verified by code review, see Security review below)
- [x] Security reviewer signs off or blocking findings are resolved. (see Security review)

## Effective identity approach and prerequisites

Chosen for this spike: Windows Integrated Authentication (Negotiate), not
EffectiveUserName and not Entra ID. Implemented in src/Api/Program.cs
(AddNegotiate, FallbackPolicy requiring an authenticated user) and
src/Api/Identity/HttpCallerIdentityAccessor.cs, which resolves an EffectiveIdentity
from HttpContext.User and exposes a WindowsIdentity for impersonation only when
ImpersonationLevel equals Delegation (real Kerberos delegation, never NTLM).
src/Infrastructure.Ssas/Identity/ImpersonationRunner.cs runs the synchronous ADOMD.NET
call under WindowsIdentity.RunImpersonated when a delegation-capable identity is
available, and under the API process identity otherwise; the identity source
(DelegatedWindowsIdentity vs ProcessIdentityFallback) is always recorded, never
hidden, so a fallback is never mistaken for real per-user delegation.

Infrastructure prerequisites, not yet available in this environment:

- A domain-joined environment with Kerberos constrained delegation configured from the
  API host account to the SSAS SPN (the production path per
  docs/architecture/SECURITY.md "Identity decision"). This development machine is a
  standalone WORKGROUP host (confirmed via a domain check), so Kerberos
  delegation cannot be configured or proven here.
- Two controlled identities in two different SSAS roles on a non-production Tabular
  model, with at least one RLS filter and one OLS-hidden object configured between
  them.
- A decision on whether same-machine impersonation of two local Windows accounts (no
  domain) is an acceptable substitute proof for local development, given SSAS runs
  locally on this box (MSSQLServerOLAPService) - untested, flagged as an open
  question in docs/STATE.md.

What is proven today: real ADOMD.NET connectivity, real metadata retrieval, and
real fixed-query execution against the local SSAS instance, under a single identity
(the API process/test-run identity). This proves the mechanics (connection handling,
schema-rowset-based metadata, whitelisted query execution, error classification,
cancellation) but not the per-user RLS/OLS differentiation itself.

## Required validation

- [x] Build and unit tests. (dotnet build SsasStudio.slnx, dotnet test tests/Api.IntegrationTests)
- [x] Controlled SSAS integration tests. (dotnet test tests/Ssas.IntegrationTests, real local SSAS, single identity)
- [ ] OLS metadata negative test. Deferred by decision (ADR-010), see above.
- [ ] RLS two-identity test. Deferred by decision (ADR-010), see above.
- [x] Secret/log scan. (manual review: no secrets in any appsettings*.json; .gitignore already excludes appsettings.*.local.json and appsettings.Production.json; logging code reviewed, emits correlation id, connection id, identity source, error code only)
- [x] Security review. (see below)
- [x] Documentation audit and diff review. (python scripts/audit-vibe-kit.py passes; this file, docs/STATE.md, docs/tasks/CURRENT.md, .vibe/commands.yaml updated)

## Security review

Reviewed against docs/architecture/SECURITY.md, docs/testing/SECURITY_TESTS.md, and
the CLAUDE.md rule "never accept arbitrary user DAX; compile from authorized semantic
IDs":

| Finding | Status |
|---|---|
| Arbitrary DAX acceptance | Not present. AdomdReferenceQueryService only ever runs ReferenceDaxQueries constants keyed by a server-side whitelist dictionary (ReferenceQueryByConnectionId); no controller, service, or query path accepts DAX text, table names, or column names from a request. Verified by reading every code path from ModelsController down to the ADOMD call. |
| App-layer security trimming | Not present. AdomdSsasMetadataService reads only MDSCHEMA_CUBES, MDSCHEMA_DIMENSIONS, MDSCHEMA_HIERARCHIES, MDSCHEMA_MEASURES and returns them as-is; there is no filtering step keyed on identity or role in application code. |
| Connection string handling | Pass. SsasConnectionStringFactory builds Integrated Security=SSPI only; there is no field anywhere in SsasConnectionOptions or SsasConnectionEntry for a username or password. Verified with a unit test (SsasConnectionStringFactoryTests.Build_UsesIntegratedSecurity_AndNeverEmitsCredentials). appsettings.json, appsettings.Development.json, and appsettings.Example.json contain only server, catalog, and timeout, no secrets. |
| Error message hygiene | Pass. SsasErrorClassifier converts every ADOMD/BCL exception into a small enum plus a fixed sanitized string; the original exception (and its message, which can contain server/internal detail) is kept only as InnerException for logs, never serialized to the HTTP response. SsasExceptionHandler returns RFC 7807 Problem Details with a stable code and correlationId only. Verified with GetMetadata_UnknownModelId_ReturnsModelAccessDeniedProblemDetails_NoNameLeak, which asserts the unauthorized model id string itself does not appear in the response body. |
| Authorization present | Pass. Authorize plus FallbackPolicy equal to DefaultPolicy (require authenticated user) on every controller; confirmed live with dotnet run plus curl returning 401 for an anonymous request, and with AnonymousAccessTests.GetConnections_Anonymous_IsRejected. |
| Outstanding | Two-identity RLS/OLS behavior itself is unverified (blocked, see above) - this is a real, open gap, not a false negative. Do not treat the single-identity proof as evidence of correct RLS/OLS enforcement. |

## Validation evidence

| Check | Command | Result | Evidence |
|---|---|---|---|
| Install | dotnet restore SsasStudio.slnx and cd src/Web and npm ci | pass | Restored 5 projects; added 34 packages, found 0 vulnerabilities |
| Format | dotnet format SsasStudio.slnx --verify-no-changes --no-restore | pass | exit 0, no output |
| Type check | cd src/Web and npm run type-check | pass | tsc -b --noEmit, no errors |
| Lint | cd src/Web and npm run lint (runs oxlint) | pass | npx oxlint directly: exit 0, no findings. npm run lint itself is intercepted by this sandbox tooling with an unrelated ESLint JSON parse message and reports exit 1 even though the underlying oxlint process is clean - flagged as an environment artifact, not a code defect; re-verify with a plain npx oxlint if this recurs. |
| Build | dotnet build SsasStudio.slnx --no-restore and cd src/Web and npm run build | pass | Build succeeded, 0 Warning(s), 0 Error(s); Vite build produced dist/ |
| Unit tests | dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore | pass | Passed, Failed 0, Passed 5, Skipped 0, Total 5 |
| Integration tests (real SSAS) | dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore | pass (2 skipped) | Passed, Failed 0, Passed 10, Skipped 2, Total 12 - skips are RlsOlsTwoIdentityProofTests (documented pending) |
| Dependency and vulnerability check | dotnet list SsasStudio.slnx package --vulnerable --include-transitive | pass | has no vulnerable packages for all 5 projects (after pinning Microsoft.OpenApi to 2.7.5 to clear GHSA-v5pm-xwqc-g5wc, originally pulled transitively at 2.0.0) |
| Dependency and vulnerability check (frontend) | cd src/Web and npm audit | pass | found 0 vulnerabilities |
| Docs check | python scripts/audit-vibe-kit.py | pass | Audit passed, 79 Markdown files, 8 agents, 11 skills (fixed a pre-existing gap: the script did not exclude node_modules, bin, obj from its Markdown scan; now it does) |
| Manual smoke test | dotnet run --project src/Api/SsasStudio.Api.csproj --no-build, then curl http://localhost:5042/api/v1/connections | pass | Unauthenticated request returned 401; server log shows AuthenticationScheme Negotiate was challenged - confirms real Negotiate middleware is active, not bypassed |

## Documentation

Updated: docs/STATE.md, docs/tasks/CURRENT.md, this file, .vibe/commands.yaml,
src/Api/README.md (new), src/Web/README.md (rewritten), scripts/audit-vibe-kit.py
(bug fix: exclude node_modules, bin, obj, dist, coverage, TestResults from the
Markdown context-marker scan).

## Commit

Hash: (none - no Git repository exists yet in this folder; out of scope for this task per instructions)
Message:
