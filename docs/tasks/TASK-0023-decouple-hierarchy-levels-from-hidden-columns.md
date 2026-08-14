# TASK-0023 -- Decouple hierarchy levels from hidden physical columns in public metadata

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0023, on the public metadata contract, or on member browsing.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [BACKLOG.md](BACKLOG.md), [TASK-0021-model-defined-semantic-ordering.md](TASK-0021-model-defined-semantic-ordering.md), [TASK-0017-hierarchy-level-browsing-and-run-query.md](TASK-0017-hierarchy-level-browsing-and-run-query.md), [../architecture/SECURITY.md](../architecture/SECURITY.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: ACCEPTED by the PO (2026-08-13).
Owner: Unassigned
Risk: high (public contract, member-browsing authorization, saved-analysis compatibility)
Classification: P1 -- pre-existing security/architecture debt, a prerequisite for removing
hidden columns from the wire, AND a user-visible functional gap: half of this model's
hierarchies never reach the Model Explorer.
Acceptance IDs: AC-02 (OLS metadata), AC-05 (filters), AC-12 (save/open)
Created: 2026-08-12
Updated: 2026-08-13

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

## Slice B -- done: the payload carries only what the caller may use

- `physicalKey` is computed by the server (`PhysicalKeyProtector`) as a keyed hash over
  table and column, with a random per-process key. A bare digest would still be an oracle —
  anyone can hash a guessed name and compare — so the key is what makes it opaque rather
  than merely encoded. A level and its underlying column get the same key, which is the
  whole duplicate guard; nothing persists it.
- The public DTO drops `level.columnName`, and drops `IsVisible` from every type: hidden
  tables, columns, measures, hierarchies and levels are now absent from the payload instead
  of flagged for the browser to filter. The contract's promise became "everything here is
  usable".
- The browser stopped filtering and stopped deriving keys. `ConnectionProof` lost its
  "Visible" column, which had nothing left to show.

Measured on `income-statements-cube`, same request before and after:

| | Slice A | Slice B |
|---|---:|---:|
| Tables | 19 | 13 |
| Columns | 273 | 72 |
| Measures | 117 | 30 |
| Hierarchies / levels | 18 / 86 | 18 / 86 |
| Response size | 186 KB | 85 KB |

No hidden column entry survives. Three hidden column NAMES — `Period`, `Quarter`, `Year` —
still appear in the body, and deliberately so: they are the names of visible fiscal-period
LEVELS that happen to match their own hidden columns. The level's caption is what the model
author meant users to see. Nothing in the payload says a column by that name exists.

### Consumers re-checked

`metadataIndex` (stopped filtering, reads the server's key), `ModelExplorer` and its member
browsing, `MemberPicker` through context filters, hierarchy insertion, the crosstab context
menu, `ConnectionProof`. CSV and XLSX are unaffected: exports run from the query result, not
from the metadata payload.

OLS is unchanged and separately covered. A level whose column is OLS-RESTRICTED — absent
from the caller's rowset, not merely hidden — still disappears, because it fails to resolve
during the metadata read. Hidden and restricted stopped being the same thing, so they are
tested separately.

## Compatibility -- no silent invalidation of saved analyses

Nothing needed migrating. A saved analysis could not hold a hidden-column filter identifier
from level browsing, because `ColumnAuthorization` always rejected hidden columns, so that
path never produced one. Filters saved from a VISIBLE column keep working unchanged: the
`column::` form is still authorized.

What did change is what a level filter saves. Member selections made from a level now key to
`level::Table::Hierarchy::Level` — the identifier `AnalysisValidator` already authorized —
rather than to a physical column the browser had guessed. Since the level path previously
returned 400, no stored analysis carries the old shape, and no deprecation path is owed.

## Acceptance

PO manual validation: PASS. Reported by the PO on 2026-08-13 against the running portal on
the corporate development connection, in their words "validei ... parece estar ok". Recorded
as reported, without inflation -- the visual pass is the PO's, on their screen, and this
project does not claim browser validation it did not perform.

Independently re-checked afterwards through the API against the real model. Two of those
checks failed on the first run and both faults were in the checking script, not the product:
an ordering assertion was written against `Account OCG L1`, which has exactly one member and
therefore proves nothing about ordering, and a second was malformed PowerShell. Re-run
against `Account OCG L2` and corrected, the behavior holds. Recorded because a check that
passes for the wrong reason is worse than one that fails.

Re-checked through the API: the nine `Fiscal Period` hierarchies are present; all 86 levels
carry an opaque `physicalKey`; no `isVisible` and no `columnName` survives anywhere in the
payload; the member picker opens on `All FYs / Period` and its search pages; the hidden column
behind that level is still refused; Include and Exclude on a level produce different results.

## Completion criteria

All four criteria are met: hidden columns are gone from the payload; `level.columnName` is
gone; `/members/search` refuses a hidden column's own identifier while accepting the level's;
and the frontend operates purely on semantic level identity plus an opaque key.

The user-facing gate -- every `Fiscal Period` hierarchy insertable, browsable and filterable
with hidden columns absent -- is met on the corporate model, verified through the running API.
What remains before this closes: the two independent reviews, and the PO's manual pass in the
portal.
