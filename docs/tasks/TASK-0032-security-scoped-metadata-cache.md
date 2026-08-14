# TASK-0032 -- Security-scoped metadata cache

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0032, on metadata caching, or on anything that depends on how fresh a metadata snapshot is.
> **Related:** [README.md](README.md), [BACKLOG.md](BACKLOG.md), [TASK-0031-deep-hierarchy-performance-discovery.md](TASK-0031-deep-hierarchy-performance-discovery.md), [../architecture/SECURITY.md](../architecture/SECURITY.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Implemented and measured. Reviews pending.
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
  caller's own identity, so selecting a revoked object yields no data, and OLS remains
  authoritative exactly as before.
- Expiry is **absolute, never sliding**. A sliding window would let an actively used snapshot
  outlive an authorization change indefinitely, which is the failure mode worth avoiding.
- `MetadataCacheMinutes = 0` disables caching entirely and restores read-through behaviour.

The security reviewer is asked to judge this window explicitly, not to take this paragraph as
settled.

## Evidence (real model, through the running API)

| Measurement | Result |
|---|---|
| First read, cold | 2,665 ms |
| Cache hits | 10, 18, 7, 9 ms |
| A different model, first read | 657 ms |
| That model again | 8 ms |
| Back to the first model | 8 ms |
| Six sequential queries (3 levels, subtotals on) | 673, 611, 588, 951, 656, 697 ms -- **4,176 ms total** |
| Two simultaneous identical reads | 1,029 / 889 ms -- one read, both served |
| 11 levels, subtotals off, five runs | 1,859 / 2,152 / 1,877 / 2,021 / 1,882 ms |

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

## Tests

`CachingSsasMetadataServiceTests`, 15 cases: first read reaches SSAS and the second does not;
six sequential queries read once; absolute expiry is not extended by being read; a different
principal, a different identity source, a different connection, server or catalog each get
their own entry; two simultaneous identical loads coalesce into one read while two different
principals' loads do not; a failed read is not cached; a cancelled read is not cached; a TTL
of zero disables the cache; the entry count is bounded; and the log fingerprint reveals
neither principal nor catalog while still distinguishing two principals.

Suite: Ssas 306 -> 321. Api 101/101, persistence 27/27, frontend 365/365, format, both builds
and the docs audit all pass.

## Not changed

No public DTO. No query planning. No compiler. OLS remains authoritative and no authorization
decision is cached -- only the object list SSAS already chose to show that principal.
