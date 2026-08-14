# TASK-0030 -- The rollup shape follows the subtotals flag

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0030, on totals/subtotals behavior, or on query performance for deep hierarchies.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [BACKLOG.md](BACKLOG.md), [TASK-0018-deterministic-axis-ordering.md](TASK-0018-deterministic-axis-ordering.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md), [../architecture/ANALYSIS_STATE.md](../architecture/ANALYSIS_STATE.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: ACCEPTED by the PO (2026-08-13).
Owner: Unassigned
Risk: high (DAX compiler and result transformer; a wrong rollup silently changes displayed totals)
Classification: P0 -- correctness of a user-facing control plus a large, unnecessary load on SSAS
Acceptance IDs: AC-07 (result fidelity), AC-09 (sort), AC-15 (limits/performance)
Created: 2026-08-13
Updated: 2026-08-13

## Root cause

`SsasDaxCompiler.AppendAxis` decided the rollup from `Totals.Rows`/`Totals.Columns` alone and
never read `Totals.Subtotals`. With a grand total requested it always emitted a rollup per
level:

```dax
ROLLUPADDISSUBTOTAL(c1, "__rowTotal0", c2, "__rowTotal1", ..., c11, "__rowTotal10")
```

That asks SSAS for N+1 granularities. The transformer then dropped the intermediate ones
whenever the user had subtotals switched off, so **turning "Show subtotals" off changed the
displayed result but not the query at all** -- the work was done and thrown away.

Measured on `income-statements-cube`, `Responsibility Hierarchy` (11 levels), Actual + Budget
+ YTD Budget, filtered to FY 2026/27: 19,085 rows returned, of which 16,148 were rollups
nobody would see.

## What the evidence ruled out first

The obvious suspects were measured and are innocent:

| Suspect | Test | Result |
|---|---|---|
| Number of measures | 3 -> 1 | 14.2 s -> 11.2 s. Not the driver |
| Context filter | removed it | 15.4 s, i.e. SLOWER. The filter helps |
| TASK-0021 model sort keys | 5 levels, keys suppressed by explicit label sorts | 2,290 ms vs 2,297 ms. No measurable cost, and the captured DAX emits none for this hierarchy |

Cost tracked the level count alone: 1 / 3 / 5 / 6 / 11 levels took 1.1 / 1.25 / 2.3 / 3.5 /
13 s.

## The totals state matrix

Decided in one place, `AxisRollup.ModeFor`, read by the compiler when it emits flag columns
and by the transformer when it reads them back, so the two cannot disagree.

| Grand Total | Subtotals | Mode | DAX |
|---|---|---|---|
| Off | Off | `None` | plain group-by columns, no flags |
| On | Off | `Grouped` | `ROLLUPADDISSUBTOTAL(ROLLUPGROUP(c1..cN), "__rowTotal0")` |
| On | On | `PerLevel` | unchanged: one rollup and one flag per level |
| Off | On | `PerLevelWithoutGrandTotal` | every field EXCEPT the outermost rolled up: subtotals, no all-blank row |

A single-field axis has nothing grouped beneath it, so it has no intermediate level to
subtotal: with a grand total it is `Grouped`, without one it is `None`. Emitting a subtotal
there would duplicate the detail row.

### Grand Total OFF with Subtotals ON

Originally reported by this task as undefined rather than guessed at. The PO then defined it:
**show the applicable intermediate subtotals, omit the overall grand total.** The two controls
are independent, all four states are real, and neither may silently disable or rewrite the
other's selection.

The grand total is excluded in the PLAN, not hidden by a consumer. The grand total IS the row
where every field is rolled up, so leaving the outermost field out of the rollup means SSAS
never computes it:

```dax
'Table'[L1],
ROLLUPADDISSUBTOTAL('Table'[L2], "__rowTotal1", 'Table'[L3], "__rowTotal2")
```

Every intermediate subtotal still arrives -- those are the rows where the deeper fields are
rolled up -- and the all-blank row cannot appear. One granularity fewer than the full rollup,
and no row is fetched only to be discarded.

Flag columns consequently start at field 1. That made a latent assumption visible: the
transformer read flags by their POSITION in the flag list, which happened to equal the field
index in every previous mode. Here it does not, and reading positionally would have shifted
every flag one field inwards -- an L1 subtotal arriving labelled as an L0 one. Flags now travel
with the field they describe (`QueryPlanColumn.AxisFieldIndex`) and are placed back by it.

## Why the row counts matched, and what it hid

The original probe returned 2,937 rows both with no totals and with the grouped rollup, and
that was recorded at the time as unverified rather than as proof. It was hiding a real defect.

`BuildAxisEntry` sized its flag array to the FIELD count and classified a row as the grand
total when `flags.All(f => f)`. A grouped rollup carries one flag for the whole axis, so the
grand total arrived as `[true, false, ..., false]`: `Any` was true and `All` was false, making
it an intermediate subtotal -- which `FilterSubtotalLevel` then dropped, because dropping
intermediate subtotals is exactly its job. The total was computed by SSAS, sent over the wire,
and silently deleted.

The transformer now reads the flags through the same `AxisRollupMode` the compiler used, and
fills the per-field flags for a grouped total so downstream consumers (indentation, collapse
keys, row-header labels, all of which read `rolledUpFields`) see a row that is rolled up in
every field, which it is.

Five transformer tests fail on the old reading rule; five compiler tests fail on the old
emission rule.

## Semantic gate (real model, read-only)

`income-statements-cube`, 11 levels, 3 measures, FY 2026/27, through the running API.

| Shape | Rows | Leaves | Intermediate subtotals | Grand totals |
|---|---:|---:|---:|---:|
| Subtotals ON | 19,085 | 2,937 | 16,147 | 1 |
| Subtotals OFF (grouped) | 2,938 | 2,937 | 0 | 1 |
| No totals | 2,937 | 2,937 | 0 | 0 |

Leaf rows were hashed as `(values, displayValues, every cell's raw + display + isBlank)`, in
result order:

```
subtotals ON : 2997d0cfa40875b9d4fa764eb63ea425
subtotals OFF: 2997d0cfa40875b9d4fa764eb63ea425
no totals    : 2997d0cfa40875b9d4fa764eb63ea425
```

Identical. Same members, same semantic identity, same raw values, same formatted values, same
order, none lost. The grand total is row 0 in both shapes, all its values are blank, and its
`rolledUpFields` is true for all eleven fields.

Repeated execution is bit-identical: three consecutive runs returned the same 2,938 rows and
the same grand-total doubles.

### One honest discrepancy: the grand total's raw double

| Measure | Subtotals ON | Subtotals OFF | Display |
|---|---:|---:|---|
| Actual | -446035894.1790002584 | -446035894.1789996028 | `(446,035,894)` both |
| Budget | -0.0000017080 | -0.0000068432 | `(0)` both |
| YTD Budget | -0.0000141971 | -0.0000141971 | identical |

The displayed value is identical for all three. The raw doubles differ by 6.6 ULP relative on
Actual, and by 5e-06 absolute on Budget -- a measure whose true value is zero, so the residue
is accumulated rounding noise either way.

Cause: floating-point addition is not associative, and SSAS aggregates a grouped rollup in a
different order than the top granularity of a per-level rollup. The leaves are provably
bit-identical (they are inside the hash above), so the same inputs summed differently are
producing different last bits. This is not introduced by this change and cannot be fixed in
this codebase; the only alternative is to keep asking for the eleven granularities this task
exists to stop requesting.

## Scenario matrix (all through the running API)

Every case returned exactly one grand total, zero intermediate subtotals, and the grand total
first:

1, 3, 5, 6 and 11 levels; one and three measures; Rows only; Columns only; Rows and Columns
simultaneously; label sort ASC and DESC; measure sort ASC and DESC; model-defined sort
(`Account OCG Hierarchy`, which really does declare a Sort By Column); with and without a
Context Filter; Top 10 and Bottom 10 by Actual; blank suppression; zero suppression; no
suppression.

Subtotals ON was re-checked in the same run and is unchanged: 3 levels gave 341 rows = 290
leaves + 50 subtotals + 1 grand total, and Rows+Columns gave 50 column members with 8 column
subtotals.

Exports were produced end to end from the real model:

| Export | Bytes | Lines | Shape |
|---|---:|---:|---|
| CSV, subtotals off | 28,398 | 292 | header + grand total + 290 leaves |
| CSV, subtotals on | 32,264 | 342 | header + grand total + 50 subtotals + 290 leaves |
| XLSX, subtotals off | 21,794 | | |
| XLSX, subtotals on | 24,266 | | |

The CSV's first data row is `Grand Total,Grand Total,Grand Total,"(446,035,894)",(0)` in both,
and the subtotal rows labelled `Total` appear only in the subtotals-on file.

Compact vs Tabular, expand/collapse and Auto-run are client-side over an unchanged payload
shape, and are covered by the frontend suite (365 tests, all passing) rather than re-proven
here. Collapse specifically depends on subtotal rows existing, which
[../architecture/ANALYSIS_STATE.md](../architecture/ANALYSIS_STATE.md) already states and
which this change does not alter: toggling `totals.subtotals` clears drill state.

## Benchmarks

Cold plus three warm runs. "rest" is API wall clock minus SSAS execution -- transformation,
serialization and transport together, since the transformer is not separately instrumented.

| Shape | Run | API ms | SSAS ms | rest ms | Rows | Leaves | Total rows |
|---|---|---:|---:|---:|---:|---:|---:|
| Grand total, no subtotals (BEFORE) | warm | 11,135-11,618 | ~9,800 | | 19,085 | 2,937 | 16,148 |
| Grand total, no subtotals (AFTER) | cold | 2,537 | 1,527 | 1,010 | 2,938 | 2,937 | 1 |
| | warm 1-3 | 2,670-2,989 | 1,628-1,904 | 1,042-1,121 | 2,938 | 2,937 | 1 |
| Subtotals legitimately ON | cold | 20,320 | 17,491 | 2,829 | 19,085 | 2,937 | 16,148 |
| | warm 1-3 | 13,006-14,259 | 9,899-11,054 | 2,727-3,267 | 19,085 | 2,937 | 16,148 |
| No totals at all | cold | 3,133 | 1,436 | 1,697 | 2,937 | 2,937 | 0 |
| | warm 1-3 | 2,477-3,042 | 1,474-1,836 | 978-1,206 | 2,937 | 2,937 | 0 |

Roughly a 4x improvement end to end and 6x in SSAS, for a semantically identical result set
plus the grand total that was previously being discarded.

## Deliberately out of scope

The legitimate cost of eleven subtotals when the user actually wants them: 13-20 seconds is
still poor, and nothing here improves it. That is SSAS computing twelve granularities over
three measures, and the remedies are model-side or product-side, not compiler-side. Recorded
separately as TASK-0031 (on-demand execution per expanded branch, parent-child models, model
aggregations, other strategies for deep hierarchies). The corporate model was not modified.

## Review findings

Two independent reviews ran against `ff45913`.

**Security review: no findings at any severity.** It confirmed the authorized field set, the
filter/context boundary, the RLS enforcement point and the logging surface are all provably
unchanged: `ROLLUPGROUP` wraps the same quoted references the per-level rollup already named,
`TREATAS` and the Top/Bottom `DEFINE` block never read the rollup mode, and
`Array.Fill(flags, true)` runs only inside `if (isGrandTotal)`, where `isGrandTotal` comes
from SSAS's own flag rather than from value nullness — so a genuine `(Blank)` member is never
promoted to a total.

One non-blocking recommendation stands open and CANNOT be closed here: the real-model proof
above used an unrestricted identity, so RLS combined with a grouped rollup is argued from
SSAS semantics rather than evidenced. Doing that needs two controlled Windows identities in
different SSAS roles — the ADR-010 blocker. Recorded as a coverage gap, not a defect.

**Code review: one High, one Low, plus coverage gaps. All fixed.**

The High was real and is the kind of bug this task could easily have shipped. In grouped mode
`SubtotalFlagKey` returned the axis flag only for field index 0. The default ordering loop
starts at 0, so it looked equivalent — but an explicit LABEL sort asks for one specific
field's key, and a sort on a deeper field therefore got no structural key at all. Under DESC
the grand total's blank value sorts LAST, burying it beneath every row it summarizes; under
ASC it survived by luck and tied with any genuine `(Blank)` member on the sorted field, which
is precisely the non-deterministic tie TASK-0018 exists to prevent.

The flag describes the whole axis, so it is now returned for every field index; `AddKey`
already dedups by expression, so answering the same thing every time costs nothing. Two tests
reproduce the defect and fail without the fix. Verified against the real model afterwards: a
label sort on `Responsibility L3`, both ASC and DESC, puts the grand total at row 0.

The Low was this task's own stale documentation — the transformer's class comment still said
"the compiler always requests SSAS's full hierarchical rollup when totals are on", which this
change made false. Rewritten to describe the three modes, including that grouped mode is the
one place the transformer adds structure rather than only filtering.

Three coverage gaps the review named are now tested: blank suppression, zero suppression and
axis truncation, each alongside a grouped rollup, each asserting the grand total survives.

`docs/architecture/DAX_COMPILER.md` "Totals/subtotals" now carries the state matrix.

## The fourth state, verified (real model)

`income-statements-cube`, `Responsibility Hierarchy` 3 levels, 3 measures, FY 2026/27:

| State | Rows | Leaves | Subtotals | Grand totals |
|---|---:|---:|---:|---:|
| GT off / Sub off | 290 | 290 | 0 | 0 |
| GT on / Sub off | 291 | 290 | 0 | 1 |
| GT on / Sub on | 341 | 290 | 50 | 1 |
| **GT off / Sub on** | **340** | **290** | **50** | **0** |

The leaf-row hash -- `(values, displayValues, every cell's raw + display + isBlank)` in order --
is **identical across all four states**: `9494fb9efd409c371b7c54be5acee3f8`. The subtotal set
is identical between the two subtotals-on states. The fourth state has exactly one row fewer
than the third, and that row is the grand total. No row has every field rolled up.

An L1 subtotal arrives as `rolledUpFields = [false, true, true]` with
`values = ["TOTAL OPERATIONS", null, null]` -- field 0 keeps its value and is not rolled up,
which is what distinguishes it from a grand total and from a genuine `(Blank)` member.

Independence per axis, sorts and shapes, all in the same run:

| Case | Rows | Leaves | Row subtotals | Row GT | Cols | Col subtotals | Col GT |
|---|---:|---:|---:|---:|---:|---:|---:|
| Columns only | 1 | 1 | 0 | 0 | 49 | 8 | 0 |
| Rows + Columns | 340 | 290 | 50 | 0 | 49 | 8 | 0 |
| Rows GT on, Columns GT off | 341 | 290 | 50 | 1 | 49 | 8 | 0 |
| Single-level axis | 1 | 1 | 0 | 0 | 1 | 0 | 0 |
| 11 levels | 19,084 | 2,937 | 16,147 | 0 | 1 | 0 | 0 |
| One measure | 340 | 290 | 50 | 0 | 1 | 0 | 0 |
| Label sort L3 ASC / DESC | 340 | 290 | 50 | 0 | | | |
| Measure sort ASC / DESC | 340 | 290 | 50 | 0 | | | |

Exports carry the same rows -- the exclusion is server-side, so no consumer hides anything:

| CSV | Lines | Grand total rows | Subtotal rows |
|---|---:|---:|---:|
| GT off / Sub off | 291 | 0 | 0 |
| GT on / Sub off | 292 | 1 | 0 |
| GT on / Sub on | 342 | 1 | 50 |
| GT off / Sub on | 341 | 0 | 50 |

XLSX for the fourth state: 24,200 bytes, produced end to end.

A saved analysis stored in the fourth state reopens with `rows=false, subtotals=true` -- the
user's selection is neither altered nor silently disabled -- and re-runs to 340 rows, 50
subtotals, 0 grand totals.

### Performance of this combination

The fourth state costs what the third state costs minus one granularity: 1,203 ms against
1,339 ms at 3 levels, and 12,212 ms against ~13,000 ms at 11 levels. That is expected and is
not an improvement to claim -- asking for eleven levels of subtotals is inherently expensive,
which is what TASK-0031 exists for. What matters here is that it costs no MORE than the state
it derives from, and that no row is fetched to be thrown away.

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

Re-checked through the API: the four states return 290 / 291 / 341 / 340 rows with 0 / 1 / 1 /
0 grand totals and 0 / 0 / 50 / 50 intermediate subtotals, and the leaf set is identical
across all four. Eleven levels with subtotals off runs in 2.5-2.6 s for 2,938 rows with the
grand total first; with subtotals on, 11.7 s for 19,085 rows.

## Completion criteria

Met: `Totals.Subtotals` participates in compilation; subtotals off yields only a grand total;
subtotals on is unchanged; totals off yields no rollup; Rows and Columns share one rule; the
leaf set, its order and the exports are provably unchanged.

Nothing outstanding on this task.

The RLS-restricted verification does NOT hold this task open. It is evidence that cannot be
produced in any environment available today -- it needs two controlled Windows identities in
different SSAS roles, the ADR-010 blocker -- so it is carried at the production gate rather
than here, where it would sit indefinitely as an unmet criterion for work that is finished.
See [../project/ROADMAP.md](../project/ROADMAP.md), Milestone P0.

It is recorded as unexecuted, not as satisfied: the grouped and no-grand-total shapes are
argued safe from SSAS semantics and from a leaf-set proof taken under an unrestricted
identity, and that argument stands until someone runs it under a restricted one.
