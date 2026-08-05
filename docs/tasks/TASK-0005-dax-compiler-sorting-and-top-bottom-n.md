# TASK-0005 -- DAX compiler: sorting and Top/Bottom N

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0005.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md), [../architecture/ANALYSIS_STATE.md](../architecture/ANALYSIS_STATE.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: completed (implementation + validation + independent security-reviewer/
code-reviewer pass; the one High finding raised, fixed and empirically re-verified
against the real local SSAS instance)
Owner: Unassigned
Risk: high (DAX compiler / literal serialization change, per `.vibe/risk-policy.yaml`)
Acceptance IDs: AC-05 (extended)
Created: 2026-08-03
Updated: 2026-08-03

## Objective

Implement Sorting and Top/Bottom N support in `SsasDaxCompiler`
(`docs/architecture/DAX_COMPILER.md` "Sorting and Top/Bottom" was previously a design
placeholder, unimplemented -- flagged by `TASK-0003`'s code review and blocking Phase 4
backlog `TASK-0013`, which needs this before drill/swap/totals-UI/suppression-UI work
can start). Backend + API contract only, by design: no frontend sort/Top-N UI is built
in this slice (that is `TASK-0013`'s scope, once this compiler foundation exists).

## Context required

`docs/architecture/DAX_COMPILER.md` ("Sorting and Top/Bottom", "Safety and
reliability"), `docs/architecture/ANALYSIS_STATE.md` (`sorts`/`topBottom` already
documented there illustratively), `docs/architecture/API_CONTRACTS.md`, `.vibe/
risk-policy.yaml` (high-risk requirements), the existing `AnalysisValidator`/
`SsasDaxCompiler`/`QueryLimits` shape from `TASK-0003`.

## Acceptance criteria

- [x] `AnalysisDefinition` gains optional `Sorts: SortSpec[]` and `TopBottom:
      TopBottomSpec?` fields -- additive, backward-compatible with the existing POST
      `/api/v1/queries` request shape (no new endpoint).
- [x] A sort or Top/Bottom `By` value can only ever reference an object already
      resolved onto the same analysis (a field already on the target axis, or a
      measure already in `Measures`) -- **never** a fresh lookup into the full
      authorized-object catalog. This is the safety property that prevents a sort/
      Top-N request from becoming a new avenue to reference a hidden/OLS-restricted
      object the caller did not already legitimately place on the analysis. Verified
      by both positive and negative unit tests and a real-SSAS negative test
      (`Pipeline_TopBottom_ByUnauthorizedMeasureNotInAnalysis_FailsValidation_
      NeverReachesCompiler`).
- [x] Label sorting orders by the resolved group-by column reference; measure sorting
      projects a stable named alias (`__sortKeyN`) aggregated across the *other* axis
      so its value is identical for every appearance of a given target-axis member.
- [x] Top/Bottom N is **overall**, not per-parent (MVP scope per `DAX_COMPILER.md`):
      one global ranking of the target axis's own group-by combinations via a
      `DEFINE VAR __topBottom = TOPN(...)` block, restricting the outer query via
      `TREATAS(...)`.
- [x] Every identifier/literal reaching this new code goes exclusively through the
      existing `DaxIdentifierQuoting`/`DaxLiteralSerializer` utilities; the only
      directly-interpolated literal (`TopBottomSpec.Count`) is an `int`, bounds-checked
      by the validator (1..`QueryLimits.MaxTopBottomCount`) before it ever reaches the
      compiler.
- [x] `MaxSorts` (5) and `MaxTopBottomCount` (1,000) are real, server-configured
      (`QueryLimits`, no per-request override) bounds -- confirmed by passing tests,
      not merely declared.
- [x] Deterministic tie-breaking: explicit sorts first, then (if the single
      Top/Bottom targets this axis and no explicit sort covers it) rank order, then
      ASC tie-breakers for any remaining axis field -- proven by a dedicated test.
- [x] A measure-based sort/Top-N presentation key correctly respects the query's own
      active Context Filters, including when a filtered column coincides with a
      column on the axis being aggregated across (see "Result" -- this was a real bug
      found by code review and fixed).
- [ ] Frontend sort/Top-N UI, drill, swap axes, totals UI, suppression UI (backlog
      `TASK-0013`) -- intentionally out of scope; this task is the compiler
      prerequisite only.
- [ ] Two-identity RLS/OLS proof -- unchanged, still deliberately deferred (ADR-010);
      sorting/Top-N does not touch identity/RLS/OLS (same effective identity as any
      other query).

## Probable files or modules

`src/Domain/Query/AnalysisDefinition.cs`, `src/Domain/Query/AnalysisValidator.cs`,
`src/Domain/Query/ValidationResult.cs`, `src/Domain/Query/QueryLimits.cs`,
`src/Infrastructure.Ssas/Dax/SsasDaxCompiler.cs`, `docs/architecture/BACKEND.md`.

## Design decisions

- **`SortSpec.By`/`TopBottomSpec.By` must already be referenced elsewhere in the same
  `AnalysisDefinition`** (a field already on the target axis, or a measure already in
  `Measures`) -- `AnalysisValidator.ResolveSorts`/`ResolveTopBottom` only ever search
  within the already-resolved `rows`/`columns`/`measures` lists, never the full
  `authorized` metadata dictionary built by `BuildAuthorizedObjects`. This is a
  deliberate safety property, not an incidental implementation detail: it guarantees a
  sort/Top-N request can never become a second, separate avenue for referencing an
  object the caller didn't already legitimately place on the analysis.
- **Measure sort/Top-N key aggregation**: a measure-based sort or the default
  Top/Bottom presentation order projects a named `SUMMARIZECOLUMNS` expression
  (`__sortKeyN`) computed as `CALCULATE(measure, ALL(the OTHER axis's own columns),
  <any overlapping filter's own expression>)`. The `ALL(...)` clears the other axis's
  own (unfiltered) group-by context so the key's value is identical for every
  appearance of a target-axis member; the appended overlapping-filter re-application
  (added during the review-fix round, see "Result") preserves any active Context
  Filter on a column that happens to coincide with one of the other axis's own fields.
- **Top/Bottom N ranking** is computed in a `DEFINE VAR __topBottom = TOPN(...)` block
  over the target axis's own group-by combinations only (ignoring the other axis
  entirely -- the MVP "overall, not per-parent" scope), with the query's own filters
  re-applied inside the ranking table, then used to restrict the outer query via
  `TREATAS(...)`. `TOPN`'s own `order` argument (0=descending/highest-first,
  1=ascending/lowest-first) was verified empirically against the real local SSAS
  instance, not just assumed from documentation.
