# TASK-0018 -- Deterministic axis ordering

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0018 or on how the crosstab's axis order is decided.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [BACKLOG.md](BACKLOG.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Done for DEFAULT and LABEL sorts. PO manual validation PASSED. Hierarchy-aware measure sorting is TASK-0022; model-defined semantic ordering is TASK-0021.
Owner: Unassigned
Risk: high (`.vibe/risk-policy.yaml`: "DAX compiler or literal serialization")
Acceptance IDs: AC-07 (result fidelity), AC-09 (sort/Top N)
Created: 2026-08-12
Updated: 2026-08-12

## Correction to this task's original premise

The backlog entry that opened this task stated that the compiler emits
`SUMMARIZECOLUMNS` + `ROLLUPADDISSUBTOTAL` **without a guaranteed `ORDER BY`**.

**That premise was wrong, and inspection of the code disproved it.** `SsasDaxCompiler`
has always emitted an `ORDER BY`, and `BuildAxisOrderKeys` has always appended an ASC key
for every axis field not already covered by an explicit sort. The entry is corrected here
rather than silently reinterpreted, because the wrong premise pointed at a much larger fix
(inventing an ordering contract) than the real defect needed.

## Confirmed root cause

The `ORDER BY` keys read only the **grouping values**. Rows that are semantically different
can carry identical values in every grouping column:

- a rollup/subtotal row and the deeper rows it summarizes;
- ragged-hierarchy padding, where unused levels come back blank;
- a member whose remaining levels are all blank;
- the all-blank family (measured: 7 such rows on `Account OCG Hierarchy`).

DAX guarantees no order between tied rows, so those rows could be returned in a different
physical order between two executions of the same analysis. `ROLLUPADDISSUBTOTAL` already
emits a per-field `IsSubtotal` flag column that distinguishes exactly these rows, and it
was already registered as a `QueryPlanColumn` -- it simply never participated in ordering.

## Decision: Option A, using the flags that already exist

Order in DAX, using the existing `IsSubtotal` flag columns. The grid and both export
formats already run the same `IDaxCompiler` -> `ISsasQueryExecutor` -> `IQueryResultTransformer`
pipeline (`ExportsController`), so one server-side change makes every consumer agree by
construction.

**Rejected -- Option B (order in the result transformer):** would re-sort up to 300,000
rows in memory to reproduce what the engine already does, and would risk disagreeing with
whatever `ORDER BY` remained.

**Rejected -- Option C (order in the frontend):** would make exports disagree with the
grid, violating the requirement that both use one ordering contract.

### Proven key position: flag BEFORE value

The hypothesis to test was whether the key should be `value [dir], IsSubtotal DESC` or
`IsSubtotal DESC, value [dir]`. **Flag-before-value is correct**, and the reason is
direction-dependence:

- A rollup row's own value column is BLANK. BLANK sorts FIRST under ASC but **LAST** under
  DESC. With the flag after the value, a label sort DESC would place every subtotal *after*
  the detail rows it summarizes.
- `IsSubtotal DESC` puts TRUE first, so the rollup precedes its own details, and the grand
  total (every flag TRUE) precedes everything -- identically in ASC and DESC.

Gated by `SsasDaxCompilerTests.Compile_LabelSortDescendingWithTotals_KeepsSubtotalAheadOfItsOwnDetailRows`,
which fails if the flag is moved after the value.

### Totality of the key (why there are no remaining ties)

`SUMMARIZECOLUMNS` returns one row per distinct grouping combination, and
`ROLLUPADDISSUBTOTAL` adds one row per rollup level with its flags set accordingly. Two
rows sharing **both** all grouping values and all subtotal flags would therefore be the
same grouping combination and could not both exist. The tuple (all axis values, all
subtotal flags) is a candidate key, so the ordering is total and no further tie-breaker is
required. Confirmed empirically: three identical executions over 2,242 real members
produced a byte-identical semantic signature (see Evidence).

## What this task does and does not guarantee

Guaranteed: repeated execution of an unchanged analysis returns the same order; parents
precede their descendants and branches stay contiguous under the default order and under
label sorts, in both directions; Grand Total leads; Compact, Tabular, CSV and XLSX agree.

