# Current Project State

> **Purpose:** Describe only the current verified state, active phase, blockers, and immediate next action.
> **Read when:** Every task.
> **Related:** [project/ROADMAP.md](project/ROADMAP.md), [tasks/CURRENT.md](tasks/CURRENT.md), [CHANGELOG.md](CHANGELOG.md), [../.vibe/commands.yaml](../.vibe/commands.yaml)
> **Do not auto-load:** Past changes, detailed rationale, completed tasks, and reference specification.

## Phase

**Phases 0–5 delivered, plus the TASK-0016 hardening pass.** The roadmap gates
"Technical alpha", "Feature complete", and "Pilot ready" are closed. "Security viability"
is deliberately still open (see Blockers: the two-identity RLS/OLS proof is deferred by
ADR-010, not failed). "Production ready" is open.

The full path works end to end against a real SSAS server: browse metadata, build on the
shelves, run a server-compiled query, read the crosstab, filter, drill, sort, save, export.

## Current target and delivered work

No task is in flight; work is user-prioritized from here (see "Next action"). Ten numbered
tasks are done, indexed in [tasks/COMPLETED.md](tasks/COMPLETED.md), with per-task state in
[tasks/CURRENT.md](tasks/CURRENT.md) and full scope, review findings, and evidence in each
task's own file. Work not tied to a numbered task is in [CHANGELOG.md](CHANGELOG.md).

## Verified facts

- MVP engine: SSAS Tabular with server-generated DAX. MDX is post-MVP, but adapter
  boundaries must remain engine-neutral.
- Frontend: React + TypeScript on Vite (`src/Web`). Test runner is Vitest + Testing Library
  + jest-axe + jsdom (ADR-011); run with `cd src/Web && npm run test`.
- Backend: ASP.NET Core Web API on .NET 10 + ADOMD.NET (`src/Api`, `src/Domain`,
  `src/Infrastructure.Ssas`, `src/Infrastructure.Sql`), solution file `SsasStudio.slnx`.
- Identity: Windows Integrated Authentication (Negotiate/Kerberos), not EffectiveUserName
  and not Entra ID. Implemented in `src/Api/Program.cs` +
  `src/Api/Identity/HttpCallerIdentityAccessor.cs`. Per-user delegation requires Kerberos
  constrained delegation, which remains unverified (see Blockers).
- SSAS target is the corporate server `SQDBSOPUS001` (default instance, TCP 2383, version
  15.0.35.33), with seven Tabular catalogs at compatibility level 1500 registered in
  `src/Api/appsettings.Development.json`. Connections use `Integrated Security=SSPI` with
  no stored credentials, and each catalog lists the developer's own account among its
  roles, so SSAS RLS applies per user. Confirmed by a real metadata read and a real query.
- `tests/Ssas.IntegrationTests` still targets a `localhost / Adventure Works Internet
  Sales` catalog (`LocalSsasFixture.cs`) and therefore only passes on a machine hosting
  that instance. Its pure validator/compiler tests pass anywhere.
- Standard users never submit arbitrary DAX. `SsasDaxCompiler`
  (`src/Infrastructure.Ssas/Dax/`) is the only place DAX text is assembled; every
  identifier and literal passes through `DaxIdentifierQuoting`/`DaxLiteralSerializer` —
  modeled directly on an injection vulnerability found in a sibling reference project's
  `MembersController.cs`. `AnalysisValidator` resolves every object ID against the caller's
  own freshly fetched, security-scoped metadata snapshot before compilation.
- SSAS is authoritative for RLS and OLS: metadata comes from schema rowsets SSAS itself
  filters by the connecting identity, with no app-layer filtering. The Model Explorer
  additionally never renders or inserts an object with `isVisible: false`.
- `ModelMetadata` includes hierarchies and levels (TASK-0017), each level carrying its
  underlying column name for resolution before validation; data types come from real
  Tabular Object Model types (TASK-0003). Display folders, descriptions, and synonyms
  remain unimplemented.
- Canonical analysis state (`state/analysisState.ts`) is independent of transient UI and
  result state; every axis gesture is an invertible-by-construction command with a bounded
  20-action history (`state/historyStore.ts`). `useAnalysisQuery.ts` runs whenever the
  analysis is queryable and preserves the last successful result during refresh or error.
