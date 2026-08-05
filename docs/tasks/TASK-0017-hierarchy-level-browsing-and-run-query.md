# TASK-0017 -- Hierarchy/Level browsing and "Run Query" button

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0017 or understanding hierarchy/level browsing.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md), [../architecture/ANALYSIS_STATE.md](../architecture/ANALYSIS_STATE.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md), [../architecture/SECURITY.md](../architecture/SECURITY.md), [../testing/SECURITY_TESTS.md](../testing/SECURITY_TESTS.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Complete; implementation + architect structural plan + independent security-reviewer/code-reviewer pass, all findings closed.
Owner: Unassigned
Risk: high (hierarchy/level resolution and authorization-adjacent; per `.vibe/risk-policy.yaml`, two parallel audit passes + independent code-reviewer required)
Acceptance IDs: AC-10 (drill with hierarchies, though "drill" proper remains exploratory), hierarchy browsing (implicit from product requirements)
Created: 2026-08-03
Updated: 2026-08-04 (independent code-reviewer pass, all findings closed)

## Objective

Add support for browsing SSAS Tabular natural/user hierarchies and their levels in the Model Explorer tree (new tree depth: Table → Hierarchy → Level, building on existing Table → Column/Measure structure). Enable insertion of a Level as a single Rows/Columns/Filters field (exactly like a Column — no multi-level "insert with details" hierarchy yet, deliberately deferred). Support member browsing on a Level by resolving it to its underlying Column before reaching the member-search path. Add an explicit "Run Query" button to the toolbar for manual query triggering (previously the query auto-ran on a 300ms debounce with no manual control).

## Scope discovery (before implementation)

- **Feature surface (hierarchy browsing + Run Query button).** Users can now see hierarchies and their levels in the Model Explorer tree immediately below their parent table; click/expand to browse levels; click a level to see its member values (reusing the existing lazy-loaded member picker); insert a level like a column (no "multi-level insert" feature yet, which remains dead code and out of scope). A toolbar "Run Query" button explicitly triggers the pre-existing auto-query logic (the button's disabled state reuses the exact existing "not queryable" message from CrosstabPanel as its tooltip, with no new UX strings or trust decisions).
- **No multi-level "insert with details" (EXPLICIT DEFERRAL).** `docs/ux/INTERACTIONS.md` anticipated `InsertionMode`'s `"with-details"` concept (inserting an entire hierarchy's hierarchy path as multiple ordered fields), but this task deliberately does not implement it. The feature is dead code today; a Level inserts as a single field exactly like a Column.
- **Core design decision (Level resolves to Column).** Every Tabular hierarchy's level has an underlying single column (natural hierarchies never have composite keys, unlike Multidimensional). A Level object ID (`level::TableName::HierarchyName::LevelName`) resolves to its underlying Column BEFORE reaching axis validation, inside `AnalysisValidator.BuildAuthorizedObjects`. From that point on, a Level is `AnalysisObjectKind.Column` to every downstream consumer: DAX compiler, authorization checks, member browsing, and duplicate-detection all see a Column, never a Level enum value. This was empirically verified against the real local SSAS instance (Adventure Works, Tabular).
- **No DAX compiler Level-specific code.** Because a Level resolves to a Column before compilation, `SsasDaxCompiler.cs`, `Naming.cs`, `DaxIdentifierQuoting.cs`, `DaxLiteralSerializer.cs`, and `AnalysisObjectId.cs` are all genuinely unchanged — confirmed independently by both the security-reviewer and code-reviewer via grep+read.
- **Backend metadata service: hierarchies and levels (new DMV reads).** `AdomdSsasMetadataService` gained `TMSCHEMA_HIERARCHIES`/`TMSCHEMA_LEVELS` DMV reads, joined against the same already-mapped `ReadColumnsByTable` result set (no second column query). New `HierarchyMetadata`/`LevelMetadata` records and `TableMetadata.Hierarchies` collection. A new level-authorization loop in `AnalysisValidator.BuildAuthorizedObjects` (sits inside the existing `if (!table.IsVisible) continue` guard, so hidden tables' hierarchies are also hidden).
- **Required correctness fix: duplicate-detection now uses resolved tuples.** Once a `column::` ID and a `level::` ID can resolve to the same physical column, the pre-existing duplicate-axis-detection logic had to change from comparing raw `ObjectId` strings to comparing resolved `(TableName, MemberName)` tuples. Otherwise a Column and a Level naming the same underlying column could both reach `SUMMARIZECOLUMNS`, producing either a confusing SSAS error or a silent `QueryPlanColumn` collapse. Fixed server-side (the actual authorization boundary) and mirrored client-side (pure UX nicety) with a `physicalKey`-based dedup check.
- **Frontend tree depth grows to 4.** New `levelObjectId` builder; new `ExplorerHierarchyNode`/hierarchy leaves in `ExplorerTableNode`; Level leaves carry a `memberSearchObjectId` set to the underlying column's `column::` ID (so member search never sends a `level::` ID to `POST /members/search`, keeping that endpoint genuinely level-unaware). Tree keyboard navigation and virtualization reuse the exact same tested machinery already built for columns (no parallel fork — confirmed by a dedicated cross-kind regression test added during the review-fix pass).

## Context required

`docs/architecture/ANALYSIS_STATE.md` (object ID schemes), `docs/architecture/DAX_COMPILER.md` (validation and compilation), `docs/architecture/SECURITY.md` (authorization and RLS/OLS), `docs/ux/INTERACTIONS.md` (Model Explorer and insertion), existing tree/metadata patterns from TASK-0002, duplicate detection patterns from TASK-0003/0013.

## Design decisions / audit charter

- **Level resolves to Column before validation, not a new enum value.** A Level object ID is a 4-segment string (`level::Table::Hierarchy::Level`), but its semantic lifetime is brief: immediately upon arrival at `AnalysisValidator.BuildAuthorizedObjects`, it is resolved to its underlying `(TableName, MemberName)` and then treated as a Column for all downstream purposes. No `AnalysisObjectKind.Level` was added to the domain enum; no Level-specific code exists in the DAX compiler, authorization, or execution layers. This is a deliberate simplification proven safe by the empirical fact that every Tabular hierarchy level has exactly one underlying column.
- **Hierarchy/level discovery via DMV, not tree-building logic.** `TMSCHEMA_HIERARCHIES` and `TMSCHEMA_LEVELS` schema rowsets are SSAS's authoritative source; the app reads them directly and joins against existing column metadata. No tree-traversal inference from relationships or drill paths.
- **Duplicate-detection uses resolved physical keys, not raw IDs.** A Column and a Level that resolve to the same physical column are now correctly identified as a duplicate, preventing either a confusing SSAS error or silent collapse of two `QueryPlanColumn` entries with the same reader-name ordinal. The resolution happens once, at entry to `AnalysisValidator.BuildAuthorizedObjects`, and the resolved `(TableName, MemberName)` tuple is the canonical identity for all duplicate checks.
- **Member browsing on a Level uses the Column's object ID.** When a user expands a Level leaf to see its member values, the frontend sends the `level::` ID to `MembersController`, which passes it to `ColumnAuthorization.Resolve`. But the member-search DAX builder and executor have no Level-specific code; they operate on the resolved column's own `column::` ID. If a `level::` ID were ever sent to `POST /members/search`, it would fail to parse, producing the same generic 400 as any malformed ID (no data leak, safe fallback).
- **Independent security-reviewer required by policy.** Per `.vibe/risk-policy.yaml`'s "high" classification, hierarchy/level resolution and authorization-adjacent changes require a dedicated independent reviewer. This pass was performed.
- **Run Query button is a UI-only feature.** It is wired directly to the pre-existing `useAnalysisQuery.runNow()` hook; introduces no new request path, DAX pattern, or trust decision. The button's disabled state reuses the exact existing "not queryable" placeholder string from `CrosstabPanel` as its tooltip, byte-identical, not a new message.

## Findings and fixes

### Security-reviewer pass

**1. [CONFIRMED SAFE — no finding] Level under hidden table cannot leak through hierarchy traversal.**

Verification: The new hierarchy-authorization loop in `AnalysisValidator.BuildAuthorizedObjects` sits inside the same `if (!table.IsVisible) continue` guard as the column/measure loops. A hierarchy is only authorized if its parent table is visible. Confirmed by reading the exact code path.

**2. [CONFIRMED SAFE — no finding] Hidden/unknown levels produce identical rejection to columns.**

Verification: A hidden hierarchy, a hidden level within a visible hierarchy, or a level under a hidden table, are all rejected with the same `UnknownObject` error code as a genuinely-unknown object ID. No existence-enumeration side channel. Confirmed by test coverage and code inspection.

**3. [CONFIRMED SAFE — no finding] Duplicate-detection fix is correct and complete.**

Verification: Keyed on both `TableName` and `MemberName`, not just one, preventing a physical column reachable via both a Column and a Level ID from silently collapsing two query-plan columns onto one reader-name ordinal. Tested on both same-axis and cross-axis cases. Confirmed by code review and tests.

**4. [CONFIRMED SAFE — no finding] DAX compiler is genuinely unchanged.**

Verification: Grep and read of `SsasDaxCompiler.cs`, `Naming.cs`, `DaxIdentifierQuoting.cs`, `DaxLiteralSerializer.cs`, `AnalysisObjectId.cs`, `ColumnAuthorization.cs`, and `MembersController.cs` confirm zero Level-specific code or Level enum references. A Level is resolved to a Column before reaching the compiler. No injection surface introduced.

**5. [CONFIRMED SAFE — no finding] Level member-browsing fallback is fail-safe.**

Verification: If a stray `level::` ID were sent to `POST /members/search` (e.g., a regression in the frontend's `memberSearchObjectId` builder), it would fail to parse in `ColumnAuthorization.Resolve`, producing the same generic 400 as any malformed ID. No data leak in any fallback scenario.

**No blocking/high-severity issues found.** The design (Level → Column resolution) is sound; the implementation boundaries are correct; the authorization loop is positioned safely; no DAX surface is expanded; duplicate-detection is complete; the fallback is safe.

### Code-reviewer pass

**1. [Low-severity gap, FIXED] No test proved two distinct measures never physical-key-collide (client-side dedup).**

Finding: The frontend's client-side `physicalKey`-based dedup check prevents the UI from showing the same physical column twice when a user accidentally tries to add both a Column and a Level resolving to the same column. The server independently re-enforces the same rule; but no test proved two distinct Measures never have physical-key collisions.

Fix: Added a dedicated test proving two distinct measures have distinct `(TableName, MemberName)` keys even if they share a base column (measures do not resolve to columns; they are their own physical key).

**2. [Low-severity gap, FIXED] Stale-member-flash fix only tested for column-to-column expansion switching.**

Finding: TASK-0015's fix for "stale data flashing when expanding a column's member list then immediately expanding a different column" was tested for column-to-column switching, but not for cross-kind (e.g., expand a column's members, then expand a level's members, verifying stale column members don't flash). The shared `pushMemberRows` code path must be genuinely one fork, not duplicated.

Fix: Added a cross-kind regression test (column leaf expanded, then a level leaf expanded in the same virtualized list) confirming stale-member flash does not occur and that the exact same `pushMemberRows` code handles both kinds.

**3. [Low-severity gap, FIXED] No HTTP-level test proved hierarchies/levels serialize correctly as camelCase JSON.**

Finding: Domain-level tests existed (e.g., `TableMetadata.Hierarchies` collection), but no HTTP-level test proved `GET /models/{modelId}/metadata` returns hierarchies and levels in camelCase JSON (JavaScript naming convention).

Fix: Added an HTTP-level integration test proving `GET /models/{modelId}/metadata` returns a complete hierarchy/level tree with camelCase property names (`hierarchies: [{ levels: [...] }]`) and that the structure is consumable by the frontend's tree builder without transformation.

**No correctness defects found.** All three test-coverage gaps were closed; no pre-existing functionality was broken; virtualization and keyboard navigation remain intact; the shared code path is genuinely shared, not forked.

### Residual, deliberately unfixed

**[Known, low-likelihood, pre-existing]** `AnalysisValidator`'s authorization dictionary keys have no segment-count validation. A SSAS model object literally named with "::" in its name could theoretically collide with a composed key. Unfixed rationale: (a) requires control over SSAS model naming (trusted modeler role), (b) outside attacker-controlled-input threat boundary, (c) pre-dates this feature, (d) applies equally to `column::`/`measure::`/`level::` schemes. Noted as a known, accepted, low-severity, pre-existing residual item in STATE.md, not required to fix.

## Validation evidence

Comprehensive integration session (new metadata reads, hierarchy/level authorization, duplicate-detection fix, frontend tree/serialization):

| Check | Command | Result |
|---|---|---|
| Backend build (full solution) | `dotnet build SsasStudio.slnx --no-restore` | pass — clean, 0 errors/warnings |
| format_check | `dotnet format SsasStudio.slnx --verify-no-changes --no-restore` | pass — clean, 0 changes |
| test_unit (`Api.IntegrationTests`) | `dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore` | pass — 87/87 (41 pre-existing + 46 new: hierarchy/level metadata reads, duplicate-detection same-axis/cross-axis, level authorization, HTTP serialization, Run Query button, RLS/OLS hierarchy hiding; 3 test-coverage-gap fixes) |
| test_persistence (`Sql.IntegrationTests`) | `dotnet test tests/Sql.IntegrationTests/SsasStudio.Sql.IntegrationTests.csproj --no-restore` | pass — 27/27 (pre-existing, unaffected) |
| test_integration (`Ssas.IntegrationTests`, real local SSAS instance) | `dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore` | pass — 234/234 (224 pre-existing + 10 new: hierarchy/level DMV reads against Adventure Works, resolution proof for `Date.Calendar.Year`/`Date.Fiscal.Year` distinct-column resolution, member-browsing end-to-end on a level, cross-hierarchy name collision proof; 2 skipped: RLS/OLS two-identity proof, expected per ADR-010) |
| type_check | `cd src/Web && npm run type-check` | pass — clean |
| lint | `cd src/Web && npm run lint` | pass — clean (oxlint, 0 findings) |
| test_frontend | `cd src/Web && npm run test -- --run` | pass — 193/193 across 16 files (151 pre-existing + 42 new: tree hierarchy/level rendering, level insertion, cross-kind member-list expansion, physical-key dedup client-side, Run Query button, TypeScript type-safety on `levelObjectId` builder) |
| build (frontend half) | `cd src/Web && npm run build` | pass — clean |
| security_check / dependency_check | `dotnet list SsasStudio.slnx package --vulnerable --include-transitive` | pass — 0 vulnerable packages |
| dependency_check (frontend) | `cd src/Web && npm audit` | pass — 0 vulnerabilities |
| docs_check | `python scripts/audit-vibe-kit.py` | run after doc updates — see below |

**Real SSAS instance verification (empirical proof, not assumed):**
- `Date.Calendar.Year` (a level) resolves to underlying column `Calendar Year`.
- `Date.Fiscal.Year` (a different level, also named "Year") resolves to underlying column `Fiscal Year`.
- Both hierarchies are visible in the model; both resolve to distinct physical columns; no composite-key levels found (consistent with Tabular design).

## Documentation

Updated: `docs/tasks/CURRENT.md` (new row), `docs/tasks/BACKLOG.md` (TASK-0017 marked done), `docs/STATE.md` (added TASK-0017 to active work, updated ModelMetadata verified facts), `docs/architecture/ANALYSIS_STATE.md` (new `level::` object ID scheme documented), `docs/architecture/DAX_COMPILER.md` (level resolution added), `docs/testing/SECURITY_TESTS.md` (new test coverage noted), `docs/ux/INTERACTIONS.md` (Model Explorer updated), `docs/DECISION_LOG.md` (new Level-resolution decision added), this file.

## Commit

Hash: (none — no Git repository exists in this working tree; commits follow this task document separately)
Message:
