# Project Brief

> **Purpose:** One self-contained page describing what this project is, how it is built, and what is already done — portable enough to paste into a fresh AI conversation or hand to a new contributor.
> **Read when:** Briefing someone (or something) with no access to this repository's documentation tree.
> **Related:** [STATE.md](STATE.md), [INDEX.md](INDEX.md), [../.claude/CLAUDE.md](../.claude/CLAUDE.md)
> **Do not auto-load:** This is a summary, never the authority. Working inside the repository, read [INDEX.md](INDEX.md) and [STATE.md](STATE.md) instead — they are the source of truth and this page will lag them.

## What it is

**SSAS Web Analysis Studio** — a clean-room, browser-based ad hoc analysis client for **Microsoft SSAS Tabular**. Business users build an analysis by dragging governed model objects onto Rows / Columns / Context Filters / Measures shelves; the server validates those objects, compiles DAX, executes it against SSAS under the user's own identity, and returns a hierarchical crosstab.

It is **not** a model editor, a dashboard designer, a generic SQL/DAX console, or a writeback/planning tool.

Personas: financial/operational analyst (build, filter, drill, export), manager/consumer (open a saved analysis, adjust a filter, export), BI model owner (register models, diagnose generated queries), support admin (trace correlation IDs without seeing sensitive values).

## Non-negotiable invariants

These are the rules every change is reviewed against. They matter more than any feature.

1. **Never accept arbitrary user DAX.** DAX is compiled server-side from authorized semantic IDs (`column::Table::Column`, `measure::Table::Measure`, `level::Table::Hierarchy::Level`) and typed values. No code path accepts DAX, table names, or column names as free-form text from a request.
2. **One DAX assembly point.** `src/Infrastructure.Ssas/Dax/` (`SsasDaxCompiler` + `DaxIdentifierQuoting` + `DaxLiteralSerializer`) is the only place DAX text is built. Every identifier and literal passes through the tested quoting/serialization utilities.
3. **Validate before compiling.** `AnalysisValidator` resolves every object ID against the caller's own freshly fetched, security-scoped metadata snapshot first. A sort/Top-N target must already be referenced elsewhere in the same analysis — never a fresh lookup, so it can never become a new way to reach a hidden object.
4. **SSAS is authoritative for RLS/OLS.** Metadata comes from SSAS's own schema rowsets, which SSAS filters by the connecting identity. The app never simulates security by trimming results. It additionally never renders modeler-hidden (`isVisible: false`) objects.
5. **Same identity for metadata and data.** Both go through the same effective identity; the resolved identity source is always surfaced, never hidden.
6. **Log fingerprints and timings, never raw filters, cell values, generated DAX, or raw identities.**
7. **Every drag action has a keyboard equivalent.** Non-negotiable, enforced in review.
8. **Semantic state is separate from results and transient UI state.** Every axis gesture is an explicit, invertible command with a bounded (20-action) undo/redo history.
9. **Preserve the last successful result** while a refresh runs or fails — never blank the grid.
10. **Never silently truncate.** A result cut by a configured limit renders a warning banner plus a one-time modal; totals stay correct because SSAS evaluates them over the full set before truncation.

## Stack as actually built

Backend: **ASP.NET Core Web API on .NET 10** + **ADOMD.NET** (`Microsoft.AnalysisServices.AdomdClient`). Frontend: **React + TypeScript**, built with **Vite**. Tests: **xUnit** (backend), **Vitest + Testing Library + jest-axe + jsdom** (frontend). Persistence: **EF Core + SQL Server**. Auth: **Windows Integrated Authentication (Negotiate)**.

Deliberate deviations from the originally planned stack, all decided and documented (ADR-012/013):

- **No dnd-kit** — native HTML5 drag and drop instead.
- **No TanStack Query, no Zustand/Redux** — plain hooks and a custom command/history store.
- **No component library or CSS framework** (Bootstrap/Tailwind/MUI declined) — a token-based design system in `src/Web/src/index.css`.
- **No virtualization library** — a custom `useWindowedList` hook, used by the crosstab, the metadata tree, and member lists.
- **No XLSX library** — hand-rolled minimal OOXML via `ZipArchive` (ClosedXML rejected on dependency surface).
- **No EF Core migrations** — hand-written SQL scripts, because `Microsoft.EntityFrameworkCore.Design` pulled a vulnerable transitive package.

New dependencies require purpose, alternatives, security/license review, and tests. The bar is high and has been enforced.

## Layout

```
src/Domain/                 Contracts, analysis definition, validator, QueryLimits (no SSAS/React types)
src/Infrastructure.Ssas/    ADOMD connections, metadata (TMSCHEMA_* DMVs), DAX compiler, executor, transformer
src/Infrastructure.Sql/     EF Core persistence: saved analyses, export jobs
src/Api/                    Controllers, identity, correlation, Problem Details, appsettings
src/Web/                    React app: features/{explorer,shelves,crosstab,workspace,common}, state/, api/
tests/                      Api.IntegrationTests, Sql.IntegrationTests, Ssas.IntegrationTests (real SSAS)
docs/                       INDEX.md routes everything; STATE.md is current verified state
.claude/rules/              Always-on rules: backend, frontend, design-system, documentation
```

Request flow: `AnalysisValidator` → `IDaxCompiler` → `ISsasQueryExecutor` → `IQueryResultTransformer`. Exports re-run that exact same pipeline under the caller's identity rather than reusing a cached result.