- Drill state is client-only and outside the server contract: SSAS already returns
  subtotal-level data when `totals.subtotals` is on, so collapsing is a rendering decision.
  It still lives in the canonical, undo-tracked definition.
- Recommended first deployment: Windows Server behind IIS near on-prem SSAS. Proposed
  only — not built or exercised.

## Blockers / decisions still needed

- **Kerberos delegation is unproven, and it is the biggest production risk.** Local
  Negotiate resolves to NTLM (Impersonation, not Delegation), so SSAS currently sees the
  developer only because the API process runs as them
  (`identitySource=ProcessIdentityFallback` in the logs). Deployed behind IIS under a
  service account without constrained delegation, every user would reach SSAS as that
  service account, and per-user RLS would silently stop applying.
- **Two-identity RLS/OLS proof (AC-02, AC-16) — deferred by ADR-010, not failed.** Needs
  two controlled Windows identities in different SSAS roles on a non-production model with
  an RLS filter and an OLS-hidden object, plus a delegation-capable `WindowsIdentity` for
  each in-process. Scaffolded and skipped in
  `tests/Ssas.IntegrationTests/RlsOlsTwoIdentityProofTests.cs`. Open sub-decision: whether
  same-machine impersonation of two local accounts is a sufficient stand-in, or a
  domain-joined environment is required.

  It now also carries TASK-0030's rollup-shape verification. The grouped and
  no-grand-total rollups were proven against the real model under an UNRESTRICTED identity,
  so "a restricted caller's total aggregates only their own visible leaves" is argued from
  SSAS semantics rather than executed. Unexecuted evidence, not a finished check — and it
  does not hold TASK-0030 open, because no environment available today can produce it.
- **RBAC/Diagnostics-role model — designed but not implemented. Scope decision needed.**
  `docs/architecture/SECURITY.md` specifies four roles gating access to generated DAX and
  technical metadata; the codebase has zero role/claims checking. Safe by omission today
  (no endpoint exposes that data to anyone), but a real design-vs-implementation gap.
  Options: implement before exposing any diagnostics endpoint, remove from the design, or
  schedule for v2. See `docs/tasks/TASK-0016-security-resilience-hardening.md`
  "Pass 1, finding 3".
- **SQL persistence: solved locally, unprovisioned for a server.** Save/Open/Export work on
  the development machine against SQL Server LocalDB (`SsasStudioDev`, created from the
  hand-written scripts under `Persistence/Sql/`); the earlier "no SQL Server installed"
  blocker was a configuration assumption, not a missing capability. Still open: no
  server-side instance is provisioned for a deployment, and EF Core migrations remain
  blocked on a `Microsoft.EntityFrameworkCore.Design` transitive vulnerability, so the
  hand-written scripts stay the path.
- Entra ID vs. Windows Integrated/Kerberos for production remains provisional; only
  Windows Integrated is implemented and exercised.
- Deferred pending a platform choice: full distributed tracing and metrics (needs an
  OpenTelemetry exporter decision; structured completion/failure logging already exists),
  backend concurrent-load testing (needs a tool), and CI/CD plus deployment ownership.
- dnd-kit / TanStack Query / Zustand (`docs/project/TECH_STACK.md` "planned stack") were
  deferred in TASK-0002 for native drag-and-drop and plain component state (ADR-012).
  Revisit only if interaction complexity outgrows the current approach.
- TOPN's tie-break behavior for genuinely tied measure values is a documented, non-blocking
  residual gap (see TASK-0005 "Result").
- **Eight source files were never committed until 2026-08-14** (`1a3f1f9`, incident closed in
  TASK-0034). `.gitignore`'s unanchored `exports/` and `diagnostics/` rules matched four
  SOURCE folders at depth, so a clean clone did not build; among the missing files was the
  SSAS error-sanitization path that three security reviews had reasoned about. Rules are
  anchored now, the files were reviewed as new code, and a clean clone was built and tested
  and agrees with the working tree exactly. `scripts/audit-repo-integrity.py` runs in the
  commit gate and fails on source that is untracked OR merely matched by an ignore rule; it
  was proved to fail against the pre-fix state before being trusted. Worth remembering as a
  class of problem: **every build, suite and audit reads the working tree, so none of them can
  see that a file is absent from the repository.** `bin/`, `obj/`, `dist/`, `coverage/` and
  `TestResults/` remain unanchored by necessity, so the audit -- not anchoring -- is what
  catches the next one.
