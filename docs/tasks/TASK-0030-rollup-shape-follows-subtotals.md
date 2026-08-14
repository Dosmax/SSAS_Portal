# TASK-0030 -- The rollup shape follows the subtotals flag

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0030, on totals/subtotals behavior, or on query performance for deep hierarchies.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [BACKLOG.md](BACKLOG.md), [TASK-0018-deterministic-axis-ordering.md](TASK-0018-deterministic-axis-ordering.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md), [../architecture/ANALYSIS_STATE.md](../architecture/ANALYSIS_STATE.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Implemented, verified against the real model, both independent reviews closed. Awaiting the PO's manual pass and the decision on Grand Total OFF / Subtotals ON.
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
| Off | On | `None` | **reported, not decided** -- see below |

A single-field axis is always `Grouped`: its only rollup IS the grand total, so both modes
emit byte-identical DAX and one code path is better than two.

### Grand Total OFF with Subtotals ON: reported, not decided

The UI can express this state -- "Row totals" and "Show subtotals" are independent
checkboxes -- and the product has never defined what it should mean. Today it produces no
rollup at all, so the subtotals checkbox is silently inert.

This task deliberately does NOT change that. Producing per-level rollups and then dropping
the grand-total row would be a new product decision about what a subtotal is without a total,
not a bug fix, and it would land inside a change whose whole point is that the displayed
result must not move. `AxisRollupTests` pins the current behavior so a future decision is
deliberate.

**Decision needed from the PO:** either define the state, or make the UI stop offering it.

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

## Completion criteria

Met: `Totals.Subtotals` participates in compilation; subtotals off yields only a grand total;
subtotals on is unchanged; totals off yields no rollup; Rows and Columns share one rule; the
leaf set, its order and the exports are provably unchanged.

Outstanding: the PO's manual pass, the PO's decision on the Grand Total OFF / Subtotals ON
state, and the RLS-restricted verification that needs the ADR-010 two-identity environment.