## Design system

Strict default, deviations need explicit approval. Source of truth is the `:root` token block in `src/Web/src/index.css`.

Executive **teal/navy**: navy carries structure (masthead gradient, status bar, field pills, Export), teal carries the single primary action per surface plus interactive accents. Every color/radius/shadow/type size in feature CSS comes from a `var(--token, fallback)` whose fallback mirrors the token's current value — no page-local palettes, no new raw hex. Exactly **one bare `<button>` (teal primary) per surface**; everything else opts into `.button--secondary` / `.button--ghost` / `.button--navy` / `.button--danger`. Body type is 13.5px; every group/section/panel title is the 11px uppercase letter-spaced micro-label tier. Fonts and all assets are local — never loaded from an external host. Color is never the only carrier of meaning.

## What is built

Phases 1–5 complete, plus a hardening pass; the roadmap's "Pilot ready" gate is closed.

- **Model Explorer** — virtualized tree with search, kind filter (All/Columns/Measures/Hierarchies), multi-select (Ctrl/Shift+click with keyboard parity), kind tints, folder icons, lazy member browsing.
- **Hierarchies** — browse Table → Hierarchy → Level; insert a single level, or drag/insert a **whole hierarchy at once** (all levels, outermost first, one undo step). Every level resolves to its underlying column before validation, so the DAX compiler has zero level-specific code.
- **Workspace** — four shelves with full keyboard equivalents, canonical commands, 20-action undo/redo, auto-run toggle, explicit Run Query.
- **Query engine** — validator, DAX compiler, ADOMD executor, typed result transformer, cancel, correlation IDs, per-user concurrency limiting.
- **Crosstab** — virtualized hierarchical grid, sticky headers, resizable columns, totals/subtotals, zebra striping, drill (expand/collapse) per member **and** level-wise controls (Collapse all / one level out / `Level N of M` / one level in / Expand all).
- **Analysis operations** — context filters with lazy member search, sort (label and measure), overall Top/Bottom N, swap axes, totals, blank/zero suppression.
- **Persistence** — save / open / rename / duplicate / delete with ETag concurrency, ownership-scoped so another user's ID is indistinguishable from a nonexistent one.
- **Export** — CSV and XLSX, re-authorized and re-executed inline, TTL-bounded, per-owner capped, with CSV formula-injection mitigation.
- **Accessibility** — audited against the project checklist: keyboard parity, focus traps and focus return, live-region announcements, non-color-only state.

Test suite: 270 frontend tests (Vitest) and 356 backend tests — 87 API, 27 persistence, 242 SSAS integration. The SSAS set includes proofs that run against a real instance, so it only passes where one is reachable.

## Current environment

Dev target is the corporate SSAS Tabular server **`SQDBSOPUS001`** (default instance, TCP 2383, version 15.0.35.33). Seven catalogs registered, all Tabular compatibility level 1500: `Budget_Opus`, `CompensationCube`, `ForecastandIssues_Cube`, `IncomeStatementsCube`, `PayrollEmploymentCube`, `SubledgerCube`, `db`.

Connections use `Integrated Security=SSPI` with **no stored credentials**, so SSAS role membership and RLS apply per user.

Run it: `cd src/Api && dotnet run` (port 5042) and `cd src/Web && npm run dev` (port 5173, proxies `/api` to 5042). Open **http://localhost:5173** in a normal browser window — Negotiate needs to send the Windows credential.

Known limits worth stating up front: `MaxFieldsPerAxis` 12, `MaxMeasures` 10, `MaxVisibleAxisItems` 100,000, `MaxRenderedCells` 500,000, `MaxSourceRows` 300,000, `QueryTimeoutSeconds` 120. Deep hierarchies are genuinely expensive — 11 levels with subtotals measured at 14k–40k rows and 17–29 s — so inserting one suspends auto-run rather than firing the query as a side effect.

## What is open

- **Kerberos delegation is unproven.** Local Negotiate resolves to NTLM (Impersonation, not Delegation), so SSAS sees the developer only because the API process runs as them. Deployed behind IIS under a service account without constrained delegation, every user would reach SSAS as that service account. This is the single biggest production risk.
- **Two-identity RLS/OLS proof deferred** (ADR-010) — needs two controlled Windows identities in different SSAS roles; the original dev machine was a non-domain sandbox. Tests are scaffolded and skipped.
- **RBAC is documented but unimplemented.** `docs/architecture/SECURITY.md` specifies four roles; the codebase has zero role checking. Currently safe by omission (no endpoint exposes diagnostics), but it is a real design-vs-implementation gap awaiting a scope decision.
- **No SQL Server provisioned** for this environment, so Save/Open/Export fail locally while metadata and queries work.
- **Full tracing/metrics deferred** — needs a telemetry platform choice. Structured completion logging exists.
- **Backend load testing deferred** — needs a load-testing tool decision.
- `tests/Ssas.IntegrationTests` is still hardcoded to a `localhost / Adventure Works Internet Sales` catalog, so its connection-dependent tests fail on any machine without that local instance.

## Working agreement

Minimum workflow: inspect Git → understand → short plan → narrow edits → tests → configured validation → diff review → affected docs → commit only when explicitly requested.

Never invent project commands (`.vibe/commands.yaml` holds the verified ones). Never push, open a PR, delete branches, force-push, amend, or reset history automatically. Never overwrite user changes or expose secrets.
