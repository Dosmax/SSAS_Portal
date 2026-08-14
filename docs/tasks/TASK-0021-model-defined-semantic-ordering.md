# TASK-0021 -- Honor SSAS Sort By Column metadata

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0021 or on how default axis ordering picks its key.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [BACKLOG.md](BACKLOG.md), [TASK-0018-deterministic-axis-ordering.md](TASK-0018-deterministic-axis-ordering.md), [TASK-0022-hierarchy-aware-nested-measure-sorting.md](TASK-0022-hierarchy-aware-nested-measure-sorting.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md), [../architecture/SECURITY.md](../architecture/SECURITY.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: ACCEPTED by the PO (2026-08-13).
Owner: Unassigned
Risk: high (`.vibe/risk-policy.yaml`: "DAX compiler or literal serialization"; also touches the metadata contract and OLS behavior)
Acceptance IDs: AC-02 (OLS metadata), AC-07 (result fidelity), AC-09 (sort)
Created: 2026-08-12
Updated: 2026-08-12

## Problem

TASK-0018 made default ordering deterministic; it did not make it semantically correct.
A field whose captions are not alphabetically meaningful -- month names, fiscal periods,
account codes with display captions -- currently orders alphabetically. The model author
already declared the right order via Sort By Column; the application ignores it.

## Discovery (read-only, corporate development server)

Measured against `SQDBSOPUS001` / `IncomeStatementsCube` by querying
`$SYSTEM.TMSCHEMA_COLUMNS` directly. Every question the task brief asked, answered from the
real model rather than assumed:

| Question | Answer |
|---|---|
| Field carrying the relation | `SortByColumnID` on `TMSCHEMA_COLUMNS`, pointing at another column's `ID` |
| Columns defining one | 40 of 293 |
| Cross-table relations | **0 of 40** -- every sort target lives in the same table as its display column |
| Chains (A sorted by B, B sorted by C) | **0** -- no target itself declares a sort column, so no recursion is needed |
| Cycles / unresolved / self-references | **0 / 0 / 0** |
| Target data types | **All 40 are TOM data type 6 (Int64)** -- no mixed-type handling needed for this model |
| Visible display columns with a sort target | 35 of 40 |
| ...whose target is hidden | **35 of 35** |

The remaining 5 are hidden display columns (helper keys such as `PeriodKey`), which the
Model Explorer already never shows.

Fields this task must cover, confirmed present with a target:

```
Account OCG L1..L5, Account OCG   ->  Account_OCG_L*_Sort / Account_OCG_BK_Sort
Department                        ->  Department_BK_Sort
Fund                              ->  Fund_BK_Sort
Period                            ->  FiscalKey
```

`TMSCHEMA_COLUMNS` also exposes `DisplayFolder`, `Description` and `FormatString`, which
belong to the separate P1 metadata-fidelity slice, NOT to this task.

### What the discovery rules out

The design is far narrower than the brief allowed for: no recursive resolution, no
cross-table joins, no cycle detection, no mixed-type comparison. A single same-table
lookup per column is sufficient, and its absence is the only fallback case.

### Hidden is not the same as OLS-restricted

`IsHidden` is a modeling flag: hidden columns DO come back in `TMSCHEMA_COLUMNS` for an
authorized caller, which is how the 35 targets above were read at all. OLS restriction is
different -- an OLS-restricted column is absent from the rowset entirely for that caller.

That distinction is the whole security design:

- **Hidden target, caller authorized:** resolvable, used for ordering, never exposed as a
  selectable object.
- **OLS-restricted target:** simply not in the caller's own snapshot, so resolution finds
  nothing and the deterministic TASK-0018 fallback applies. No special case, no leak, and
  no way for the caller to learn the column exists.

This must be proven by test, not assumed, because it is the difference between "ordering
respects the model" and "ordering leaks the existence of a restricted column".

## Planned contract

Server-internal: `ColumnMetadata` gains the resolved sort-target column name, used only by
the validator and compiler.

Client-facing: a visible field learns only that model ordering exists --

```
hasModelSort: true
```

-- and never the physical target name. The client cannot select it, filter on it, browse
its members, or submit it as an axis field, because it never receives an identifier for it.

Precedence, unchanged from the brief:

1. explicit user sort (label or measure);
2. hierarchy-aware structural ordering (TASK-0018 flags, TASK-0022 level keys);
3. model-defined Sort By Column;
4. displayed field value;
5. stable semantic fallback.

## Planned compiler behavior

For the default order, the ordering expression for a level becomes its sort-target column
instead of its display column, keeping everything else from TASK-0018/0022 intact:

```
IsSubtotal0 DESC, modelSortKey0 ASC, displayValue0 ASC, IsSubtotal1 DESC, ...
```

The sort target is a group-by-adjacent column, not an aggregate, so it does not need the
`AddSortKeyColumn` measure machinery. Whether it must be projected as an extension column
or can be referenced directly in `ORDER BY` has to be settled against the real engine
before implementation -- `SUMMARIZECOLUMNS` can only order by something it returns or
groups by.

**Blank-row guard applies.** TASK-0022 proved that a non-blank auxiliary column changes
which rows `SUMMARIZECOLUMNS` returns (73 vs 53 rows). If the sort target ends up projected
as an extension column, it must reuse the existing guard rather than inventing a second
mechanism, and row-count parity must be proven before and after.

## DAX shape: decided by measurement, not assumption

All three candidate shapes were run against the real engine on the same analysis
(`Account OCG L1 / L2`, measure `Actual`, rollups on). The baseline -- the shape the
compiler emits today -- returns 9 rows.

| Shape | Rows | Cardinality gate |
|---|---|---|
| Baseline (no model sort) | 9 | reference |
| **A** -- sort columns added to `ROLLUPADDISSUBTOTAL` | **17** | **FAILS** |
| **B** -- `CALCULATE(MAX(sortTarget))` extension column | 9 | passes |
| **B + blank guard** | 9 | passes |

**Option A is rejected on evidence.** Adding the sort column to the grouping turns the
helper into a new semantic level: 17 rows against 9, because each display member now
splits by its sort key. That is exactly the outcome the task said to reject, and it would
also surface the hidden column in the result and change the axis contract.

**Option B is selected.** The key is projected as an extension column, not grouped by, so
the row set is unchanged. The blank guard from TASK-0022 is applied for the same reason it
exists there -- a non-blank auxiliary column can resurrect rows -- and row count stays 9
with it in place.

The ordering demonstrably changes to the model order rather than the alphabetical one:

```
baseline : ALL ACCOUNTS / AMORTIZED REVENUE, then CAPITAL AMORTIZATION   (alphabetical)
option B : ALL ACCOUNTS / REVENUE (key 1), then EXPENDITURE (key 2)      (model order)
```

Two properties confirmed while measuring, both load-bearing:

- For a DETAIL row the key is that member's own sort value, because display and sort
  column are functionally dependent inside the row's group context.
- For a ROLLUP row the key is the MAX across the rolled-up set, which is meaningless as an
  ordering value -- and harmless, because `IsSubtotal DESC` already places rollups ahead of
  their own branch before the key is ever consulted.

**Option C was not needed:** Option B is already server-side, leaves the target hidden,
keeps grid and exports on one pipeline, and preserves cardinality. Nothing smaller was
available that also satisfied the gate.

## Implementation status

IMPLEMENTED, pending the PO's manual validation. Option B, as decided above.

### What was built

| Layer | Change |
|---|---|
| Metadata read | `TMSCHEMA_COLUMNS.SortByColumnID` selected; `SortByColumnResolver` resolves it in a second pass over the finished rowset |
| Domain | `ColumnMetadata.SortByColumnName` -- internal only, never mapped to the response |
| Public contract | `Api/Contracts/Metadata/*` plus a hand-written mapper, so an internal property cannot reach the wire by default |
| Validator | The relation is carried onto `ResolvedFieldItem`, for a direct column and for a level via its underlying column |
| Compiler | `AddModelSortKeyColumn` projects `IF(<every measure blank>, BLANK(), CALCULATE(MAX(target)))` and orders by it after the level's `IsSubtotal` flag, before the caption |

Precedence, unchanged from TASK-0018/0022: structural flag, then any explicit sort the user
asked for, then the model key, then the caption as the final tie-breaker. A field covered by
an explicit label or measure sort gets no model key at all.

### Fail-closed resolution

A relation is recorded only when the target is present in the caller's own rowset and in the
same table. Absent, cross-table and self-referencing targets all resolve to null, and null is
also what "the model declares nothing" produces -- one outcome, four causes, no way to tell
them apart. That is what keeps an OLS-restricted target from being detectable, since OLS
removes it from the rowset entirely.

`SortByColumnResolver` was extracted from `AdomdSsasMetadataService` for exactly this reason:
the claim is a security claim, so it had to be testable without a live server.

### Tests

| Suite | Added | Covers |
|---|---|---|
| `SsasDaxCompilerTests` | 6 | Key before caption; no key when none is declared; the all-measures blank guard; explicit sort overriding the model order; the structural flag staying ahead; rows/columns symmetry |
| `SortByColumnResolverTests` | 8 | Same-table resolution in both views; the target itself gaining nothing; absent, cross-table and self-referencing targets; all four causes proven equal; many relations in one table; a chained relation resolving one hop |
| `AnalysisValidatorTests` | 6 | Column and level paths; no relation carried when none exists; a same-named column in another table not borrowing one; a level whose column is missing; the target itself still not insertable |
| `ModelsAndConnectionsEndpointTests` | 1 | The response body carries no relation, asserted on the raw JSON and on the column's whole property set |

Automated results, this machine, 2026-08-12: `Api.IntegrationTests` 88/88 PASS;
`Ssas.IntegrationTests` 249/249 PASS with 2 skipped and 24 BLOCKED (the `RequiresSsas`
suite needs a local Adventure Works instance, which this machine does not host);
`Sql.IntegrationTests` 27/27 PASS; frontend 365/365 PASS.

### Review findings acted on

Two independent reviews ran against the working tree. Neither found a Critical or High
issue. What was changed in response:

- The per-table list was patched by record equality (`List.IndexOf`), which silently
  depended on Tabular's unique-column-name rule and would have desynchronized the two
  metadata views on a miss. Now matched by reference identity, and a miss throws instead of
  skipping quietly.
- Both views are updated after the only step that can fail, so neither can be left
  half-resolved.
- The zero-measure branch emitted an unguarded key. Unreachable today -- `AnalysisValidator`
  rejects a measureless analysis -- but it would have reintroduced the exact row-elimination
  this design exists to avoid, so it now throws rather than compiling.
- The resolver had no test at all; that is what the 8 new resolver tests close.

### Deliberately not in scope

Hidden columns still reach the browser, and hierarchy levels still inherit their column's
visibility. Both predate this task; the second turns out to cost far more than first
recorded. Measured and rewritten in
[TASK-0023-decouple-hierarchy-levels-from-hidden-columns.md](TASK-0023-decouple-hierarchy-levels-from-hidden-columns.md).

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

Re-checked: `Account OCG L2` returns `(Blank) | REVENUE | EXPENDITURE | AMORTIZED REVENUE |
CAPITAL AMORTIZATION | GAIN LOSS ON CAP ASS` by default -- the model's order, demonstrably not
alphabetical. An explicit label sort ASC reorders it alphabetically, DESC is its exact
reverse, the Grand Total stays first in both, and a measure sort DESC really orders by the
measure. Two consecutive runs return the identical sequence.

### Still outstanding

The PO's manual validation against the running portal, and the 100,000-member benchmark,
which no environment here has yet exercised.