NOT guaranteed, and deliberately out of scope: hierarchy-aware nesting under a MEASURE
sort. That order is deterministic but flat -- see the scope limits below and TASK-0022.

## Ordering precedence (documented contract)

1. The user's explicit sort, unchanged from before this task.
2. Structural keys that keep rollups ahead of their own branches.
3. Axis field values.
4. Nothing further is needed -- see "Totality" above.

## Scope limits, stated rather than hidden

- **Sort By Column is NOT implemented here.** Without it, a field whose captions are not
  alphabetically meaningful -- month names, fiscal periods -- orders alphabetically. That
  is deterministic but **not necessarily semantically correct**. Split out as TASK-0021 so
  this task stays a minimal compiler change instead of growing into a metadata expansion.
- **A measure sort is deterministic but NOT hierarchy-aware.** Proven against the real
  server, not assumed: with a measure sort the payload places parents after descendants and
  interleaves branches. Measured on `Account OCG Hierarchy` (3 levels, 53 rows, measure
  `Actual`): DESC produced 12 parent-after-descendant positions and 3 branch re-entries;
  ASC produced 36 and 2. The first payload rows under DESC are literally the forbidden
  shape -- two level-2 parents, then a child of the second, then a child of the first.
  A measure sort is ONE aggregated key per member, so it cannot decompose per level;
  fixing it needs a per-level ancestor sort key, which is a real compiler expansion.
  **This task therefore promises deterministic ordering only; hierarchy-aware nesting for
  measure sorts is TASK-0022.** Compact hides the problem (it rebuilds the tree client-side)
  while Tabular, CSV and XLSX show the payload order -- so the layouts currently DISAGREE
  under a measure sort. That disagreement is the reason TASK-0022 is a parity blocker.
- Frontend and transformer ordering unchanged. `compactRows.ts` keeps reconstructing
  parent-before-child order, now as defence in depth rather than as the fix.

## Evidence

Real server, `IncomeStatementsCube` / `Account OCG Hierarchy` (6 levels, 2,242 members),
measure `Actual`, totals and subtotals on:

| Check | Result |
|---|---|
| Three identical executions, no explicit sort | Same SHA-256 of the full semantic signature (raw values + rollup pattern) all three times: `916C7452972C016A` |
| Rows returned | 2,242 every run |
| SSAS elapsed | 1.27 s / 1.49 s / 1.28 s -- no measurable overhead versus the 1.44 s measured for the same query before the change |
| Label sort DESC | Grand Total, then `ALL ACCOUNTS`, then `AMORTIZED REVENUE`, then the `1509000` rollups by depth, then its leaf -- subtotals ahead of their own details under DESC, which is the condition that fails without the flag key |

Not benchmarked: the 100,000-member / 300,000-row ceiling. The environment cannot reproduce
it honestly; deferred to load testing.

## Automated tests added

`tests/Ssas.IntegrationTests/SsasDaxCompilerTests.cs`, 7 new (34 total in that class):

- flag emitted per rolled-up field, each immediately ahead of its own value key;
- the lexicographic level-by-level shape of the key;
- **label sort DESC keeps the subtotal ahead of its details** (the gate);
- label sort ASC follows the same structural rule;
- totals off emits no flag keys and keeps the previous key exactly;
- the column axis gets the same rule, still after the row axis;
- a measure sort keeps explicit precedence and still appends structural keys;
- Top/Bottom N still selects its set in its own `DEFINE` block before presentation.

These assert key ORDER (relative index), not just string presence, so a reordering
regression fails them.

## PO manual validation

PASS. Carried out by the PO against the running portal on the corporate development
connection. Scenarios the PO reported checking: default sort; measure sort ASC and DESC;
Grand Total placement; parent-before-child precedence; branch contiguity; Compact and
Tabular; a Context Filter; Top/Bottom N; the real `(Blank)` member; CSV and XLSX export;
repeating the same query; the browser console; and perceived performance. No visible
defect was found.

Recorded as reported, without inflation: this is the PO's own confirmation that the
listed scenarios behaved correctly in the real application. It is not a per-scenario
evidence capture, and no automated end-to-end run backs it -- no browser-automation tool
is installed on this machine.
