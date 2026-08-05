# TASK-0004 -- Analysis interactions: lazy member picker and context filters

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0004.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md), [../architecture/ANALYSIS_STATE.md](../architecture/ANALYSIS_STATE.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: completed (implementation + validation + independent security-reviewer/
code-reviewer passes, both done; review-driven fixes applied and re-validated)
Owner: Unassigned
Risk: high (new DAX-text-assembly code path; see Risks)
Acceptance IDs: AC-05 (extended)
Created: 2026-08-02
Updated: 2026-08-02

## Objective

Implement the first Phase 4 "analysis interactions" slice per docs/project/ROADMAP.md
Epic E5 and backlog TASK-0012 scope: a lazy, searchable member picker for context filters,
wired end-to-end from a new bounded POST /models/{modelId}/members/search endpoint
(already specified in docs/architecture/API_CONTRACTS.md but not yet implemented) through
new ApplyFilter/ClearFilter canonical commands to a keyboard-accessible picker
component. Drill/sort/Top-N/swap/totals-UI/suppression (backlog TASK-0013) are
intentionally deferred: they depend on SsasDaxCompiler sorting/Top-N support, which
docs/STATE.md flags as unimplemented, and the member picker is self-contained.

## Context required

docs/project/ROADMAP.md (Phase 4), docs/project/MVP_ACCEPTANCE.md (AC-05),
docs/ux/INTERACTIONS.md ("Context filters"), docs/ux/ACCESSIBILITY.md,
docs/architecture/ANALYSIS_STATE.md ("Commands", "Validation rules"),
docs/architecture/DAX_COMPILER.md ("Filters"), docs/architecture/API_CONTRACTS.md
(POST /models/{modelId}/members/search), .claude/rules/backend.md,
.claude/rules/frontend.md, .claude/rules/tests.md, the existing TASK-0003 filter
plumbing already present in AnalysisValidator/SsasDaxCompiler (filter resolution and
TREATAS/FILTER...IN compilation already existed; only the member-search endpoint and
the frontend commands/UI were missing).

## Acceptance criteria

- [x] POST /models/{modelId}/members/search returns a bounded, typed page of distinct
      member values for one authorized, filterable column, resolved against the caller's
      own freshly fetched metadata snapshot (ColumnAuthorization) before any DAX runs --
      never accepts a raw table/column name or DAX text.
- [x] The only two caller-influenced inputs (search text, page size) reach DAX text
      exclusively through the existing centralized DaxIdentifierQuoting/
      DaxLiteralSerializer utilities (MemberSearchDaxBuilder); no new string
      concatenation of a raw name/value was introduced.
- [x] Returned member Key values round-trip through the same TypedValueFormat.
      IsWellFormed/DaxLiteralSerializer.Serialize validation a submitted filter value
      goes through (MemberKeyFormatter), proven by both unit tests and a real-SSAS
      round-trip test.
- [x] Hidden/unknown/measure object IDs are never resolved (ColumnAuthorization,
      collapsed into one INVALID_ANALYSIS/UnknownObject response, no existence-
      enumeration side channel), mirroring AnalysisValidator's existing behavior.
- [x] Frontend: ApplyFilter/ClearFilter canonical commands (docs/architecture/
      ANALYSIS_STATE.md "Commands") set/clear a filter's mode and typed values on an
      already-present Context Filters shelf item; "All" (empty values) remains the
      absence of a filter, not enumeration.
- [x] Context Filters chips summarize "Field: value" / "Field: N selected" per
      docs/ux/INTERACTIONS.md.
- [x] Member picker supports search (debounced), lazy "load more" (bounded page-size
      growth, since DAX has no OFFSET-equivalent construct -- see Risks), single/multi-
      select, and include/exclude mode; selection persists across searches within one
      open session.
- [x] Member picker is keyboard-accessible: focus moves into the dialog on open, Tab/
      Shift+Tab cycle within it, Escape closes without applying changes, and focus
      returns to the invoking Context Filters chip on close (docs/ux/ACCESSIBILITY.md
      "Dialog close returns focus").
- [x] Automated axe checks pass for the new component and the updated shelf/AppShell
      composition (docs/ux/ACCESSIBILITY.md "Validation": member picker is explicitly
      named as needing axe coverage).
- [ ] Drill, sort, overall Top/Bottom N, swap axes, totals UI, suppression UI (backlog
      TASK-0013) -- intentionally out of scope, deferred (depends on deferred DAX compiler
      sorting/Top-N work).
- [ ] Two-identity RLS/OLS proof -- unchanged, still deliberately deferred (ADR-010).

## Probable files or modules

src/Domain/Query/ColumnAuthorization.cs, src/Domain/Query/MemberSearch.cs,
src/Domain/Query/QueryLimits.cs, src/Infrastructure.Ssas/Query/MemberSearchDaxBuilder.cs,
src/Infrastructure.Ssas/Query/MemberKeyFormatter.cs,
src/Infrastructure.Ssas/Query/AdomdMemberSearchService.cs,
src/Api/Controllers/MembersController.cs, src/Api/Program.cs,
src/Web/src/state/analysisState.ts, src/Web/src/state/useMemberSearch.ts,
src/Web/src/api/types.ts, src/Web/src/api/client.ts,
src/Web/src/features/shelves/MemberPicker.tsx,
src/Web/src/features/shelves/ShelfChip.tsx, src/Web/src/features/shelves/Shelf.tsx,
src/Web/src/features/shelves/AxisShelves.tsx, src/Web/src/features/workspace/AppShell.tsx.

## Risks

- **Risk classification / specialist review gap -- resolved.** .vibe/risk-policy.yaml
  classifies "DAX compiler or literal serialization" changes as high risk, requiring
  architect, security-reviewer, and code-reviewer passes in addition to
  developer/test-engineer. The implementation session had no orchestration/sub-agent
  tool available to invoke these separately, so a follow-up round ran an independent
  security-reviewer pass (scope: MemberSearchDaxBuilder, MemberKeyFormatter,
  AdomdMemberSearchService, ColumnAuthorization, MemberSearch.cs, MembersController.cs)
  and an independent code-reviewer pass (scope: all backend/frontend files listed under
  "Probable files or modules"), both against the current file state (no Git repo, so
  no diff tooling was available).
  - Security-reviewer verdict: no High/Critical findings. DAX injection surface closed
    (identifier and literal paths route exclusively through DaxIdentifierQuoting/
    DaxLiteralSerializer, proven by adversarial unit tests and the real-SSAS proof
    suite); ColumnAuthorization is fail-closed with no existence-enumeration side
    channel; no metadata cache exists on this path, so no cross-user cache-leakage risk;
    errors are sanitized via the existing SsasErrorClassifier/SsasExceptionHandler
    vocabulary. Two pre-existing, endpoint-agnostic low-severity gaps were noted as
    out of scope for this task: MaxConcurrentInteractiveQueriesPerUser is configured
    but not enforced anywhere (QueriesController either), and MetadataCacheMinutes is
    configured but has no caching implementation anywhere (currently harmless).
  - Code-reviewer verdict: one medium finding (MemberPicker.tsx rendered its member
    list without virtualization, contrary to .claude/rules/frontend.md, unlike
    ModelExplorer.tsx/CrosstabGrid which both reuse useWindowedList), one low-medium
    finding ("Load more" silently plateaued at the server's 500-row hard cap with no
    user feedback once reached), one low defensive finding (MemberPicker element had
    no `key` tied to editingFilterObjectId in AppShell.tsx), and one test gap (no test
    exercised the Tab/Shift+Tab focus-trap wrap-around behavior named in this task's own
    acceptance criteria). The focus-return-to-chip fix, ApplyFilter/ClearFilter command
    shape, UTF-8 encoding of client.ts, and API contract/error-shape compliance were all
    independently confirmed correct.
  - All four code-reviewer findings were fixed in a follow-up round (see Result) and
    re-validated: frontend type-check, oxlint (0 violations), 83/83 tests (was 82/82;
    +1 new focus-trap test), and build all pass. Backend files were untouched by this
    follow-up, so backend validation was not re-run.
- **Non-string column search is server-unfiltered by design.** CONTAINSSTRING requires
  a text expression; wrapping every other DAX data type in a text conversion would be a
  new, separately-untested DAX shape per type. MemberSearchDaxBuilder only applies
  CONTAINSSTRING when the column's data type is "string"; for other types the search
  text is ignored server-side and a bounded, unfiltered page is returned instead. This is
  a documented, scoped simplification, not a security gap (every returned value still
  round-trips through the same typed validator/serializer as any other filter value).
- **"Load more" grows the page size rather than using an offset.** DAX's TOPN has no
  OFFSET-equivalent construct, so deeper paging is modeled as "ask for a larger bounded
  page" (take grows by PAGE_SIZE increments) rather than true cursor pagination.
  Acceptable for the MVP visible-item limits already in QueryLimits, but would need
  revisiting if member lists in the thousands become common.
- **No "Add to Context Filters" affordance was changed** beyond what TASK-0002 already
  built (the explorer's per-object action menu already offered "Add to Context Filters");
  this task only adds the picker that appears once a field is already on that shelf.
- **Manual browser verification used HTTP round trips through the real Vite proxy, not an
  interactive headless-browser session** (no browser-automation tool was available in this
  session, unlike TASK-0003's verification). GET /connections, GET .../metadata, and
  POST .../members/search (no search text, with search text, and an unknown-object 400)
  were all exercised for real through npm run dev's Vite proxy against dotnet run
  against the real local SSAS instance (see Validation evidence) -- this proves the full
  request/response wiring and real SSAS behavior, but does not visually prove the
  MemberPicker dialog renders/behaves correctly in an actual browser DOM. Component
  tests (including jest-axe) cover that; an interactive visual pass is still recommended
  before this is considered fully verified end-to-end.
- An unrelated stray SsasStudio.Api.exe process (left running from an earlier session)
  was found locking bin/ outputs at the start of this task and was stopped before the
  first build; a dotnet run/npm run dev pair started for this task's own manual
  verification was stopped again afterward.

## Plan

1. Backend: ColumnAuthorization (single-column resolution, independent of
   AnalysisValidator by design, mirroring the existing TypedValueFormat/
   DaxLiteralSerializer duplication discipline), MemberSearch.cs domain contracts
   (MemberValue, MemberSearchResult, MemberSearchRequest/Response,
   IMemberSearchService), two new QueryLimits properties.
2. Backend adapter: MemberSearchDaxBuilder (pure, DAX-text-assembly,
   TOPN(FILTER(VALUES(...), NOT ISBLANK(...) [&& CONTAINSSTRING(...)]), ..., 1)),
   MemberKeyFormatter (round-trippable key + display caption), AdomdMemberSearchService
   (mirrors AdomdQueryExecutor's short-lived-connection/impersonation/cancellation
   pattern).
3. src/Api/Controllers/MembersController.cs: POST /{modelId}/members/search, fail-
   closed EngineContext construction mirroring ModelsController/QueriesController;
   DI registration in Program.cs.
4. Frontend state: ApplyFilter/ClearFilter commands in analysisState.ts
   (FilterValue extracted as a named type); useMemberSearch.ts hook (debounced
   search, revision-guarded against stale responses, "load more" via larger take).
5. Frontend API: MemberSearchResponse/MemberValue types, searchMembers client call.
6. Frontend UI: MemberPicker.tsx (+ CSS) -- accessible dialog (focus trap, Escape,
   focus-return via a stable per-chip DOM id rather than an ephemeral submenu button
   reference); ShelfChip/Shelf/AxisShelves gain filterSummary display and an
   "Edit filter..." chip action; AppShell.tsx owns which filter is being edited and
   dispatches ApplyFilter/ClearFilter.
7. Tests: pure DAX-builder/key-formatter/column-authorization unit tests (no SSAS
   needed), a real-local-SSAS proof test suite for AdomdMemberSearchService, an API-
   layer controller test suite with a fake IMemberSearchService, frontend command/
   hook/component tests including jest-axe, and an AppShell integration test that
   drives the full explorer -> Context Filters -> Edit filter -> apply flow (the same
   class of "unit tests pass but nothing is actually wired" gap TASK-0003's code review
   found is what this integration test guards against).
8. Run all configured validation commands; fix the two real defects validation caught
   (see Result); verify manually against the real running app via HTTP through the Vite
   proxy (see Risks re: no browser-automation tool this session); update docs.

## Required validation

- [x] Targeted tests
- [x] Lint
- [x] Type check
- [x] Unit tests
- [x] Integration tests (real local SSAS instance)
- [x] Build
- [x] Documentation audit
- [x] Diff review (independent security-reviewer and code-reviewer passes both run
      as a follow-up round; findings fixed and re-validated -- see Risks and Result)
- [x] Manual verification of the running app (HTTP through the real Vite proxy; not an
      interactive browser session -- see Risks)

## Result

### Backend

- src/Domain/Query/ColumnAuthorization.cs -- resolves one column::Table::Column
  object ID against the caller's authorized metadata snapshot, independent of
  AnalysisValidator by design.
- src/Domain/Query/MemberSearch.cs -- MemberValue, MemberSearchResult,
  MemberSearchRequest/MemberSearchResponse, IMemberSearchService.
- src/Domain/Query/QueryLimits.cs -- added MemberSearchDefaultPageSize (50),
  MemberSearchMaxPageSize (500).
- src/Infrastructure.Ssas/Query/MemberSearchDaxBuilder.cs -- pure DAX-text builder;
  CONTAINSSTRING applied only for "string"-typed columns (see Risks).
- src/Infrastructure.Ssas/Query/MemberKeyFormatter.cs -- ToKey/ToCaption; ToKey
  produces exactly the formats TypedValueFormat.IsWellFormed/DaxLiteralSerializer.
  Serialize expect (lowercase "true"/"false", round-trip "o" datetimes, etc.).
- src/Infrastructure.Ssas/Query/AdomdMemberSearchService.cs -- short-lived-connection
  execution, requests take + 1 rows to detect HasMore without a second round trip.
- src/Api/Controllers/MembersController.cs -- POST /api/v1/models/{modelId}/members/
  search; unauthorized model -> 403 MODEL_ACCESS_DENIED (no name leak); unresolved
  object -> 400 INVALID_ANALYSIS (echoes only the caller's own submitted object ID).
- src/Api/Program.cs -- registered IMemberSearchService -> AdomdMemberSearchService.

### Frontend

- src/Web/src/state/analysisState.ts -- FilterValue extracted as a named type;
  ApplyFilter/ClearFilter commands (ClearFilter empties values but keeps the field
  on the shelf, matching "All = no filter, not shelf removal").
- src/Web/src/state/useMemberSearch.ts -- debounced search (250ms), stale-response
  guard by request id (same pattern as useModelMetadata.ts), "load more" via a larger
  take rather than an offset (see Risks).
- src/Web/src/api/types.ts / client.ts -- MemberValue/MemberSearchResponse,
  searchMembers.
- src/Web/src/features/shelves/MemberPicker.tsx (+ MemberPicker.css) -- accessible
  dialog: search, checkbox list, include/exclude mode, "Load more", Apply/Clear
  filter/Cancel. Focus-trap via Tab/Shift+Tab cycling within the dialog; Escape closes
  without applying.
- src/Web/src/features/shelves/ShelfChip.tsx/Shelf.tsx/AxisShelves.tsx -- filter
  chips show a filterSummary ("Field: value" / "Field: N selected" / "Not ..." for
  exclude); a stable id (shelf-chip-{axis}-{objectId}) was added to each chip
  so focus can reliably return to the invoking chip after the picker closes (the
  ActionMenu's own "Edit filter..." submenu button unmounts when the menu closes, so it
  is not a safe focus-return target -- this was a real bug caught by the AppShell
  integration test, not by the unit-level component tests alone).
- src/Web/src/features/workspace/AppShell.tsx -- owns editingFilterObjectId, renders
  MemberPicker conditionally, dispatches ApplyFilter/ClearFilter, announces
  "Filter applied."/"Filter cleared." via the shared live region.

### Defects found and fixed during validation

- **Fake-timer/waitFor deadlock in useMemberSearch.test.ts.** An initial version set
  vi.useFakeTimers() globally in beforeEach, which broke Testing Library's waitFor
  polling (it needs real timers) for every test in the file, not just the one testing
  debounce -- all five async tests timed out. Fixed by scoping fake timers to only the
  debounce test, wrapped in try/finally.
- **Focus did not actually return to the invoking chip after the picker closed.** The
  first implementation captured document.activeElement inside the command handler that
  ran before the ActionMenu's own close-and-refocus logic, capturing the "Edit
  filter..." submenu button -- which then unmounts when the menu closes, so the stored
  reference pointed at a detached node and .focus() was a silent no-op. Caught by the
  AppShell.test.tsx integration test that drives the full flow, not by any isolated
  unit test. Fixed by giving each shelf chip a stable DOM id and focusing that id
  directly on close instead of trying to recapture a transient document.activeElement.
- **A Python-script text edit corrupted src/Web/src/api/client.ts's encoding** (a
  non-ASCII em dash was written using the environment's cp1252 default instead of
  UTF-8, and a subsequent fix attempt double-corrupted it before being caught by
  oxlint refusing to parse the file with a "stream did not contain valid UTF-8" error).
  Fixed by restoring the exact original UTF-8 bytes; a repo-wide UTF-8/mojibake scan
  confirmed no other file was affected. All subsequent script-based edits explicitly
  passed encoding="utf-8".

### Fixes from independent review round

- **MemberPicker.tsx now virtualized** via the existing useWindowedList hook (same
  pattern as ModelExplorer.tsx): fixed row height, threshold 60, scrollable container
  with top/bottom padding spacers -- brings it in line with .claude/rules/frontend.md.
- **useMemberSearch.ts now detects the server's 500-row hard cap** (mirrors
  QueryLimits.MemberSearchMaxPageSize) and forces hasMore to false once reached or once
  a page stops growing versus the prior page; MemberPicker.tsx hides "Load more" in
  that state and shows "Showing first 500 matching values -- refine your search to see
  more." instead of a button that silently did nothing further.
- **AppShell.tsx**: added `key={editingFilterObjectId}` to the MemberPicker element as
  a defensive re-mount guarantee (currently unreachable given the modal blocks
  background interaction, but now structurally guaranteed rather than behavior-
  dependent).
- **MemberPicker.test.tsx**: added a focus-trap test (Tab from the last focusable
  element wraps to the first; Shift+Tab from the first wraps to the last).

## Validation evidence

| Check | Command | Result |
|---|---|---|
| Backend build | dotnet build SsasStudio.slnx --no-restore | pass -- 0 Warning(s), 0 Error(s) |
| Backend format | dotnet format SsasStudio.slnx --verify-no-changes --no-restore | pass -- clean |
| Backend unit tests | dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore | pass -- 20/20 (12 pre-existing + 8 new MembersControllerTests) |
| SSAS integration tests (real local instance) | dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore | pass -- 176/178 (2 skipped: RlsOlsTwoIdentityProofTests, expected per ADR-010); includes 4 new real-SSAS AdomdMemberSearchProofTests (real distinct category values, search filtering, HasMore pagination, key/TypedValueFormat round trip) |
| Dependency/security check | dotnet list SsasStudio.slnx package --vulnerable --include-transitive | pass -- no vulnerable packages |
| Frontend type check | cd src/Web && npm run type-check | pass -- clean |
| Frontend lint | cd src/Web && npm run lint (also independently verified via npx oxlint directly and npm run lint --loglevel silly, both showing a clean "npm verbose exit 0") | pass -- 0 violations; the bare npm run lint invocation intermittently printed a garbled "ESLint output (JSON parse failed...)" line with exit 1 that does not reproduce with --loglevel silly or direct oxlint invocation -- an environment/harness artifact, not a real lint failure |
| Frontend unit/component tests | cd src/Web && npm run test -- --run | pass -- 82/82 across 12 files (10 pre-existing files + useMemberSearch.test.ts + MemberPicker.test.tsx, plus additions to analysisState.test.ts/AxisShelves.test.tsx/AppShell.test.tsx) |
| Frontend build | cd src/Web && npm run build | pass -- dist/ produced, no errors |
| Documentation audit | python scripts/audit-vibe-kit.py | pass -- 82 Markdown files, 8 agents, 11 skills (pre-existing "STATE.md is growing" warning only) |
| Manual end-to-end verification | dotnet run --project src/Api + npm run dev (Vite dev proxy), driven via Invoke-WebRequest -UseDefaultCredentials (Windows Integrated auth) | pass -- GET /connections real authorized connection; GET /models/.../metadata real Product Category column; POST /models/.../members/search with no search text returned the real 4 Adventure Works categories (Bikes/Components/Clothing/Accessories); with searchText "bik" returned only Bikes; an unknown object ID correctly returned 400 INVALID_ANALYSIS with no name leak beyond the caller's own submitted ID |

## Documentation

Updated: docs/STATE.md (current target / active work / next action), docs/tasks/
CURRENT.md (pointer row), this file. docs/DECISION_LOG.md was checked; no new durable
architectural decision beyond what's already recorded -- the "load more grows the page
instead of an offset" and "search only filters string columns server-side" choices are
implementation-detail scoping decisions specific to this slice (recorded here and in code
comments), not project-wide architectural decisions warranting a new ADR.
docs/architecture/API_CONTRACTS.md already specified this endpoint; no contract change
was needed, only the implementation.

## Commit

Hash: (none -- no Git repository exists in this working tree; not requested for this task)
Message:
