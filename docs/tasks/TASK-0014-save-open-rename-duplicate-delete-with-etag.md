# TASK-0014 -- Save/open/rename/duplicate/delete with ETag

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0014.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md), [../architecture/API_CONTRACTS.md](../architecture/API_CONTRACTS.md), [../architecture/DATA_FLOW.md](../architecture/DATA_FLOW.md), [../architecture/BACKEND.md](../architecture/BACKEND.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: implementation + validation complete; independent security-reviewer/code-reviewer
pass performed in a follow-up session, and all 8 findings from that pass have been fixed
and re-validated -- see "Independent review findings and fixes" below. TASK-0014 is now
fully closed against `.vibe/risk-policy.yaml`'s high-risk requirement.
Owner: Unassigned
Risk: high (new persistence layer, new stored-data authorization/IDOR surface, per
`.vibe/risk-policy.yaml` "new stored data means new authorization-check surface")
Acceptance IDs: AC-12 (new)
Created: 2026-08-03
Updated: 2026-08-03 (independent review findings fixed)

## Objective

Let a user save the current canonical `AnalysisDefinition` under a name, list their own
saved analyses, reopen one (re-authorizing model access), rename it, duplicate it, and
delete it -- with ETag-based optimistic concurrency on update/delete so two people (or two
tabs) editing the same saved analysis do not silently clobber each other (AC-12).

## Scope discovery (before implementation)

- `docs/architecture/API_CONTRACTS.md` already specified the exact endpoint shape (`GET
  /analyses`, `POST /analyses`, `GET/PUT /analyses/{id}`, `POST /analyses/{id}/duplicate`,
  `DELETE /analyses/{id}`) and concurrency rule ("stale update returns 409") since before
  this task; implemented to that existing contract rather than inventing a new one.
- `docs/DECISION_LOG.md` ADR-005 already established "saved analyses store versioned
  semantic state, not DAX or result data" and ADR-009 already anticipated
  `src/Infrastructure.Sql/` as the deferred persistence layer.
- **No persistence code existed anywhere in the repository** (`docs/STATE.md` "Blockers"),
  confirmed by inspection before writing any code.
  `docs/project/TECH_STACK.md` had, however, already named the technology: "Persistence |
  SQL Server". The open blocker was narrower than "which technology" -- it was "target and
  migration strategy" (where the instance is, how schema gets there), which this task
  still leaves partially open (see "Design decisions").
- A saved analysis is the pre-validation authoring `AnalysisDefinition` (semantic object
  IDs, typed filter values, UI-adjacent settings), never the backend `Query.
  ValidatedAnalysis`/`QueryPlan`/DAX -- confirmed against `src/Domain/Query/
  AnalysisDefinition.cs` and ADR-005. Saving performs no fresh SSAS authorization lookup
  (there is nothing to authorize yet); opening re-authorizes only the referenced model id
  cheaply; the existing `POST /queries` -> `IAnalysisValidator` path re-validates every
  object id the moment a reopened analysis is actually run, exactly like any other
  analysis (no new/parallel validation path was created).

## Context required

`docs/architecture/API_CONTRACTS.md` ("Concurrency/versioning", endpoint table),
`docs/architecture/DATA_FLOW.md` ("4. Save/open"), `docs/architecture/SECURITY.md`
("Saved-analysis ownership/sharing is app-level"), `docs/architecture/BACKEND.md`
("Persistence" service list), ADR-005/ADR-009, `.vibe/risk-policy.yaml` (high-risk: "new
stored data means new authorization-check surface"), existing controller/DI/test-double
patterns from TASK-0003/0004 (`QueriesController`, `CustomWebApplicationFactory`).

## Acceptance criteria

- [x] `POST /analyses` saves a named semantic `AnalysisDefinition` for the caller.
- [x] `GET /analyses` lists only the caller's own saved analyses.
- [x] `GET /analyses/{id}` re-authorizes model access and returns the definition, or a
      recoverable `MODEL_OBJECT_CHANGED`/`ANALYSIS_NOT_FOUND`; never another owner's data.
- [x] `PUT /analyses/{id}` with `If-Match` renames/updates; a stale or missing `If-Match`
      returns 409 `ANALYSIS_CONFLICT` with the caller's own current state, never a silent
      overwrite.
- [x] `POST /analyses/{id}/duplicate` creates a personal copy under a new name.
- [x] `DELETE /analyses/{id}` deletes an owned analysis; an optional `If-Match` is honored.
- [x] An id that exists but is owned by a different caller behaves identically to an id
      that does not exist at all, on every one of the above (IDOR resistance) -- proven by
      dedicated two-identity tests at both the service and HTTP layer.
- [x] Frontend: Save, Save As, Open (list with Rename/Duplicate/Delete row actions) wired
      into the workspace toolbar, keyboard-operable, with automated accessibility checks.
- [x] Independent review -- a structured self-review pass was performed first (see
      "Self-review findings and fixes"), and a genuine independent security-reviewer/
      code-reviewer pass was performed in a follow-up session, with all 8 findings fixed
      (see "Independent review findings and fixes").

## Probable files or modules

Backend: `src/Domain/Persistence/SavedAnalysis.cs`, `src/Domain/Persistence/
SavedAnalysisRequests.cs`, `src/Domain/Query/QueryLimits.cs` (+
`MaxSavedDefinitionJsonLength`), `src/Infrastructure.Sql/` (new project:
`Persistence/SavedAnalysisEntity.cs`, `Persistence/SavedAnalysisDbContext.cs`,
`Persistence/SqlPersistenceOptions.cs`, `Persistence/EfSavedAnalysisService.cs`,
`Persistence/Sql/0001_CreateSavedAnalyses.sql`), `src/Api/Analyses/SavedAnalysisDtos.cs`,
`src/Api/Controllers/AnalysesController.cs`, `src/Api/Program.cs`, `src/Api/
appsettings.json`/`appsettings.Development.json`/`appsettings.Example.json`,
`SsasStudio.slnx`.

Tests: `tests/Sql.IntegrationTests/` (new project: `EfSavedAnalysisServiceTests.cs`,
`SavedAnalysisDbContextConcurrencyTests.cs`), `tests/Api.IntegrationTests/
AnalysesControllerTests.cs`, `tests/Api.IntegrationTests/CustomWebApplicationFactory.cs`,
`tests/Api.IntegrationTests/TestAuthHandler.cs`, `tests/Api.IntegrationTests/
TestCallerIdentityAccessor.cs` (new).

Frontend: `src/Web/src/state/historyStore.ts` (+ test), `src/Web/src/api/types.ts`,
`src/Web/src/api/client.ts`, `src/Web/src/features/workspace/NamePromptDialog.tsx` (new,
+ test), `src/Web/src/features/workspace/OpenAnalysisDialog.tsx` (new, + test),
`src/Web/src/features/workspace/AppShell.tsx` (+ test).

## Design decisions

- **Persistence technology: EF Core with the SqlServer provider for production, per
  `docs/project/TECH_STACK.md`.** This was already the stated stack choice, not a new
  decision this task needed to make from scratch; the genuinely open sub-decisions were
  migration tooling and the local test story, both resolved below.
- **No `Microsoft.EntityFrameworkCore.Design` package reference anywhere, and therefore no
  authored EF Core migrations yet.** Confirmed by isolated scratch-project testing during
  this task (`dotnet list package --vulnerable --include-transitive`): at the pinned
  10.0.0 release, `Microsoft.EntityFrameworkCore.Design` pulls a transitive
  `System.Security.Cryptography.Xml` 9.0.0 with several published High-severity
  advisories, while `Microsoft.EntityFrameworkCore.SqlServer` + `Microsoft.
  EntityFrameworkCore.InMemory` alone have zero vulnerable transitive packages. Rather
  than accept a known-vulnerable dependency for tooling-only convenience, real schema is
  provisioned via a hand-written, idempotent script (`src/Infrastructure.Sql/Persistence/
  Sql/0001_CreateSavedAnalyses.sql`) that a DBA/ops owner runs against the target SQL
  Server -- a conservative, easily reversible choice (swap in real EF migrations later,
  the moment a non-vulnerable `Design` release is available, with zero change to the
  DbContext/entity model itself). `dotnet list package --vulnerable --include-transitive`
  against the whole solution after this task confirms zero vulnerable packages introduced.
- **Automated tests use the EF Core InMemory provider, not a live SQL Server.** No SQL
  Server persistence instance is confirmed reachable in this sandbox (unlike the local
  SSAS OLAP instance, which is). `tests/Sql.IntegrationTests` and `tests/
  Api.IntegrationTests` (via `CustomWebApplicationFactory`) both register the real
  `EfSavedAnalysisService` against an InMemory-backed `SavedAnalysisDbContext` -- the same
  "fake only the one boundary that needs a real external system" pattern already used for
  `ISsasQueryExecutor` in `tests/Api.IntegrationTests`.
  **Genuine, verified finding from
  this task:** the InMemory provider does NOT enforce optimistic concurrency tokens the
  way a real relational provider does (`SavedAnalysisDbContextConcurrencyTests.cs` proves
  this empirically -- a stale second writer's `SaveChangesAsync` succeeds instead of
  throwing `DbUpdateConcurrencyException`). Because of this, `EfSavedAnalysisService`'s own
  explicit `If-Match` string comparison (checked before any mutation) is the PRIMARY,
  load-bearing correctness mechanism this test suite actually verifies for AC-12, not a
  redundant belt-and-braces layer over a native check -- see the comments in
  `SavedAnalysisDbContext.cs`/`EfSavedAnalysisService.cs` for the corrected claim (an
  earlier draft of those comments overstated the native check as already-proven
  defense-in-depth before this was actually run and found not to hold for InMemory).
- **ETag is an application-managed `Guid` regenerated on every write** (`ConcurrencyToken`
  on `SavedAnalysisEntity`, mapped `IsConcurrencyToken()`), not a SQL Server native
  ROWVERSION column, so the identical entity/DbContext model works unchanged against both
  the SqlServer (production) and InMemory (test) providers -- InMemory has no rowversion
  equivalent.
- **Ownership is the caller's effective identity name** (`ICallerIdentityAccessor.
  Resolve().Name`), scoped on every single query in `EfSavedAnalysisService` (no method
  resolves a row by id alone) -- see that interface's own doc comment for the IDOR
  contract this enforces two independent times (service layer + controller layer never
  bypasses the service).
- **A missing `If-Match` on `PUT` is treated as an automatic mismatch** (409
  `ANALYSIS_CONFLICT`) rather than a distinct error shape, so every update path is forced
  through "fetch current ETag, then update" without a third stable error code.
- **Open does not re-authorize every individual object id in the saved definition against
  fresh metadata** -- only that the referenced model id still resolves to an authorized
  connection (`docs/architecture/DATA_FLOW.md` "Open re-authorizes model access"). Deeper
  per-object drift (a since-removed/hidden column) is caught the moment the reopened
  analysis is actually run, through the existing, unchanged `POST /queries` ->
  `IAnalysisValidator` path -- a deliberately bounded scope choice (a small vertical slice
  over a broader "diff the whole definition against metadata at open time" feature), not
  an oversight; documented here as the scope boundary.
- **Saving performs no fresh SSAS authorization lookup**, per the task's own framing: the
  only save-time check is that the model id still resolves via `IConnectionCatalog` (reuses
  the existing `MODEL_ACCESS_DENIED` code/behavior, no new code needed).
- **A saved definition has an independent size cap** (`QueryLimits.
  MaxSavedDefinitionJsonLength`, default 200,000 bytes of serialized JSON), found and
  fixed during self-review: unlike a live query, a saved definition is never checked
  against `MaxFieldsPerAxis`/`MaxMeasures`/`MaxSorts` etc. at save time, so without an
  independent bound a caller could otherwise persist an arbitrarily large blob. This is a
  coarse storage/resource-exhaustion safeguard, not a duplicate of the query-time limits.
- **Frontend "rename" is a full `PUT`** (name + analysis + `If-Match` together, matching
  the server contract exactly): `OpenAnalysisDialog`'s rename flow fetches the current
  definition/ETag first so a pure rename never alters the analysis fields.
- **Delete confirmation is an inline "Yes, delete"/"Cancel" row state**, not
  `window.confirm()`, matching this codebase's existing avoidance of native browser
  dialogs elsewhere and keeping the interaction keyboard/screen-reader testable.
- **`loadDefinition` is a new `historyStore.ts` action distinct from `apply`**: opening a
  saved analysis is not an undoable gesture over the previous workspace state, it starts a
  fresh one (empty undo/redo history). Its correct sequencing relative to the existing
  reset-on-modelId-change effect relies on React's documented "effects run in declaration
  order within one commit" guarantee -- documented explicitly in both files' comments
  rather than left implicit, since the ordering is load-bearing for correctness (loading a
  cross-model saved analysis must not be silently wiped by the automatic reset).

## Self-review findings and fixes

No security-reviewer/code-reviewer sub-agent tool was available this session (only
direct file/shell tools, same constraint as TASK-0013's original session). Rather than
skip review as that session was forced to, a structured, adversarial pass was performed
against the same threat lens (IDOR, DAX/SQL injection, authorization bypass, concurrency
correctness, resource exhaustion, accessibility) directly against the diff, and is
reported here with the same rigor as the findings format used in TASK-0004/0005/0013's
actual independent passes -- this is self-assessment, not a substitute for one.

1. **(Medium) No size/complexity bound on a saved definition.** Fixed --
   `QueryLimits.MaxSavedDefinitionJsonLength` + `AnalysesController.
   EnsureDefinitionSizeWithinLimit`, enforced on both `Create` and `Update`. Test added:
   `AnalysesControllerTests.Create_OversizedDefinition_Returns400_InvalidAnalysis`.
2. **(Informational, corrected documentation) The EF Core InMemory provider does not
   enforce concurrency tokens.** An initial draft of `SavedAnalysisDbContextConcurrencyTests.cs`
   assumed (incorrectly) that a second writer's `SaveChangesAsync` would throw
   `DbUpdateConcurrencyException`; running it proved otherwise. Fixed: the test was
   rewritten to assert and document the ACTUAL verified behavior (last-writer-wins under
   InMemory), and the corresponding claims in `SavedAnalysisDbContext.cs`/
   `EfSavedAnalysisService.cs` doc comments were corrected to state that
   `EfSavedAnalysisService`'s own explicit `If-Match` comparison -- not the native
   provider check -- is the mechanism this test suite actually verifies. This is exactly
   the kind of finding an independent reviewer should catch; it was caught here by
   actually running the test rather than assuming the standard EF Core behavior applied
   unchanged to every provider.
3. **(Medium, caught before it shipped) `TestAuthHandler`'s claims identity was silently
   ignored by `ICallerIdentityAccessor`.** `HttpCallerIdentityAccessor` (production code)
   only ever reads a `System.Security.Principal.WindowsIdentity`; `TestAuthHandler`
   deliberately authenticates as a plain, non-Windows `ClaimsIdentity` (documented in its
   own pre-existing comment). The two together meant every test request silently resolved
   to the actual OS process identity regardless of which test "caller" (`CallerName`) was
   configured -- which would have made every ownership/IDOR test in
   `AnalysesControllerTests.cs` pass or fail for the wrong reason (two supposedly distinct
   callers were actually the same one). Caught by the very first run of the two-identity
   tests (they failed with the wrong data visible to the wrong "user"), not assumed to
   work. Fixed: `TestCallerIdentityAccessor` (test-only, registered only in the "Testing"
   environment) reads the authenticated principal's `Name` claim directly; production
   `HttpCallerIdentityAccessor` is completely unchanged.
4. **(Low, accessibility) `OpenAnalysisDialog` had no initial focus management.** Every
   other modal in this codebase (`MemberPicker`, `NamePromptDialog`) auto-focuses a field
   on mount; this one is a list-first dialog with no obvious single field, so it was
   missed initially. Caught by its own Escape-key test failing (Escape only works once
   focus is inside the dialog). Fixed: the dialog container itself now receives focus on
   mount (`tabIndex={-1}` + a mount effect), matching standard modal dialog practice.
5. **(Reviewed, no change) DAX/SQL injection surface.** This task adds zero DAX text
   assembly and zero raw SQL -- `EfSavedAnalysisService` only ever uses EF Core LINQ
   (parameterized automatically) against a JSON-blob-shaped entity. Confirmed by
   inspection; no new identifier/literal interpolation exists anywhere in this diff.
6. **(Reviewed, no change) ETag comparison is not constant-time.** Deliberately: the ETag
   is an opaque concurrency token, not a credential -- ownership (`OwnerId` in every
   query) is checked independently and first, so guessing/timing an ETag grants no access
   to another owner's data.
7. **(Reviewed, no change) `Duplicate` does not re-check model authorization.** It only
   copies an already-owned, already-saved record's existing `ModelId`; the resulting copy
   is re-authorized like any other saved analysis the next time it is opened or queried.
   Consistent with `Create`/`Update` (the only two paths where a caller directly supplies
   a fresh model id).

Test gaps also closed during self-review: two-identity IDOR coverage across all five
mutating/reading operations (`Get`/`Update`/`Duplicate`/`Delete` each have a dedicated
"owned by another user" test, plus `List`), and a dedicated ETag-quoting-tolerance test
(`ETag_ToleratesIfMatchSubmittedWithOrWithoutSurroundingQuotes`).

### Independent review findings and fixes (follow-up session)

The independent security-reviewer and code-reviewer pass flagged as pending above was
performed in a follow-up session. Findings and fixes:

1. **(High, code-reviewer) `Update` never persisted a changed `ModelId`.** The controller
   re-authorized the caller's new `request.Analysis.ModelId` and serialized it into the
   stored `DefinitionJson`, but `ISavedAnalysisService.UpdateAsync`/`EfSavedAnalysisService.
   UpdateAsync` had no `modelId` parameter and never touched `entity.ModelId` -- the stored
   `ModelId` column silently went stale after an update that changed model, corrupting
   `Get`'s own "re-authorize model access on open" check (it validated the STALE column,
   not the analysis's actual current model) and reporting an inconsistent `modelId` between
   `GET /analyses`/`GET /analyses/{id}`'s summary and the deserialized `Analysis.ModelId` in
   the same payload. Fixed: `UpdateAsync` (`src/Domain/Persistence/SavedAnalysis.cs`,
   `src/Infrastructure.Sql/Persistence/EfSavedAnalysisService.cs`) gained an explicit
   `modelId` parameter, set onto `entity.ModelId`; `AnalysesController.Update`
   (`src/Api/Controllers/AnalysesController.cs`) passes `request.Analysis.ModelId!` (already
   validated by `EnsureModelAuthorized` on the preceding line). Tests added:
   `EfSavedAnalysisServiceTests.Update_ToADifferentModelId_PersistsTheNewModelId`
   (`tests/Sql.IntegrationTests/EfSavedAnalysisServiceTests.cs`),
   `AnalysesControllerTests.Update_ToADifferentAuthorizedModelId_PersistsTheNewModelId`
   (`tests/Api.IntegrationTests/AnalysesControllerTests.cs`, using a second authorized
   `FakeConnectionCatalog` entry added for this purpose -- see `TestDoubles.cs`).
2. **(Medium, security-reviewer) No per-owner cap on saved-analysis count.** Neither
   `POST /analyses` (`Create`) nor `POST /analyses/{id}/duplicate` (`Duplicate`) bounded how
   many rows one authenticated owner could create, despite `QueryLimits.
   MaxSavedDefinitionJsonLength` already bounding one definition's size. Fixed: added
   `QueryLimits.MaxSavedAnalysesPerOwner` (default 200, same doc-comment convention as the
   existing limits), a new `ISavedAnalysisService.CountAsync(ownerId, ct)` (backed by
   `_db.SavedAnalyses.CountAsync(e => e.OwnerId == ownerId, ct)`), and
   `AnalysesController.EnsureSavedAnalysesCountWithinLimit`, called before `Create` and
   before `Duplicate` succeed. Reuses `SsasErrorCode.QuerySyntax`/`INVALID_ANALYSIS` (400),
   the same stable code already used for the oversized-definition limit, rather than adding
   a new one -- consistent layering (the check lives in the controller, mirroring where the
   size check lives). Tests added: `CountAsync_OnlyCountsTheCallingOwnersOwnAnalyses`
   (`EfSavedAnalysisServiceTests.cs`),
   `Create_AtPerOwnerLimit_Returns400_AndRejectsTheNextCreate` and
   `Duplicate_AtPerOwnerLimit_Returns400_AndRejectsTheDuplicate`
   (`AnalysesControllerTests.cs`, using a new `CustomWebApplicationFactory.
   MaxSavedAnalysesPerOwnerOverride` so the test does not need to actually create 200 rows).
3. **(Medium, code-reviewer) `DbUpdateConcurrencyException` catch blocks in
   `EfSavedAnalysisService.UpdateAsync`/`DeleteAsync` were untested.** The existing
   `SavedAnalysisDbContextConcurrencyTests.cs` only proved the InMemory provider does NOT
   throw this exception for an ORDINARY conflicting update (last-writer-wins); nothing ever
   drove execution into the catch blocks themselves. Two options from the finding were
   evaluated and rejected before landing on a third:
   - **EF Core Sqlite provider, for a real relational concurrency check.** REJECTED:
     `dotnet add package Microsoft.EntityFrameworkCore.Sqlite --version 10.0.0` against an
     isolated scratch project produces NU1903 -- a High-severity advisory on the transitive
     `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 package
     (https://github.com/advisories/GHSA-2m69-gcr7-jv3q), confirmed via the same
     `dotnet list package --vulnerable --include-transitive` method the original
     implementer used for the EF Core Design exclusion decision. Adding a known-vulnerable
     dependency, even test-only, would contradict that decision.
   - **A genuine multi-threaded race** (start `UpdateAsync` as a background `Task`, delete
     the row from a second `DbContext` once the first context's `FindOwned` query has
     tracked the entity). REJECTED: empirically confirmed both unreliable (the background
     `Task` frequently completed before the "concurrent" delete landed, so the exception
     often never fired) AND unsafe (`DbContext` is not thread-safe -- touching the same
     instance from two threads at once threw `System.InvalidOperationException` in scratch
     testing, not merely flakiness).
   - **Chosen approach: a deterministic, single-threaded `SaveChangesAsync` override.**
     Empirically confirmed (via an isolated scratch console project) that the InMemory
     provider's ONE reachable trigger for `DbUpdateConcurrencyException` is a tracked
     entity whose underlying row has since been deleted (via a *different* `DbContext`
     instance sharing the same InMemory database name) by the time `SaveChangesAsync`
     runs -- not a concurrency-token value mismatch. A small, test-only
     `SavedAnalysisDbContext` subclass overrides `SaveChangesAsync` to inject exactly this
     (a real, committed delete via a separate context) the first time it is called, then
     delegates to `base.SaveChangesAsync`. This requires `SavedAnalysisDbContext`
     (`src/Infrastructure.Sql/Persistence/SavedAnalysisDbContext.cs`) to no longer be
     `sealed` (a one-word, zero-behavior-change production edit -- nothing else subclasses
     it); everything else about the class is unchanged. Tests added: a new deterministic,
     single-threaded (no race) test in `SavedAnalysisDbContextConcurrencyTests.cs`
     (`ModifyingATrackedEntity_AfterItsRowIsDeletedElsewhere_ThrowsDbUpdateConcurrencyException`)
     proving the mechanism itself is real and reachable for InMemory; a new file,
     `tests/Sql.IntegrationTests/EfSavedAnalysisServiceConcurrencyExceptionTests.cs`, drives
     this through the REAL `EfSavedAnalysisService.UpdateAsync`/`DeleteAsync` and asserts
     both map to `ETagMismatch`. In this specific, InMemory-reachable trigger condition the
     row is genuinely gone (a real delete, not merely a changed value), so the re-fetched
     "current" state the catch block returns is honestly `null` -- documented in the test
     file's own header comment as the one difference from a genuine SqlServer conflict
     caused by a modification (where "current" would be non-null), which InMemory cannot be
     made to reproduce.
4. **(Medium, code-reviewer) Two real path gaps in `AnalysesControllerTests.cs`.**
   (a) `DELETE /analyses/{id}` with a stale `If-Match` (expected 409 `ANALYSIS_CONFLICT`)
   had no controller-layer test (only a no-If-Match delete test and a different-owner-404
   test existed there). Fixed: added `Delete_StaleIfMatch_Returns409_AnalysisConflict`,
   mirroring the existing `Update_StaleIfMatch_...` test.
   (b) `GET /analyses/{id}`'s `MODEL_OBJECT_CHANGED` (409) path had zero test coverage
   anywhere, despite being called out as security-relevant in the controller's own doc
   comment -- unreachable via `Create`/`Update` alone, since both re-authorize the
   submitted model id before saving. Fixed: added
   `Get_ModelNoLongerAuthorized_Returns409_ModelObjectChanged`, which saves an analysis
   normally, then rewrites the STORED row's `ModelId` directly (via a `SavedAnalysisDbContext`
   opened against the factory's shared InMemory database name) to an id
   `FakeConnectionCatalog` no longer recognizes -- simulating the connection having since
   been removed from the catalog -- and asserts the `GET` now returns `MODEL_OBJECT_CHANGED`.
5. **(Low-Medium, code-reviewer) Size cap documented/reported as bytes but enforced as
   UTF-16 character count.** `QueryLimits.MaxSavedDefinitionJsonLength`'s doc comment and
   `AnalysesController.EnsureDefinitionSizeWithinLimit`'s error message both say "bytes",
   but the check compared `definitionJson.Length` (UTF-16 code units) -- for non-ASCII
   content the real byte size can run roughly 3x the character count, so the actual
   enforced ceiling was looser than documented. Fixed: the check now compares
   `System.Text.Encoding.UTF8.GetByteCount(definitionJson)` against the limit. Test added:
   `Create_OversizedDefinition_NonAscii_EnforcesByteLimitNotCharacterLength` (90,000 '€'
   characters -- 90,000 UTF-16 code units, comfortably under the 200,000 character-count
   limit, but 270,000 UTF-8 bytes, over the byte limit -- proving the fix rejects content
   the old character-counting check would have silently accepted).
6. **(Low, code-reviewer) Test identity literals contained unintended C# escape
   sequences.** `"TESTHOST\alice"`/`"DOMAIN\alice"` (`\a` = alert/BEL), `"TESTHOST\bob"`/
   `"DOMAIN\bob"` (`\b` = backspace), and `"TESTHOST\test-user"` (`\t` = tab) across
   `AnalysesControllerTests.cs`, `EfSavedAnalysisServiceTests.cs`,
   `SavedAnalysisDbContextConcurrencyTests.cs`, `TestAuthHandler.cs`, and
   `CustomWebApplicationFactory.cs` never actually exercised a real Windows-style
   `DOMAIN\user` identity containing a literal backslash -- exactly the format
   `HttpCallerIdentityAccessor`/`WindowsIdentity.Name` produces in production. (One
   occurrence, in `AnalysesControllerTests.cs`'s oversized-definition test, had already
   decayed into a raw embedded BEL control byte rather than a two-character `\a` escape --
   same underlying bug, worse manifestation.) Tests still passed (each mangled value was
   used consistently within itself), so this was purely a latent authenticity gap, not a
   failing assertion. Fixed: every such literal converted to a verbatim string (e.g.
   `@"TESTHOST\alice"`), via a precise raw-byte search-and-replace across all five files
   (confirmed byte-for-byte afterward) rather than a text-editor find/replace, since the
   embedded control character in the one decayed occurrence would not display or match
   reliably through ordinary text tooling. All affected tests re-run and pass unchanged
   with the corrected (now genuinely backslash-containing) values.
7. **(Low, code-reviewer) Dialog close did not restore focus to the invoking element.**
   `OpenAnalysisDialog.tsx` and `NamePromptDialog.tsx` both correctly moved initial focus
   INTO themselves on mount (per docs/ux/ACCESSIBILITY.md "Escape closes menus/dialogs and
   returns focus to invoker"), but neither captured nor restored the previously-focused
   element on close. Fixed: both now capture `document.activeElement` (as
   `HTMLElement | null`) in the same mount effect that sets initial focus, and restore it
   via that effect's own cleanup -- which runs exactly once, when the dialog unmounts,
   covering every close path (Escape, Cancel/Close button, a successful action that closes
   the dialog) uniformly, since all of them are implemented as the parent unmounting the
   dialog. Tests added in each dialog's own `.test.tsx` (a small harness component with an
   "Invoker" button that conditionally mounts the dialog, mirroring real `AppShell.tsx`
   usage): `NamePromptDialog.test.tsx` ("restores focus to the invoking element on Escape",
   "restores focus to the invoking element on Cancel"); `OpenAnalysisDialog.test.tsx`
   ("restores focus to the invoking element on Escape", "restores focus to the invoking
   element after Close is clicked").
8. **(Low, code-reviewer, test gap) No regression test for ETag refresh across two
   consecutive saves.** `AppShell.tsx`'s `handleSave` correctly refreshes
   `savedAnalysis.eTag` from the response after a successful save (confirmed correct by
   reading the code -- no actual bug), but the existing save-flow test only did a single
   Save-As then a single Save; nothing asserted a SECOND consecutive Save sends the
   refreshed (post-first-save) ETag as `If-Match` rather than reusing the original creation
   ETag. Fixed: extended `AppShell.test.tsx`'s existing "Save (after Save As) updates the
   same saved analysis using its tracked ETag" test with a second consecutive Save,
   asserting the second `updateSavedAnalysis` call's `If-Match` argument is `"etag-2"` (the
   first save's response ETag), not `"etag-1"` (the original creation ETag).

Two Low/informational findings from the same pass were explicitly out of scope and were
NOT touched:
- Verifying `appsettings.Production.json`'s `TrustServerCertificate` setting at actual
  deploy time -- a deployment-time concern, not something this codebase/session can verify.
- Hardening `HttpCallerIdentityAccessor`'s non-`WindowsIdentity` fallback branch to fail
  closed -- a pre-existing, project-level follow-up unrelated to this task's own diff;
  `HttpCallerIdentityAccessor.cs` was not modified.

## Known, documented limitations (not fixed this task)

- `GET /analyses` is unbounded/unpaginated. Scoped to the caller's own data only (not a
  cross-user exposure), but could become a real performance concern at high per-user
  saved-analysis counts. Revisit if it becomes a real product need.
- Renaming an analysis whose referenced model/connection has since been removed from the
  catalog will fail with `MODEL_ACCESS_DENIED`, since `PUT` always re-sends and
  re-authorizes the full `Analysis` body together with `Name` (there is no
  rename-only-without-touching-the-analysis code path). A minor product limitation, not a
  security or data-integrity issue.
- True EF Core migrations remain blocked on the `Microsoft.EntityFrameworkCore.Design`
  dependency vulnerability described above; the hand-written SQL script is the interim
  path. Revisit once a fixed `Design` release is available.
- The deferred two-identity RLS/OLS proof (ADR-010) is unrelated to and unaffected by this
  task; still pending near project end as previously documented.

## Validation evidence

Initial implementation session, commands per `.vibe/commands.yaml` (`test_persistence`
added by this task for the new `tests/Sql.IntegrationTests` project):

| Check | Command | Result |
|---|---|---|
| Backend build (full solution) | `dotnet build SsasStudio.slnx --no-restore` | pass -- clean, 0 errors/warnings |
| format_check | `dotnet format SsasStudio.slnx --verify-no-changes --no-restore` | pass -- clean, 0 changes |
| test_unit (`Api.IntegrationTests`) | `dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore` | pass -- 35/35 (20 pre-existing + 15 new: 14 `AnalysesControllerTests` + 1 oversized-definition) |
| test_persistence (`Sql.IntegrationTests`, new) | `dotnet test tests/Sql.IntegrationTests/SsasStudio.Sql.IntegrationTests.csproj --no-restore` | pass -- 13/13 |
| test_integration (`Ssas.IntegrationTests`, real local SSAS instance) | `dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore` | pass -- 223/225 (2 skipped: `RlsOlsTwoIdentityProofTests`, expected per ADR-010) -- unaffected by this task |
| type_check | `cd src/Web && npm run type-check` | pass -- clean |
| lint | `cd src/Web && npm run lint` | pass -- clean (oxlint, 0 findings) |
| test_frontend | `cd src/Web && npm run test -- --run` | pass -- 144/144 across 15 files (124 pre-existing + 1 historyStore + 7 NamePromptDialog + 9 OpenAnalysisDialog + 3 AppShell) |
| build (frontend half) | `cd src/Web && npm run build` | pass -- clean |
| security_check / dependency_check | `dotnet list SsasStudio.slnx package --vulnerable --include-transitive` | pass -- 0 vulnerable packages across all 7 projects (confirms the EF Core Design exclusion decision) |
| dependency_check (frontend) | `cd src/Web && npm audit` | pass -- 0 vulnerabilities |
| docs_check | `python scripts/audit-vibe-kit.py` | run after doc updates -- see below |

Follow-up session (independent review findings fixed), commands per `.vibe/commands.yaml`:

| Check | Command | Result |
|---|---|---|
| Backend build (full solution) | `dotnet build SsasStudio.slnx --no-restore` | pass -- clean, 0 errors/warnings |
| format_check | `dotnet format SsasStudio.slnx --verify-no-changes --no-restore` | pass -- clean, 0 changes |
| test_unit (`Api.IntegrationTests`) | `dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore` | pass -- 41/41 (35 pre-existing + 6 new: finding 1 model-change test, finding 4(a) stale-delete test, finding 4(b) model-object-changed test, finding 5 non-ASCII byte-limit test, finding 2 Create/Duplicate per-owner-limit tests) |
| test_persistence (`Sql.IntegrationTests`) | `dotnet test tests/Sql.IntegrationTests/SsasStudio.Sql.IntegrationTests.csproj --no-restore` | pass -- 18/18 (14 in `EfSavedAnalysisServiceTests.cs`, 2 in `SavedAnalysisDbContextConcurrencyTests.cs`, 2 in the new `EfSavedAnalysisServiceConcurrencyExceptionTests.cs`) |
| test_integration (`Ssas.IntegrationTests`, real local SSAS instance -- reachable this session) | `dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore` | pass -- 223/225 (2 skipped: `RlsOlsTwoIdentityProofTests`, expected per ADR-010) -- unaffected by this task's diff |
| type_check | `cd src/Web && npm run type-check` | pass -- clean |
| lint | `cd src/Web && npm run lint` | pass -- clean (oxlint, 0 findings) |
| test_frontend | `cd src/Web && npm run test -- --run` | pass -- 148/148 across 15 files (144 pre-existing + 4 new: 2 `NamePromptDialog` focus-return + 2 `OpenAnalysisDialog` focus-return; finding 8's fix extended an existing test rather than adding a new one) |
| build (frontend half) | `cd src/Web && npm run build` | pass -- clean |
| security_check / dependency_check | `dotnet list SsasStudio.slnx package --vulnerable --include-transitive` | pass -- 0 vulnerable packages across all 7 projects (confirms the Sqlite-provider option for finding 3 was correctly rejected and never added) |
| dependency_check (frontend) | `cd src/Web && npm audit` | pass -- 0 vulnerabilities |
| docs_check | `python scripts/audit-vibe-kit.py` | pass -- 85 Markdown files, 8 agents, 11 skills (1 pre-existing, unrelated warning: `docs/STATE.md` is growing) |

Not run: a live end-to-end browser session (no browser-automation tool available in either
session). All evidence above is automated-suite-based. Unlike the initial session, a
reachable local SSAS instance WAS available in the follow-up session, so `test_integration`
actually ran (rather than being reported as blocked) and is included above.

## Documentation

Updated: `docs/STATE.md` (Active work / Next action), `docs/tasks/CURRENT.md` (new row),
`docs/tasks/BACKLOG.md` (TASK-0014 marked done), `docs/architecture/API_CONTRACTS.md`
(added `ANALYSIS_NOT_FOUND`/`ANALYSIS_CONFLICT` to the error contract), `docs/
DECISION_LOG.md` (ADR-014: EF Core SqlServer provider, no Design/migrations, InMemory for
tests), `.vibe/commands.yaml` (`test_persistence` command, added to
`required_for_commit`), this file.

Follow-up session: this file only ("Independent review findings and fixes" section, status
line, acceptance-criteria line, "Validation evidence" follow-up table). Per this session's
own instructions, `docs/STATE.md` and `docs/tasks/CURRENT.md` were deliberately NOT touched
(left for independent re-verification); no other architecture doc needed a change, since
none of the 8 fixes altered a documented API contract, ADR, or UX convention -- they
corrected implementation bugs/test gaps against contracts and conventions that were already
correctly documented.

## Commit

Hash: (none -- no Git repository exists in this working tree; not requested for this task)
Message:
