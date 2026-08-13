# TASK-0023 -- Decouple hierarchy levels from hidden physical columns in public metadata

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0023, on the public metadata contract, or on member browsing.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [BACKLOG.md](BACKLOG.md), [TASK-0021-model-defined-semantic-ordering.md](TASK-0021-model-defined-semantic-ordering.md), [TASK-0017-hierarchy-level-browsing-and-run-query.md](TASK-0017-hierarchy-level-browsing-and-run-query.md), [../architecture/SECURITY.md](../architecture/SECURITY.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Not started. Raised by TASK-0021 discovery.
Owner: Unassigned
Risk: high (public contract, member-browsing authorization, saved-analysis compatibility)
Classification: P1 -- pre-existing security/architecture debt, and a prerequisite for
removing hidden columns from the wire.
Acceptance IDs: AC-02 (OLS metadata), AC-05 (filters), AC-12 (save/open)
Created: 2026-08-12
Updated: 2026-08-12

## Problem

The browser has to know hidden physical column names in order to browse the members of a
VISIBLE hierarchy level, and to stop the same physical field being placed on an axis twice.
That couples a public semantic concept to an internal physical one:

```
visible semantic hierarchy level  ->  hidden physical column name
```

### Evidence (real model, read-only)

Measured on `IncomeStatementsCube` while investigating TASK-0021:

- **19 of 86 hierarchy levels are visible but resolve to a hidden column.** Examples:
  `All FYs / Year -> Year`, `All FYs / Quarter -> Quarter`, `All FYs / Period -> Period`,
  `Current Reporting Period / Period -> CurrentPeriod`,
  `Current Reporting Quarter / Quarter -> CurrentQTR`.
- The hidden name reaches the browser through **`level.columnName`**, not only through the
  `columns` array, so removing hidden columns from that array does not close the exposure.
- `src/Web/src/state/metadataIndex.ts` uses that name for two things:
  - `physicalKey` -- the TASK-0017 duplicate guard that stops a Level and its underlying
    Column both landing on one axis;
  - `memberSearchObjectId` -- the `column::Table::Column` identifier the client submits to
    `POST /members/search` to browse a level's values.

So blocking hidden columns at `/members/search` today would break member browsing on those
19 levels -- including the fiscal-period levels.

### Why this is pre-existing, not introduced

Hidden columns were already being sent to the browser with `isVisible: false` and filtered
client-side, long before TASK-0021. TASK-0021 introduced the DTO boundary that stops NEW
internal properties leaking automatically, and deliberately kept the legacy fields mapped
because removing them breaks the flows above. TASK-0021 does not claim to fix this.

## Intended outcome

The browser addresses a level by its own semantic identity and never learns the physical
column:

```
POST /members/search   { objectId: "level::Table::Hierarchy::Level" }
```

The server resolves the level to its authorized underlying column internally -- the same
resolution `AnalysisValidator` already performs for axis fields since TASK-0017.

## Planned scope

- `/members/search` accepts `level::...`, authorized server-side as a level.
- Level to underlying-column resolution server-side only.
- `memberSearchObjectId` replaced by the level's own semantic ID.
- `physicalKey` replaced by a safe opaque or semantic identity that still prevents the
  Level-versus-Column duplicate.
- Public DTO drops hidden columns and drops `level.columnName`.
- Consumers to re-check: `metadataIndex`, `MemberPicker`, hierarchy insertion, the crosstab
  context menu, include/exclude filters.
- OLS behavior and metadata cache security partitioning unchanged and re-proven.
- CSV/XLSX unaffected.
- Tests covering the 19 identified level patterns.

## Compatibility -- must not silently invalidate saved analyses

Saved filters can persist `column::Table::HiddenColumn` identifiers created by today's
member browsing. The task must choose deliberately between:

- reading old identifiers while writing the new form;
- migrating persisted records;
- versioning the analysis definition;
- rejecting explicitly with a recoverable message.

Accepting old hidden-column identifiers indefinitely is not acceptable without a documented
deprecation path.

## Completion criteria

Only after this task may: hidden columns disappear from the payload; `level.columnName`
disappear; `/members/search` reject physical hidden identifiers; and the frontend operate
purely on semantic level identity.