- **A query against the corporate model is ~97% SSAS** (TASK-0033). For the 19,085-row
  baseline: SSAS 10.3 s, transformation ~130 ms, serialization and the 13 MB write ~95 ms.
  Two earlier readings that blamed the application pipeline were subtractions, not
  measurements, and the second was inflated by a slow test client.
- **Responses are compressed since TASK-0035**: Brotli at Optimal preferred, gzip at Fastest as
  fallback, an explicit MIME allow-list, `EnableForHttps = true`. 13,621,003 bytes go out as
  348,326. Codec CPU is below the noise of a ~1,750 ms per-request baseline. Two traps worth
  remembering: **Brotli at CompressionLevel.Fastest is WORSE than gzip over HTTP** because
  quality 1 does not survive a streamed response's flush boundaries -- an isolated codec
  benchmark says the opposite -- and error bodies were excluded only by middleware ordering
  until `SsasExceptionHandler` was made to state `application/problem+json` explicitly.
  `EnableForHttps = true` depends on two invariants written beside it in `Program.cs`: no
  secret in any compressed body, and no CORS beyond Development. The real-link benefit is
  still expectation, not evidence, and IIS is guarded by a new `web.config` but unverified.
- **TASK-0031's "12x" is withdrawn** and the task remeasured (2026-08-18). Under one streaming
  consumer with a warm cache, incremental loading is **23.7x faster to the first usable
  screen** (461 ms against 10,949 ms) and **0.9x -- slightly slower -- to reach the same end
  state** (12,499 ms over 11 requests). At `MaxConcurrentInteractiveQueriesPerUser = 2`, six
  simultaneous queries give 2 x HTTP 200 and 4 x HTTP 429, so a UI that expands branches in
  parallel meets that limit. Lazy loading remains unapproved for production.
- **Metadata is cached per principal and catalog since TASK-0032**, with absolute expiry and
  `MetadataCacheMinutes = 0` to disable. Cache hits are 7-18 ms against 657-2,665 ms for a
  read. Known and accepted: an SSAS authorization change can take up to the TTL to disappear
  from the Model Explorer's offered objects. It never affects what SSAS returns -- queries
  still execute under the caller's identity and OLS stays authoritative.

## Next action

No task is in flight. Two decisions are waiting on the PO, and both have their evidence
already gathered — read the linked documents rather than re-measuring:

0. **Lazy loading: approve, reject, or scope.** TASK-0031 is remeasured and comparable now.
   Incremental loading is 23.7x faster to the first usable screen and 0.9x — slightly SLOWER —
   to reach the same end state, over 11 requests instead of 1. The trade is "stop making the
   user wait for work they have not asked for", not "do less work". A hard constraint came out
   of the same measurement: at `MaxConcurrentInteractiveQueriesPerUser = 2`, six simultaneous
   queries give 2 x 200 and 4 x 429, so any UI that expands branches in parallel needs
   client-side serialization, a queue, or a deliberate change to that limit. Still forbidden as
   a source of the global Grand Total, sort, Top/Bottom or truncation.
0b. **IIS double-compression check at the deployment gate.** `src/Api/web.config` sets
   `doDynamicCompression="false"`, which is correct by documented behavior and unverified
   against a real IIS. Confirm one `Content-Encoding` on the wire and a correct decompression.

Then, open candidates in rough order of value:

1. **Prove or rule out Kerberos constrained delegation** in a domain-joined environment —
   the one open item that can invalidate the security model in production, and it unblocks
   the deferred two-identity RLS/OLS proof at the same time.
2. **Decide the RBAC scope question** (implement, drop from the design, or defer to v2).
3. **Provision a real SQL Server** so Save/Open/Export work outside tests.
4. Remaining "Production ready" platform decisions: telemetry, load testing, CI/CD,
   deploy/rollback rehearsal, ownership and SLA.
5. Further user-requested features.

`.vibe/commands.yaml` holds verified commands — read it rather than re-detecting them.

`tools/measure-pipeline/` reproduces every payload, compression and lazy-loading number in
TASK-0031, TASK-0033 and TASK-0035. It is outside the solution on purpose. Use it rather
than writing a fresh probe: three earlier readings of the same cost were wrong, two because
a subtraction was treated as a measurement and one because the HTTP client buffered.