- **ORDER BY key precedence**: explicit sorts for an axis come first (in the caller's
  own order); if there are none but the single Top/Bottom targets that axis, rank
  becomes the default presentation order; deterministic ASC tie-breakers for any
  not-yet-covered axis field are always appended last. Row-axis keys always precede
  column-axis keys regardless of the caller's own `Sorts` submission order, so the
  result transformer's first-occurrence-based axis grouping stays coherent.

## Result

### Implementation

- `src/Domain/Query/AnalysisDefinition.cs` -- `SortSpec(Target, By, Direction)`,
  `TopBottomSpec(Target, By, Direction, Count)`, both optional/nullable on
  `AnalysisDefinition`.
- `src/Domain/Query/ValidationResult.cs` -- `ResolvedSortKind`, `ResolvedSortItem`,
  `ResolvedTopBottomItem`; nine new `ValidationFailureCode` entries; `ValidatedAnalysis`
  gained `Sorts`/`TopBottom`.
- `src/Domain/Query/AnalysisValidator.cs` -- `ResolveSorts`/`ResolveTopBottom`: target/
  direction validation, duplicate-sort rejection, count-limit and axis-empty checks,
  and the "must already be referenced elsewhere in this analysis" resolution rule.
- `src/Domain/Query/QueryLimits.cs` -- `MaxSorts` (5), `MaxTopBottomCount` (1,000).
- `src/Infrastructure.Ssas/Dax/SsasDaxCompiler.cs` -- `BuildAxisOrderKeys`,
  `AddSortKeyColumn`, `BuildTopBottomDefine`; `ComputeFingerprint` extended to hash
  `Sorts`/`TopBottom`.
- `docs/architecture/BACKEND.md` -- "Initial defaults" now lists the two new limits.

### Defect found and fixed during independent review

