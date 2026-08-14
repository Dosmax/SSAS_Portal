# TASK-0032 -- Security-scoped metadata cache

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0032, on metadata caching, or on anything that depends on how fresh a metadata snapshot is.
> **Related:** [README.md](README.md), [BACKLOG.md](BACKLOG.md), [TASK-0031-deep-hierarchy-performance-discovery.md](TASK-0031-deep-hierarchy-performance-discovery.md), [../architecture/SECURITY.md](../architecture/SECURITY.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Implemented, reviewed twice, all findings closed. Ready for the PO's decision.
Owner: Unassigned
Risk: high (a wrong cache key would serve one user another user's authorized object list)
Classification: P0 -- application-only optimization, no contract or experience change
Acceptance IDs: AC-02 (OLS metadata), AC-15 (limits/performance)
Created: 2026-08-13
Updated: 2026-08-13

## What was wrong

`QueryLimits.MetadataCacheMinutes` has been configured to 15 since the query engine was built
and was **read by nothing**. There was no cache of any kind. Every query, member search and
export re-read the whole model's `TMSCHEMA_*` rowsets first.

Found by measurement, not by reading: in the TASK-0031 discovery, a two-row result cost the
same ~700 ms of non-SSAS time as a 341-row result. A cost that does not scale with the result
is not the result's cost.

## What it does

`CachingSsasMetadataService` decorates the real reader, so every consumer goes through one
cache rather than each remembering to: `GET /metadata`, validation, query planning, member
browsing and export all resolve the same `ISsasMetadataService`.

`MetadataSnapshotStore` holds the entries. It is purpose-built rather than `IMemoryCache`,
which this project's dependency rule asks to justify: every behaviour required here is a
RESTRICTION -- absolute expiry only, no negative caching, bounded count, coalesced equivalent
loads -- and configuring a general cache to refuse all of that is more code than the small
store that only does it, in an assembly whose job is talking to ADOMD.

## The key, and why each part is in it

A snapshot is what SSAS chose to show ONE principal against ONE catalog. The key is compared
by value and contains:

| Component | Why |
|---|---|
| Principal name | Two users must never share an entry |
| Identity source | A delegated call and a process-identity fallback can reach SSAS as different accounts |
| Connection ID | Two connections must never share an entry |
| Server, catalog | Re-pointing a connection cannot serve a stale snapshot |
| Configuration version | Bumped when the snapshot's SHAPE changes |

Principal comparison is **ordinal**, deliberately. Windows compares account names
case-insensitively, but folding case here would mean this layer deciding that
`DOMAIN\alice` and `domain\ALICE` are the same principal on its own authority. If they are,
they get two entries and one extra read. If they somehow are not, they never share one.
Fail-closed costs a cache miss.

## Revocation window -- a real weakening, stated plainly

When a user's SSAS permissions change -- a role removed, an object hidden by OLS -- this cache
can keep serving the previous metadata **for up to the full TTL** (15 minutes by default).

What that does and does not mean:

- It affects what the Model Explorer **offers**. A revoked object can still be listed.
- It does **not** affect what SSAS returns. Every query is still executed by SSAS under the
  caller's own identity, and OLS remains authoritative exactly as before.

What the user actually experiences differs by mechanism, and the first version of this
document flattened the two into "yields no data", which is wrong for the OLS case. The
independent security review caught it:

- **RLS revoked or restricted.** The object still exists in the caller's schema. The query
  **succeeds** and can return **zero rows**.
- **OLS removed the object from the schema.** A query built from a stale snapshot **normally
  fails at the server**, because the object it names is not there for this caller. The error
  is classified and sanitized before it leaves (`SsasErrorClassifier`,
  `SsasExceptionHandler`) and stays **generic**; the raw provider message never reaches the
  caller, so a stale snapshot cannot be used as an existence oracle.

**In neither case is data returned outside the caller's authorization.** What can outlive the
authorization change is the OFFERED metadata: previously visible objects may remain listed
until the absolute TTL expires.

Support and on-call need that distinction: a stale-metadata symptom looks like a query error
in one case and like missing data in the other.

Two further properties bound the window:

- Expiry is **absolute, never sliding**. A sliding window would let an actively used snapshot
  outlive an authorization change indefinitely, which is the failure mode worth avoiding.
- `MetadataCacheMinutes = 0` disables caching entirely and restores read-through behaviour.

The independent security review judged the 15-minute default reasonable given SSAS stays
authoritative for the data either way, and noted `MetadataCacheMinutes` is already the lever
if an organization's tolerance for authorization churn is tighter.

## Evidence (real model, through the running API)

Re-measured after the review corrections; both runs are shown, because a benchmark quoted
once is a claim and quoted twice is a measurement.

| Measurement | First run | After the corrections |
|---|---|---|
| First read, cold | 2,665 ms | 1,440 ms |
| Cache hits | 10, 18, 7, 9 ms | 10, 18, 10, 7 ms |
| A different model, first read | 657 ms | 675 ms |
| That model again | 8 ms | 8 ms |
| Back to the first model | 8 ms | 9 ms |
| Six sequential queries (3 levels, subtotals on) | **4,176 ms total** | **3,729 ms total** |
| Two simultaneous identical reads | 1,029 / 889 ms | 1,062 / 885 ms |
| 11 levels, subtotals off, five runs | 1,859-2,152 ms | 1,790-2,053 ms |

The critical section added for the entry ceiling is not on the hit path and does not show up
in these numbers, which is the point: it only contends at or above capacity.

Server-side split, before and after, from the API's own action timing:

| Rows | SSAS before | App before | SSAS after | App after |
|---:|---:|---:|---:|---:|
| 341 | 532 ms | 700 ms | 625 ms | **48 ms** |
| 2,938 | 1,602 ms | 2,098 ms | 1,685 ms | **94 ms** |
| 19,085 | 11,060 ms | 9,654 ms | ~11,000 ms | **~12,000 ms** |

Expiration and identity separation are covered by unit tests with a controllable clock and a
counting reader, listed below. **Expiration was not measured against the real server**: doing
so honestly means waiting out a 15-minute TTL, and the behaviour it would demonstrate is the
same one the clock-driven test asserts deterministically.

**Different identity was NOT proven against a real second principal.** The tests use a fake
reader and two constructed identities. That is a design proof, not evidence that SSAS returns
different metadata to two real users -- which remains `BLOCKED by ADR-010` at the production
gate, and is not represented here as executed.

## Two corrections to the TASK-0031 discovery

Measuring the fix corrected the measurement that motivated it. Both belong here rather than
being quietly left in place.

1. **The metadata tax was bigger inside a request than measured in isolation.** TASK-0031
   reported ~700 ms, taken from an isolated `GET /metadata`. The 2,938-row query's app-side
   cost fell from 2,098 ms to 94 ms, so the in-request cost on that model was around 2 s, not
   700 ms. An isolated measurement of a warm path understated a cost paid under load.

2. **The large result's cost is NOT dominated by metadata, and it is not linear.** With the
   cache in place, 2,938 rows cost 94 ms of app time; 19,085 rows still cost ~12,000 ms. Six
   and a half times the rows, a hundred and thirty times the cost. That is super-linear
   behaviour in the transform or serialization path, and TASK-0031's description of it as
   "serialization" was a guess this task's numbers do not support. It is TASK-0033's job to
   instrument the stages separately and find out, which is exactly what the PO's brief for
   that task requires.

## Review findings corrected

Two independent reviews ran, and the PO required three Medium corrections. Findings from the
two reviewers are cumulative -- one reviewer missing what the other found does not retire it.

**1. The entry ceiling was not atomic.** `Evict()` followed by an insert is check-then-act:
N threads storing N DIFFERENT keys can all observe room for one more and all take it. A cold
cache after a deploy is exactly when many first-time principals arrive together. The critical
section now covers check-existing-key, free-space-if-needed and insert as one step. Replacing
a key that is already present cannot grow the count, so it never frees anything -- otherwise
one busy user would quietly evict everyone else. The cache HIT path takes no lock.

**2. The test for that ceiling could not fail.** It drove 20 sequential `await`ed calls, and
one writer at a time always sees an accurate count. `MetadataSnapshotStoreTests` now hits the
store directly from real threads released by a `Barrier` -- `Task.WhenAll` alone can complete
callbacks one after another and never overlap the critical region at all. It asserts the
ceiling holds, that survivors still belong to the identity that wrote them, and that a
replacement evicts nobody.

Verified to fail against the pre-fix shape: **25 entries against a ceiling of 4**, and 31
against a ceiling of 8.

**3. RLS and OLS were flattened into one claim.** The first version of this document said a
revoked object "yields no data", which is right for RLS and wrong for OLS. Corrected in both
this file and the class comment; the two mechanisms are now stated separately, above.

### Delta reviews of the corrections

Both reviews ran again against the correction commit. The security review found **nothing at
any severity**, and verified the RLS/OLS prose against `SsasErrorClassifier` and
`SsasExceptionHandler` rather than taking the text on trust. It also observed something not
claimed here: skipping the free-space step on a replacement makes the eviction scan run LESS
often than before, not merely no more often.

The code review found no Critical, High or Medium, and two Low, both fixed:

- `Thread.Join(timeout)` discarded its result, so a deadlocked writer -- one that never adds
  an entry and never throws -- would have satisfied every assertion and passed. That is the
  same class of defect as the sequential ceiling test this delta replaced, so it is fixed
  rather than accepted: the join result is now asserted.
- The `EnsureRoomForOneMore` comment claimed "exactly one more"; purging expired entries can
  free several. Corrected to "at least one", which is what the code does and is the safe
  direction.

The gate-removal race was re-analysed by the second reviewer and needs no correction: the
worst case is one duplicate read for the same identity, never a cross-identity hit. Accepted
residual risks, recorded rather than fixed: collections that are immutable by convention
rather than structurally; a cancellation arriving immediately after a successful read;
`HttpCallerIdentityAccessor`'s `"unknown"` fallback (which deserves fail-closed treatment
later, since this cache raises its potential impact); no test capturing real logger output;
`_gates` without an explicit ceiling; and `maxEntries` fixed at 512 rather than configurable.

## Tests

`CachingSsasMetadataServiceTests`, 15 cases: first read reaches SSAS and the second does not;
six sequential queries read once; absolute expiry is not extended by being read; a different
principal, a different identity source, a different connection, server or catalog each get
their own entry; two simultaneous identical loads coalesce into one read while two different
principals' loads do not; a failed read is not cached; a cancelled read is not cached; a TTL
of zero disables the cache; the entry count is bounded; and the log fingerprint reveals
neither principal nor catalog while still distinguishing two principals.

`MetadataSnapshotStoreTests`, 4 further cases at the store level: concurrent writers of
distinct keys never exceed the ceiling; concurrent writers do not mix snapshots between
identities; replacing an existing key evicts nobody; a different catalog for the same
principal is a different entry.

Suite: Ssas 306 -> 325. Api 101/101, persistence 27/27, frontend 365/365, format, both builds
and the docs audit all pass.

## Not changed

No public DTO. No query planning. No compiler. OLS remains authoritative and no authorization
decision is cached -- only the object list SSAS already chose to show that principal.
