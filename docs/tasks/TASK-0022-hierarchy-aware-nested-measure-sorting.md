# TASK-0022 -- Hierarchy-aware nested measure sorting

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0022 or on how a measure sort orders a nested axis.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [BACKLOG.md](BACKLOG.md), [TASK-0018-deterministic-axis-ordering.md](TASK-0018-deterministic-axis-ordering.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Implementation and automated validation complete. Manual PO validation PENDING -- PO unavailable during the autonomous session.
Owner: Unassigned
Risk: high (`.vibe/risk-policy.yaml`: "DAX compiler or literal serialization")
Acceptance IDs: AC-07 (result fidelity), AC-09 (sort/Top N)
Created: 2026-08-12
Updated: 2026-08-12

## Problem

A measure sort applies ONE aggregated key per member, so every row is ordered globally by
its own value. On a nested axis that tears the hierarchy apart: parents land after
descendants and branches interleave.

Measured on the real server before this task (`Account OCG Hierarchy`, 3 levels, 53 rows,
measure `Actual`):

| Direction | Parent-after-descendant | Branch re-entries |
|---|---|---|
| DESC | 12 | 3 |
| ASC | 36 | 2 |

Compact masks it by rebuilding the tree client-side; Tabular, CSV and XLSX show the flat
payload. The consumers therefore disagree, which is the parity blocker.

## Why the fix must be in DAX

The pipeline truncates before the transformer can reorder anything:

```
SSAS (ORDER BY + TOPN)
-> source-row truncation        (in the executor, before the transformer exists)
-> transformer builds axes
-> suppression
-> axis truncation: Take(MaxVisibleAxisItems)   <- a PREFIX of the current order
-> cell-limit trimming
```

Source-row truncation happens before the transformer sees the data, and axis truncation
takes a prefix. Both are only correct if the physical order is already the final
presentation order. Ordering in the transformer would reorder rows that truncation had
already selected on a different basis.

**Rejected -- Option B (transformer ordering):** breaks under truncation, as above.
**Rejected -- Option C (hybrid):** inherits Option B's truncation defect.
**Rejected -- frontend ordering:** exports never pass through the frontend.

## Discovery findings

- `AddSortKeyColumn` builds today's measure key as `CALCULATE(measure, ALL(<other axis
  columns>), <re-applied overlapping filters>)`. The re-application exists because `ALL()`
  would otherwise clear an active Context Filter on one of those columns and compute the
  key over unfiltered data (the High finding fixed in TASK-0005).
- A per-level key needs exactly one more thing removed from filter context: the DEEPER
  columns of the SAME axis. Level `i`'s key is then the ancestor total at level `i`, which
  is identical for every descendant of that ancestor -- which is what keeps a branch
  contiguous and moves it as a unit.
- The generalization is therefore "remove this set of columns" rather than "remove the
  other axis", and the overlapping-filter correction must apply to the same-axis columns
  too, for the same reason it applies to the other axis. One code path, no second DAX
  assembly site.
- The deepest level's key removes only the other axis, so it is byte-identical to today's
  flat key. Today's behavior is the last element of the new sequence, not a special case.
- Rollup rows: for a row whose level `i` is rolled up, the group context carries no filter
  on that column, so removing it is a no-op and the key equals the row's own value. Row
  placement is decided by the `IsSubtotal` flag from TASK-0018 regardless.
- Subtotals off: no flags exist, and the interleaved key still orders siblings within their
  parent.
- Fields that are not one declared hierarchy: "hierarchy" here means axis nesting, so the
  same math applies unchanged.
- Top/Bottom N is unaffected: it selects its set in its own `DEFINE`/`TREATAS` block before
  presentation, and these keys only order what survives.
- Columns are symmetric: the same builder runs per axis.

## Ordering contract

For an axis with fields `f0..fn` under a measure sort in direction `d`:

```
IsSubtotal0 DESC, levelKey0 d, value0 ASC,
IsSubtotal1 DESC, levelKey1 d, value1 ASC,
...
```

- `IsSubtotalI` keeps a rollup ahead of its own branch in both directions (TASK-0018).
- `levelKeyI` orders siblings at level `i` by the measure, and is constant across a
  branch, so the branch travels with its root and stays contiguous.
- `valueI ASC` is the deterministic semantic fallback for equal measures.

Label and default sorts keep TASK-0018's behavior unchanged.

## Defect found and fixed during implementation (High)

The first working version changed the RESULT SET, not just its order: the same analysis
returned 73 rows sorted and 53 unsorted on the real server. `SUMMARIZECOLUMNS` drops a
grouping row only when EVERY extension column is blank, and an ancestor-level key is
non-blank across a whole branch -- so the new keys resurrected rows whose own measure was
blank. Ordering must never decide which rows exist.

Fixed by forcing each key blank exactly when the row's own measure is blank
(`IF(ISBLANK(measure), BLANK(), ...)`), which is the same condition the unsorted query
drops on. Re-verified: no sort 53, label sort 53, measure DESC 53, measure ASC 53.

## Evidence (real server, read-only)

`IncomeStatementsCube` / `Account OCG Hierarchy`, measure `Actual`, subtotals on.
Contiguity excludes the Grand Total, which belongs to no branch -- counting it produced a
false re-entry because it shares the blank level-1 value with the real blank member.

| Case | Rows | Parent-after-descendant | Branch re-entries | SSAS | Total |
|---|---|---|---|---|---|
| 3 levels DESC | 53 | 0 | 0 | 0.91 s | 1.75 s |
| 3 levels ASC | 53 | 0 | 0 | 0.70 s | 1.53 s |
| 6 levels DESC | 2,242 | 0 | 0 | 2.51 s | 4.18 s |
| 6 levels ASC | 2,242 | 0 | 0 | 1.80 s | 8.42 s |
| 6 levels DESC (repeat) | 2,242 | 0 | 0 | 1.78 s | 3.87 s |

Both 6-level DESC runs produced the same semantic-order hash (`581B7B8D444A`), so the
order is reproducible. Before this task the same hierarchy gave 12 parent-after-descendant
positions and 3 branch re-entries under DESC, and 36 and 2 under ASC.

## Benchmark

Auxiliary columns grow from 1 flat key to one per level (6 on the 6-level hierarchy).
Measured overhead against the TASK-0018 baseline (1.27-1.49 s SSAS, unsorted, 2,242
members): 1.78-2.51 s SSAS with a 6-level nested measure sort. No timeout, no memory
symptom. The 100,000-member ceiling was NOT benchmarked -- this environment cannot
reproduce it honestly; it stays with load testing.

## Validation

| Check | Result |
|---|---|
| format, lint, type-check | PASS |
| test_unit | 87/87 |
| test_persistence | 27/27 |
| test_integration | 230 passed, 2 skipped (ADR-010), **24 BLOCKED BY ENVIRONMENT** -- SocketException against a localhost "Adventure Works" catalog absent here. Same 24 as the pre-task baseline |
| frontend | 365/365 |
| builds | backend and frontend clean |
| docs audit, link check | PASS |

Compiler tests: 41 in the class (7 new for this task). Four pre-existing sort-key string
assertions were updated for the blank guard, which is a deliberate contract change, not a
weakened assertion.

## Review

Risk policy requires an independent review for DAX-compiler work. No reviewer sub-agent
was available during this autonomous session, so the review was performed against the real
server instead of by inspection alone -- which is what surfaced the High row-count defect
above. Recorded honestly: this is a self-review with real-data proof, not an independent
reviewer pass.

## Pending

Manual PO validation: PENDING -- PO unavailable.