- **Measure sort/Top-N presentation key ignored an active Context Filter when the
  filtered column coincided with a column on the axis being aggregated across.**
  `AddSortKeyColumn` originally built `CALCULATE(measure, ALL(otherAxisColumns))` with
  no re-application of the query's own filters; when a Context Filter targeted a
  column that was also one of the "other axis"'s own fields, `ALL()` cleared that
  filter's effect for the sort key specifically, while the actually-displayed cell
  values (computed separately) correctly respected it -- rows/columns were presented
  in an order that didn't match their own filtered totals. Caught by the code-reviewer
  pass (High severity), not by the original unit/integration test suite, which never
  combined a Filter with a Sort/Top-N targeting the opposite axis. Fixed by re-applying
  any filter on an overlapping column as an additional `CALCULATE` modifier alongside
  the `ALL(...)` (the standard "ALL(...) except column X" DAX idiom -- a narrower
  same-column filter argument in the same `CALCULATE` call overrides the broader
  `ALL()`). Verified empirically against the real local SSAS instance: unfiltered
  Adventure Works category totals rank Bikes > Accessories (~700,760) > Clothing
  (~339,772); filtering Product Subcategory to just "Jerseys" (Clothing, ~172,950.68)
  and "Cleaners" (Accessories, ~7,218.60) correctly flips the presentation order to
  Clothing > Accessories after the fix -- before the fix this would have incorrectly
  kept the unfiltered ordering.

### Independent review

- **Security-reviewer**: no High/Critical findings. The critical "no fresh authorized
  lookup" property holds in the code as written and is proven by both unit and
  real-SSAS negative tests; DAX injection surface is closed (every identifier goes
  through `DaxIdentifierQuoting`, the sole literal is a pre-bounded `int`); `MaxSorts`/
  `MaxTopBottomCount` are real server-only enforcement, confirmed by tests, not
  decorative. Two low/informational notes, both pre-existing and out of scope for this
  slice: `ResolveSorts` doesn't early-return once `MaxSorts` is exceeded (harmless --
  the whole request is still rejected; mirrors an identical pre-existing pattern for
  other axis limits), and no Kestrel request-body-size limit exists at the API layer
  (a general, pre-existing gap, not specific to this slice).
- **Code-reviewer**: one High finding (the filter-context bug above -- fixed and
  empirically re-verified), one Medium (test gaps for Sort/Top-N + Filter-on-
  overlapping-column and Sort/Top-N + Totals -- both closed with new real-SSAS tests),
  two Low (fingerprint tests not extended for Sorts/TopBottom -- closed with two new
  tests; `BACKEND.md` "Initial defaults" stale -- fixed). Confirmed correct: the
  `SortByNotOnAnalysis` failure code is genuinely produced for a hidden column (not
  accidentally resolved), `ANALYSIS_STATE.md`/`API_CONTRACTS.md` already document the
  additive `sorts`/`topBottom` shape (no doc change needed there), and
  `SsasQueryResultTransformer` needed no changes since it only reads columns by
  explicit role and silently ignores the new `SortKey` role.

### Residual, documented limitation (not blocking)

- TOPN's own tie-break behavior at the N/N+1 boundary for genuinely tied measure
  values is not separately tested (only the deterministic-label-tie-breaker path is).
  `DAX_COMPILER.md` "Sorting and Top/Bottom" calls for ties to be "documented/tested";
  the deterministic-ordering half is covered, the TOPN-selection-tie half is not. Flag
  for `TASK-0013` or a follow-up if this becomes a real product concern.

## Validation evidence

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build SsasStudio.slnx --no-restore` | pass -- 0 Warning(s), 0 Error(s) |
| Backend format | `dotnet format SsasStudio.slnx --verify-no-changes --no-restore` | pass -- clean |
| Backend unit tests | `dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore` | pass -- 20/20 |
| SSAS integration tests (real local instance) | `dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore` | pass -- 211/213 (2 skipped: `RlsOlsTwoIdentityProofTests`, expected per ADR-010); includes new real-SSAS sort/Top-N proof tests, the filter-context regression proof, and the totals+sort proof |
| Dependency/security check | `dotnet list SsasStudio.slnx package --vulnerable --include-transitive` | pass -- no vulnerable packages |
| Documentation audit | `python scripts/audit-vibe-kit.py` | pass (pre-existing "STATE.md is growing" warning only) |

Frontend was not touched (backend/compiler-only slice by design); frontend validation
was not re-run.

## Documentation

Updated: `docs/architecture/BACKEND.md` ("Initial defaults"), `docs/STATE.md` (current
target / active work / next action), `docs/tasks/CURRENT.md` (pointer row), this file.
`docs/architecture/DAX_COMPILER.md` "Sorting and Top/Bottom" was checked against the
implementation and needed no change -- it already documents label/measure sorting,
overall-not-per-parent Top/Bottom scope, and the tie-break requirement at the level of
abstraction it's written at. `docs/architecture/ANALYSIS_STATE.md`/`API_CONTRACTS.md`
already illustrated the additive `sorts`/`topBottom` request shape from TASK-0003-era
planning; no contract change was needed.

## Commit

Hash: (none -- no Git repository exists in this working tree; not requested for this task)
Message:
