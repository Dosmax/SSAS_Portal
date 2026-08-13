# TASK-0023 -- Decouple hierarchy levels from hidden physical columns in public metadata

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0023, on the public metadata contract, or on member browsing.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [BACKLOG.md](BACKLOG.md), [TASK-0021-model-defined-semantic-ordering.md](TASK-0021-model-defined-semantic-ordering.md), [TASK-0017-hierarchy-level-browsing-and-run-query.md](TASK-0017-hierarchy-level-browsing-and-run-query.md), [../architecture/SECURITY.md](../architecture/SECURITY.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Slice A implemented and verified against the real model. Slice B not started.
Owner: Unassigned
Risk: high (public contract, member-browsing authorization, saved-analysis compatibility)
Classification: P1 -- pre-existing security/architecture debt, a prerequisite for removing
hidden columns from the wire, AND a user-visible functional gap: half of this model's
hierarchies never reach the Model Explorer.
Acceptance IDs: AC-02 (OLS metadata), AC-05 (filters), AC-12 (save/open)
Created: 2026-08-12
Updated: 2026-08-12

## Problem

A hierarchy level has no visibility flag of its own in Tabular, so this codebase derives one
at read time as `!hierarchy.IsHidden && resolvedColumn.IsVisible`
(`AdomdSsasMetadataService.ReadHierarchiesByTable`). A public semantic concept is therefore
governed by an internal physical one:

```
visible semantic hierarchy level  ->  hidden physical column  ->  level disappears
```

The model authors hide the underlying columns precisely BECAUSE the hierarchy is the
intended way in. Folding that flag into the level inverts their intent.

### Evidence (real model, read-only)

Measured on `IncomeStatementsCube` (`income-statements-cube`) against the running API on
2026-08-12, by reading the metadata endpoint's own response:

- **19 of 86 levels resolve to a hidden column, and all 19 arrive as `isVisible: false`.**
  Zero visible levels resolve to a hidden column.
- The frontend drops them: `metadataIndex.ts` skips a level when `!level.isVisible`.
- **9 of 18 visible hierarchies lose every level and so vanish entirely from the Model
  Explorer** -- the whole `Fiscal Period` family: `All FYs`, `Current Reporting
  Period/Quarter/Year`, `Last Completed Period/Quarter/Year`, `Rolling 13 Periods`,
  `Last Completed Fiscal Period Year`. No hierarchy is partially lost; it is all or nothing.
- **165 of 273 columns are hidden and still serialized** to the browser with
  `isVisible: false`, filtered client-side.

### Correcting the first reading of this evidence

An earlier draft of this file recorded the 19 levels as "visible but resolving to a hidden
column", and concluded that member browsing on them works today by submitting the hidden
column's own identifier. Re-measured against the API, that is wrong in both halves:

- the levels are not visible, they are absent from the explorer;
- and `ColumnAuthorization.Resolve` requires `column.IsVisible`, so a hidden column's
  identifier at `POST /members/search` has always been rejected. Nothing depends on it.

This makes the task simpler in one way and more urgent in another: there is no live member
browsing to preserve on those levels, but users cannot reach any fiscal-period hierarchy at
all. The fix is not only "stop sending hidden columns" -- it is "stop deriving a level's
visibility from its column's".

### Why this is pre-existing, not introduced

Hidden columns were already being sent to the browser with `isVisible: false` and filtered
client-side, and levels were already inheriting their column's visibility, long before
TASK-0021. TASK-0021 introduced the DTO boundary that stops NEW internal properties leaking
automatically, and deliberately kept the legacy fields mapped rather than widen its own
scope. TASK-0021 does not claim to fix this.

## Intended outcome

The browser addresses a level by its own semantic identity and never learns the physical
column:

```
POST /members/search   { objectId: "level::Table::Hierarchy::Level" }
```

The server resolves the level to its authorized underlying column internally -- the same
resolution `AnalysisValidator` already performs for axis fields since TASK-0017.

## Slice A -- done: the levels come back, and browse by their own identity

Shipped together, because either half alone leaves the product worse: restoring the levels
without the authorization change would surface 19 levels whose member picker returns 400.

- `LevelMetadata.IsVisible` is `!hierarchy.IsHidden` alone. OLS still removes a level, by a
  different door: an OLS-restricted column never enters the caller's rowset, so the level's
  resolution fails during the metadata read and it is excluded before visibility is decided.
- `ColumnAuthorization` resolves `level::Table::Hierarchy::Level` server-side to the level's
  own recorded column, without requiring that column to be visible. Authorization is carried
  by the level, reachable only through a visible table and a visible hierarchy.
- `AnalysisObjectId.TryParseLevel` parses the 4-segment form, fail-closed on any other shape.
- The browser dropped `memberSearchObjectId` entirely: a level browses and filters by its own
  ID, so the physical column name is no longer needed client-side for member browsing.

Verified against `income-statements-cube` on 2026-08-13, through the running API:

- 86 of 86 levels and 18 of 18 visible hierarchies now arrive visible, including all 9
  `Fiscal Period` ones (previously 67 and 9).
- `POST /members/search` with `level::Fiscal Period::All FYs::Period` returns members
  (`P02-23`, ...); the same request naming the hidden column directly
  (`column::Fiscal Period::Period`) is still refused with 400.

A second defect fell out of the same change: a context filter on any hierarchy level opened
a member picker that posted the level's ID and was rejected, so filtering by level never
worked. It does now.

## Slice B -- planned scope

- `physicalKey` replaced by a safe opaque or semantic identity that still prevents the
  Level-versus-Column duplicate. It is derived client-side from `level.columnName` today,
  which is the last thing keeping that field on the wire.
- Public DTO drops hidden columns and drops `level.columnName`.
- Consumers to re-check: `metadataIndex`, `MemberPicker`, hierarchy insertion, the crosstab
  context menu, include/exclude filters.
- OLS behavior and metadata cache security partitioning unchanged and re-proven -- in
  particular, a level whose column is OLS-RESTRICTED (absent from the caller's rowset, not
  merely hidden) must still disappear. Hidden and restricted stop being the same thing here,
  so each needs its own test.
- CSV/XLSX unaffected.
- Tests covering the 19 identified level patterns and the 9 hierarchies they belong to.

## Compatibility -- must not silently invalidate saved analyses

No saved analysis can currently hold a hidden-column filter identifier from level browsing:
`ColumnAuthorization.Resolve` rejects hidden columns, so that path never produced one. The
compatibility question is therefore narrower than first recorded, but not empty -- the
task still has to decide deliberately between:

- reading old identifiers while writing the new form;
- migrating persisted records;
- versioning the analysis definition;
- rejecting explicitly with a recoverable message.

Making the 9 hierarchies appear also makes new level identifiers savable for the first time,
so the chosen form is what future saved analyses will carry. Accepting hidden-column
identifiers indefinitely is not acceptable without a documented deprecation path.

## Completion criteria

Only after this task may: hidden columns disappear from the payload; `level.columnName`
disappear; `/members/search` reject physical hidden identifiers; and the frontend operate
purely on semantic level identity.

The user-facing gate is simpler than any of those: every `Fiscal Period` hierarchy is
insertable from the Model Explorer, browsable, and filterable -- with the hidden columns
still absent from the payload.
