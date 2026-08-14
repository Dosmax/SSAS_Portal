# DAX Compiler Contract

> **Purpose:** Define safe, deterministic compilation and crosstab semantics for SSAS Tabular.  
> **Read when:** Any query validation, DAX, totals, sorting, Top N, suppression, or transformation change.  
> **Related:** [ANALYSIS_STATE.md](ANALYSIS_STATE.md), [BACKEND.md](BACKEND.md), [SECURITY.md](SECURITY.md)  
> **Do not auto-load:** Frontend styling and future MDX implementation.

## Input and output

Input: normalized `AnalysisDefinition`, authorized metadata snapshot, adapter capabilities, culture, and operational limits.

Output: `QueryPlan` containing deterministic DAX, expected typed output columns, semantic mappings, total flags, warnings, fingerprint, and estimated shape.

## Compilation stages

1. Resolve every ID from authorized metadata. A Tabular hierarchy Level ID (`level::TableName::HierarchyName::LevelName`, 4 segments) is resolved to its underlying Column before any downstream processing (step 2 onward); from that point on, a Level is `AnalysisObjectKind.Column`. This resolution is performed in `AnalysisValidator.BuildAuthorizedObjects` and is based on the level's `ColumnName` property, empirically verified to be exactly one column per level in Tabular models (natural hierarchies never have composite keys, unlike Multidimensional).
2. Validate object type, model, hierarchy relationships, duplicate rules, typed filter values, and limits. Duplicate-detection compares resolved `(TableName, MemberName)` tuples (introduced TASK-0017 to prevent a Column and a Level resolving to the same physical column from being treated as distinct objects).
3. Normalize state into deterministic order.
4. Quote table/column/measure identifiers using one tested utility. No Level-specific quoting code exists; a resolved Level is an ordinary Column by this stage.
5. Serialize literals by declared model data type.
6. Build group-by fields, filter tables, named measure expressions, total/subtotal flags, ordering, and bounded Top N.
7. Produce stable technical aliases and an expected-reader contract.
8. Hash normalized semantic state plus model version/security-safe inputs for the fingerprint.

## Baseline shape

Use a table-returning `EVALUATE` query. `SUMMARIZECOLUMNS` is the baseline for group-by columns, filters, and named measure expressions. Exact patterns may vary for totals, sorting, or model behavior.

## Filters

- Include/exclude values use typed filter tables.
- Empty “All” emits no filter.
- String escaping is centralized.
- Unknown, hidden, cross-model, or type-incompatible values fail before execution.
- Member captions are never trusted as unique keys.

## Totals/subtotals

Use SSAS/model measure evaluation and explicit total flags such as a `ROLLUPADDISSUBTOTAL` pattern where appropriate. Never sum visible child cells as the default, because ratios, distinct counts, percentages, and semi-additive measures can be incorrect.

The rollup SHAPE follows the whole totals state, not just the axis's own grand-total flag
(TASK-0030). One decision, `AxisRollup.ModeFor`, is read by the compiler when it emits flag
columns and by the result transformer when it reads them back, so the two cannot disagree
about what a flag means:

| Grand Total | Subtotals | Mode | Emitted |
|---|---|---|---|
| Off | Off | `None` | plain group-by columns, no flag columns |
| On | Off | `Grouped` | `ROLLUPADDISSUBTOTAL(ROLLUPGROUP(c1..cN), "__rowTotal0")` — detail rows plus one grand total, ONE flag for the axis |
| On | On | `PerLevel` | one rollup and one flag per field |
| Off | On | `None` | undefined by the product; pinned to today's behavior and reported, not decided |

Asking for a rollup per level when only a grand total will be shown makes SSAS compute N+1
granularities for a result that displays two. Measured on the corporate income statements
model: 19,085 rows of which 16,148 were discarded, 11-15 s against 2.7 s.

A single-field axis is always `Grouped` — its only rollup IS the grand total, so both modes
emit identical DAX.

In `Grouped` mode the axis's single flag is the structural ORDER BY key for EVERY field, not
only the outermost. An explicit label sort names one specific field, and without this a sort
on a deeper field would emit no structural key: under DESC the grand total's blank value
sorts last, burying it beneath the rows it summarizes.

## Sorting and Top/Bottom

- Label sorting orders resolved group-by columns.
- Measure sorting uses a stable named alias.
- MVP Top/Bottom scope is explicitly **overall**, not per-parent.
- Ties and deterministic secondary ordering must be documented/tested.

## Suppression

Distinguish `BLANK`, numeric zero, formatted empty text, and errors. Apply documented row/column suppression after server evaluation without corrupting total semantics.

## Safety and reliability

No user-provided identifier/expression concatenation; timeout and cancellation; row/cell/field/measure limits; no blind retries; sanitized diagnostics; deterministic golden tests; integration comparison with validated SSAS reference queries.
