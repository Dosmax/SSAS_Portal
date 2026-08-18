# TASK-0031 -- Deep hierarchies with subtotals: discovery

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0031, on query performance for deep hierarchies, or on any proposal to load results incrementally.
> **Related:** [README.md](README.md), [BACKLOG.md](BACKLOG.md), [TASK-0030-rollup-shape-follows-subtotals.md](TASK-0030-rollup-shape-follows-subtotals.md), [../architecture/DAX_COMPILER.md](../architecture/DAX_COMPILER.md), [../architecture/ANALYSIS_STATE.md](../architecture/ANALYSIS_STATE.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Discovery complete and REMEASURED on 2026-08-18. No production change made.
Lazy loading remains unapproved for production, pending the PO's decision on the new numbers.
WARNING: every measurement above the "Remeasurement" section was taken with a client that
buffered the response; the "12x" it reported is withdrawn. Read that section first.
Owner: Unassigned
Risk: high if implemented (query lifecycle, result completeness, export consistency)
Classification: P0 follow-up to TASK-0030
Created: 2026-08-13
Updated: 2026-08-18

## The question

TASK-0030 removed the work nobody asked for. With subtotals legitimately ON, an 11-level
hierarchy still takes about 21 seconds server-side. This discovery measures where that time
goes and what each candidate strategy would actually buy, before anyone touches the compiler
again.

## Method

Identical baseline throughout: `income-statements-cube`, `Responsibility Hierarchy`, 11
levels, the three measures `Actual` + `Budget` + `YTD Budget`, filtered to `FY 2026/27`,
blank suppression on. Cold run plus five warm runs per shape.

Timings are split three ways. SSAS execution comes from the executor's own
`elapsedMs`; total server time comes from the API's action duration in the log; **server rest**
is the difference -- result transformation plus JSON serialization, excluding network and
client. Client wall-clock is reported separately where it matters, and is NOT used to
characterize server cost: on a 13 MB payload the PowerShell client alone adds several seconds,
which would have inflated every conclusion here if left in.

Payload size is the raw HTTP body, not a re-serialized object.

## Where the 21 seconds actually go

| Rows returned | SSAS | Total server | Server rest | Payload |
|---:|---:|---:|---:|---:|
| 19,085 (subtotals on) | 11,060 ms | 20,714 ms | **9,654 ms** | **13.3 MB** |
| 3,251 (one branch, subtotals on) | 2,828 ms | 5,295 ms | 2,468 ms | 2.3 MB |
| 2,938 (subtotals off) | 1,602 ms | 3,700 ms | 2,098 ms | 2.4 MB |
| 341 (3 levels) | 532 ms | 1,232 ms | 700 ms | 151 KB |
| 51 (2 levels) | 517 ms | 1,203 ms | 686 ms | 21 KB |
| 2 (1 level) | 430 ms | 1,132 ms | **703 ms** | 1.5 KB |

Two things fall out of this table that no strategy in the brief anticipated.

### Finding 1: every request pays a ~700 ms fixed tax, and it is a bug

Two rows cost the same 703 ms of "server rest" as 341 rows. That is not transformation --
there is nothing to transform. Measured directly, `GET /metadata` alone takes 673-987 ms
against this model.

Every query re-reads the entire model metadata to validate its object IDs.
`QueryLimits.MetadataCacheMinutes` is configured to 15 and **is read by nothing**: there is no
`IMemoryCache`, no cache of any kind, and `AdomdSsasMetadataService` is registered as scoped.
The setting has existed and done nothing.

This dominates the economics of every incremental strategy below. Six queries pay it six
times: in the sequential session measured later, ~4.2 s of 16.1 s is re-reading metadata the
caller already had.

### Finding 2: serializing the big result costs almost as much as computing it

For the monolithic subtotals-on shape, SSAS spends 11.1 s and the application spends a further
9.7 s turning 19,085 rows into 13.3 MB of JSON. Roughly half the wall clock is ours, not the
server's, and no strategy that changes *what we ask SSAS for* addresses it.

## Strategy comparison

All measured through the existing API with no production change. Where a strategy could not
be measured without changing the corporate model, that is stated rather than estimated.

| # | Strategy | First paint | Queries | Rows | Payload | Measured |
|---|---|---:|---:|---:|---:|---|
| 1 | Monolithic, subtotals ON (today) | 20.7 s | 1 | 19,085 | 13.3 MB | yes |
| 2 | Monolithic, subtotals OFF (TASK-0030) | 3.7 s | 1 | 2,938 | 2.4 MB | yes |
| 3 | Only initially visible levels (1/2/3) | **1.13 / 1.20 / 1.23 s** | 1 | 2 / 51 / 341 | 1.5 KB / 21 KB / 151 KB | yes |
| 4 | On-demand branch, subtotals ON | 1.23 s then 1.4-5.6 s per branch | 1 + n | see session | see session | yes |
| 5 | Subtotals only for expanded branches | 1.23 s then 1.3-1.9 s per branch | 1 + n | 552 for a full branch | 443 KB | yes |
| 6 | Sequential smaller queries | 1.65 s | 6 | 5,744 | 4.0 MB | yes |
| 7 | Parallel smaller queries | 1.65 s | 6 | 5,744 | 3.9 MB | yes |
| 8 | Parent-child / flattened column | -- | -- | -- | -- | **no: needs a model change** |
| 9 | Model aggregations | -- | -- | -- | -- | **no: needs a model change** |

### The session that matters

A realistic exploration -- open the analysis at 3 levels, then expand five of the eight
top-level branches to full depth, subtotals on throughout:

| | First paint | Total | Queries | Rows | Payload |
|---|---:|---:|---:|---:|---:|
| Monolithic (today) | 20.7 s | 20.7 s | 1 | 19,085 | 13.3 MB |
| Sequential incremental | **1.65 s** | 16.1 s | 6 | 5,744 | 4.0 MB |
| Parallel incremental | **1.65 s** | 14.4 s | 6 | 5,744 | 3.9 MB |

Per-expansion latency, sequential: `BC CANCER` 5.6 s (3,251 rows), `BCEHS` 3.9 s (1,517),
`BC RENAL` 1.9 s (302), `BC TRANSPLANT` 1.7 s (294), `CARDIAC SERVICES BC` 1.4 s (39).

**Time to first paint improves 12x. Time to finish exploring improves 25%.** That asymmetry is
the whole story: incremental loading buys responsiveness, not throughput.

### Parallelism is capped at 2, by us

The first parallel attempt returned **HTTP 429**. `QueryLimits.MaxConcurrentInteractiveQueriesPerUser`
is 2 and `QueriesController` enforces it per caller (TASK-0016). Re-run within that cap,
parallel saves 1.7 s over sequential -- about 10%. Raising the cap to fan out expansions would
be a deliberate reversal of a hardening decision, and it aims at the smaller half of the
problem.

## The semantic risk, measured rather than argued

Incremental loading produces a partial result. The brief asked how each guarantee would work.
One measurement settles most of it.

A branch query -- 11 levels filtered to `Responsibility L2 = BC CANCER` -- returns **551 leaf
rows whose hash is identical, byte for byte, to those same 551 leaves inside the monolithic
19,085-row result** (`FC8CB3F840188F0F` both ways). Detail rows and their values are safe.

**But that query's Grand Total is `-574,406,044`, where the analysis's real Grand Total is
`-446,035,894`.** A branch query's total is the total OF THAT BRANCH. Anything that takes the
total from a branch response shows the user a number that is confidently, invisibly wrong.

| Guarantee | How it must work | Difficulty |
|---|---|---|
| **Grand Total** | Comes from the initial unfiltered query only, never from a branch response. Measured above: taking it from a branch is off by 29% | Solvable, but it is a trap that must be closed by construction, not by convention |
| **Subtotals** | Each branch response carries its own subtotals correctly; the branch's own top-level subtotal must be reconciled with the placeholder row the collapsed view already shows, or the row appears twice | Solvable |
| **Sorting by label** | Sorts within a branch are fine. A sort across the whole axis cannot be honored while branches are unloaded -- the app does not have the rows to order | **Contract change**: either sorting forces a full load, or sorting is scoped to loaded branches and says so |
| **Sorting by measure** | Worse: TASK-0022's contract is that a branch travels as a unit ordered by its ancestor's total. Ordering top-level branches by measure needs every branch's total, which is exactly what has not been fetched | **Contract change**, or a cheap totals-only pre-query |
| **Top/Bottom N** | Selects across the whole axis by definition. Cannot be computed from a partial result | **Contract change**: Top/Bottom forces a full load |
| **Exports** | CSV and XLSX must be complete. They cannot export what was never fetched | Export must run its own full query, which is what it does today. Cost returns at export time |
| **Saved analyses** | The definition stores semantics, not loaded state. Reopening re-runs the initial query -- consistent | No change |
| **Collapse / re-expand** | Re-expanding a loaded branch must not re-query. Requires a client-side cache keyed by branch, invalidated on any definition change | Solvable; new state to get wrong |
| **Unloaded branch indication** | A branch that is collapsed and a branch that is not yet loaded look identical today. They must not | **UX change**: a distinct affordance, and an accessible name that states it |
| **Authorization per query** | Already true by construction -- every query re-validates every object ID against a freshly fetched, security-scoped snapshot. That is the 700 ms tax | No change, and it must stay true |
| **Cache isolation** | No cache exists, so isolation is trivial today. Any metadata cache added **must** be keyed by the effective identity, or it becomes a cross-user metadata leak | Design constraint, non-negotiable |
| **Cancellation** | Per-query cancellation exists. A session of six queries needs cancellation semantics for the session, not just the request in flight | Solvable |
| **Repeated execution** | Deterministic today. A session assembled from six responses must produce the same order every time, which it will, because each response is individually ordered | No change |
| **Truncation** | Limits apply per query. Six queries each under the limit can assemble a result that exceeds what one query would have been allowed to return | **Contract question**: limits must move to the assembled result, or be documented as per-query |

## Three categories, kept apart

### Application-only optimization -- no contract or UX change

1. **Implement the metadata cache that is already configured.** `MetadataCacheMinutes` exists
   and does nothing. Caching per effective identity removes ~700 ms from every query, every
   member search, every export. It is the single highest-value change in this document and it
   changes nothing a user can see. It is also a prerequisite for any incremental strategy,
   which would otherwise pay the tax once per expansion.
2. **Reduce the cost of large payloads.** 9.7 s of serialization for 13.3 MB. Worth its own
   measurement pass before choosing between a leaner wire shape, streaming, or compression --
   none of which changes what the user gets.

### Contract and experience change

3. **Incremental branch loading.** 12x better first paint, 25% better total. Requires
   resolving sorting, Top/Bottom, truncation and the unloaded-branch affordance above. The
   Grand Total trap is measured and real.

### Corporate model change -- out of bounds here

4. **Parent-child or a flattened key column**, and **model aggregations**. Both were left
   unmeasured on purpose: measuring them means modifying the corporate model, which this
   project may not do. What can be said without measuring: the 11 levels are already a
   flattened parent-child shape (`Responsibility L1..L10` plus a leaf), so the flattening has
   happened -- the cost is in rolling up eleven of them, not in the shape. Model aggregations
   would attack SSAS's 11.1 s directly and nothing else; they would not touch our 9.7 s. Both
   need the model owners, and neither should be assumed cheap.

## Recommendation

**Do the two application-only items first, then re-measure before deciding anything about
incremental loading.**

The reasoning is in the numbers. Of the 20.7 s a user waits today, 11.1 s is SSAS, 9.7 s is
ours, and ~0.7 s of ours is a cache that was configured but never written. Incremental loading
is a large, semantically dangerous change aimed at the first number, while the second number
is nearly as large and can be attacked with no contract change at all.

Concretely:

1. Implement the identity-keyed metadata cache. Small, contained, removes a fixed tax from
   every request in the product.
2. Measure the serialization path properly and act on it.
3. Re-run this baseline. If the monolithic subtotals-on case lands near 11-12 s, incremental
   loading is a responsiveness feature to schedule on its merits. If it is still near 20 s,
   the case for it is much stronger.

If incremental loading is chosen anyway, the smallest honest version is **strategy 3**: open
the analysis at the levels actually visible and load deeper levels per branch. It reached
first paint in 1.2 s. But it must ship with the sorting and Top/Bottom answers settled, not
deferred -- a user who sorts a partially loaded axis and gets a partial ordering, silently,
is worse off than one who waited 20 seconds.

## What was not measured, and why

- Parent-child and model-aggregation strategies: both require modifying the corporate model.
- RLS-restricted behavior of any of this: needs the ADR-010 two-identity environment.
- The frontend's own rendering cost for 19,085 rows: this discovery measured server and wire
  only. If incremental loading is pursued, the client's render cost belongs in the same
  measurement, because a 13 MB payload has to be parsed and laid out too.

## Remeasurement, 2026-08-18 -- everything above this line was measured with a slow client

Commissioned by the PO after TASK-0033 showed the original comparison was contaminated. **The
"12x" this document claimed is withdrawn**, along with the 20.7 s monolithic baseline it was
computed from: that figure was PowerShell's `Invoke-WebRequest` buffering a 13 MB body into a
string while the server blocked on backpressure, not the server's time.

Nothing below is compared against the old numbers. Both arms were re-run from scratch under
identical conditions: the same streaming .NET consumer, a warm metadata cache, five warm runs
per arm, and compression measured both off and on. A per-request correlation id ties each row
to the server's own stage timings rather than to a subtraction.

### The two arms

**A -- monolithic**, the shape shipping today: 11 levels, 3 measures, subtotals ON, one request.

**B -- incremental session**: one request per expansion, drilling from the collapsed root to
the deepest level. Levels 1 and 2 query the whole tree (nothing has been drilled into yet);
from level 3 the user has picked a branch and only that branch is queried.

| | monolithic | incremental |
|---|---:|---:|
| requests | 1 | 11 |
| rows delivered | 19,085 | 2 -> 3,251 per step |
| time to FIRST usable screen | 10,949 ms | **461 ms** |
| time to the SAME end state | **10,949 ms** | 12,499 ms |
| bytes on the wire, uncompressed | 13,620,990 | 7,870,872 |
| bytes on the wire, Brotli | 348,142 | 278,108 |

Per expansion, uncompressed:

| step | levels | rows | wire | total | SSAS |
|---|---:|---:|---:|---:|---:|
| L1 | 1 | 2 | 1,533 | 458 ms | 421 ms |
| L2 | 2 | 51 | 21,295 | 552 ms | 520 ms |
| L3 | 3 | 16 | 7,740 | 488 ms | 455 ms |
| L5 | 5 | 225 | 120,352 | 599 ms | 561 ms |
| L7 | 7 | 1,047 | 658,768 | 1,055 ms | 1,014 ms |
| L9 | 9 | 2,149 | 1,453,126 | 1,713 ms | 1,658 ms |
| L11 | 11 | 3,251 | 2,367,206 | 2,501 ms | 2,438 ms |

### What this actually says

**Incremental loading is 23.7x faster to the first usable screen** -- 461 ms against 10,949 ms
-- and that is the number worth having. It is also larger than the old, wrong 12x, and it means
something narrower: *first screen*, not *the whole job*.

**Incremental loading is slightly SLOWER to reach the same end state**: 12,499 ms against
10,949 ms, a ratio of 0.9x. Eleven requests each pay their own SSAS round trip, and the sum
exceeds one large query. A user who drills all the way down waits marginally longer in total
than one who waited once -- while never staring at a blank screen for eleven seconds.

That is the real trade, and the old figure hid it. Incremental loading is not a way to do less
work; it is a way to stop making the user wait for work they have not asked for yet. Every one
of the eleven steps returns in 0.46-2.5 s, which is the difference between exploring and
waiting.

Compression is orthogonal and applies to both arms: 13.6 MB -> 348 KB monolithic,
7.9 MB -> 278 KB across the session.

### The concurrency limit is a real constraint on any lazy-loading design

`MaxConcurrentInteractiveQueriesPerUser` is 2. Six simultaneous queries from one identity:

```
HTTP 200: 2 of 6
HTTP 429: 4 of 6
```

Eleven sequential expansions are fine. **A UI that expands several branches at once is not** --
it will collect 429s from its own user's other expansions. Any lazy-loading implementation has
to either serialize expansions client-side, queue them, or revisit this limit deliberately. It
is not a detail to discover during implementation.

### Still true, still standing

The prohibition the PO restated is unaffected by any of this: a branch response remains
forbidden as a source of the global Grand Total, global sort, global Top/Bottom, or global
truncation. Those are properties of the whole result and cannot be assembled from parts.

### What remains unmeasured

Browser-side download, parse, state construction and first paint -- still needs browser
automation this environment does not have. The 23.7x above is **server-to-client**, measured at
the client's socket. It is not a first-paint measurement, and must not be quoted as one.
