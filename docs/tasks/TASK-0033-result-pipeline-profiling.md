# TASK-0033 -- Result pipeline profiling

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0033, on query performance, or before proposing any result-payload optimization.
> **Related:** [README.md](README.md), [BACKLOG.md](BACKLOG.md), [TASK-0031-deep-hierarchy-performance-discovery.md](TASK-0031-deep-hierarchy-performance-discovery.md), [TASK-0032-security-scoped-metadata-cache.md](TASK-0032-security-scoped-metadata-cache.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Profiling complete. No optimization implemented -- the profile says none of the
proposed ones is worth doing. Awaiting the PO's decision.
Owner: Unassigned
Risk: low as delivered (instrumentation only; no contract change)
Classification: P0 follow-up to TASK-0031
Created: 2026-08-13
Updated: 2026-08-13

## The headline

**The query is 97% SSAS.** Everything the application does with the result -- transform,
serialize, write 13 MB -- costs about 230 ms out of 10,600.

That contradicts what TASK-0031 and TASK-0032 both recorded, and this measurement is the one
to trust, because it is the first that removed the confound.

## What was instrumented

`QueryStageTimings` times each stage inside the action separately: metadata, validation,
planning, SSAS execution, transformation. It also reports **unattributed** time -- what the
timers do not cover -- so a cost outside the instrumented stages announces itself instead of
being silently attributed to the last stage measured.

`ResponseWriteTimingMiddleware` times the phase after the action returns and counts the bytes
that actually leave the server. A timer inside the controller cannot see this: the action
returns an object and ASP.NET serializes it afterwards.

Serialization and the write are reported as ONE number, deliberately. The serializer writes
incrementally into the response stream, so they interleave; splitting them would require a
buffering step that changes the very cost being measured.

## The baseline profile

`income-statements-cube`, `Responsibility Hierarchy` 11 levels, `Actual` + `Budget` +
`YTD Budget`, FY 2026/27, subtotals ON. 19,085 rows, 57,255 cells, 12.99 MB uncompressed.

| Stage | ms |
|---|---:|
| Metadata | 0 (cached since TASK-0032) |
| Validation | 0 |
| Planning | 0 |
| **SSAS execution** | **10,322 - 10,697** |
| Transformation | 127 - 177 |
| Unattributed inside the action | 0 |
| **Serialization + response write (13 MB)** | **85 - 103** |
| Total request | 10,556 - 10,919 |

## The measurement error, and how it was caught

The first run of this same instrumentation reported **serialization + write at 15,887 ms**.
The stage timers were right; the reading was wrong.

That number is the time until the CLIENT finished consuming the body. The client was
PowerShell's `Invoke-WebRequest`, which materializes a 13 MB response into a string; the
server blocked on backpressure and the middleware faithfully reported the wait. The
middleware measures what it says it measures. The mistake was mine, in reading "the server
spent 16 seconds" into it.

Re-run with a streaming consumer that reads the body into a buffer and discards it:

| Consumer | Server-reported serialize + write | Client wall clock |
|---|---:|---:|
| `Invoke-WebRequest` (buffers to a string) | 15,887 - 16,524 ms | 26,911 - 28,688 ms |
| `HttpClient` streaming to a buffer | **85 - 103 ms** | **10,556 - 10,933 ms** |

Same server, same query, same 13,621,003 bytes. **The 13 MB transfers in 15 ms once headers
arrive.**

### Three readings of the same cost, and why only the third holds

| Task | Claimed | Method | Verdict |
|---|---|---|---|
| TASK-0031 | ~9.7 s of "serialization" | total server time minus SSAS | Wrong. That remainder was mostly the metadata read |
| TASK-0032 | ~12 s, "super-linear in transform or serialization" | same subtraction, after caching metadata | Wrong. It was the slow client, and transformation is ~130 ms |
| TASK-0033 | ~230 ms total application cost | per-stage timers, plus a fast consumer to remove the client confound | Holds |

The pattern in the first two is the same: a subtraction was treated as a measurement. A
subtraction tells you what is left over, never which stage it belongs to. That is what this
task's instrumentation exists to prevent, and it caught its own author's third attempt at it.

## The proposed optimizations, judged against the profile

The brief listed five. The profile disqualifies four of them.

| Option | Targets | Verdict |
|---|---|---|
| Source-generated JSON serialization | ~100 ms | **Not worth it.** Best case saves a fraction of 100 ms out of 10,600 |
| Allocation reduction | ~230 ms | **Not worth it** for the same reason |
| Streaming the response | Perceived latency, not total | **Not worth it here**: the body already transfers in 15 ms; there is nothing to stream around. SSAS is the wait |
| A more compact result DTO | Payload size | **Not worth the contract risk.** It would trade raw values, display values, structural flags or semantic identities -- which the brief forbids -- for a cost that is already 100 ms |
| Response compression | Bytes on the wire | **The one worth considering.** See below |

### Response compression -- measured, but not on a real network

Compression is **not configured**: the response goes out as `identity` even when the client
sends `Accept-Encoding: gzip, br`.

Measured on the actual 12.99 MB payload:

| Level | Compressed | Ratio | CPU to compress |
|---|---:|---:|---:|
| gzip 1 | 0.59 MB | 22.0x | 10 ms |
| gzip 5 | 0.35 MB | 36.8x | 23 ms |
| gzip 9 | 0.30 MB | 42.9x | 76 ms |

Crosstab JSON is extremely repetitive, which is why the ratios are so high.

**What this does NOT prove.** Every measurement here is loopback, where 13 MB costs 15 ms.
On loopback, compression saves nothing and costs 10 ms. The case for it is a real network --
a user on a corporate LAN, a VPN, or a slow link, where 13 MB is seconds and 0.59 MB is not.
That benefit has not been measured, because this machine has no such link to measure over.
It is a reasonable expectation, not evidence, and is written down as such.

## What the profile says to do instead

The remaining cost is SSAS: **10.3 seconds of the 10.6**. Nothing in the application pipeline
is worth optimizing, and no public contract should be changed to chase 230 ms.

That returns the question to TASK-0031, with its case now cleaner than when it was written.
Incremental loading was measured there at 12x better time to first paint. This profile shows
that improvement is real and comes from asking SSAS for less -- not from anything the
application does with what comes back. TASK-0031's own numbers stand; only its explanation of
the leftover time was wrong.

## Recommendation

1. **Implement response compression** if the PO accepts a benefit argued from compressibility
   rather than measured over a real link. It is application-only, changes no contract, and the
   payload compresses 22x for 10 ms. Judge it as a deployment-shaped decision, not a
   performance one proven here.
2. **Do not implement** source-generated serialization, allocation reduction, streaming, or a
   compact DTO. Each targets a cost the profile puts at 100-230 ms.
3. **Return to TASK-0031** for the real 10.3 seconds.

## Not measured

- **Browser-side download, JSON parse, state construction and first paint.** The brief asks
  for these and they are not here. Measuring them honestly needs the portal driven by a
  browser-automation tool, which this environment does not have; a Node or Python parse timing
  would not be the browser's parse timing, and quoting one as the other is the same category
  of error this document exists to correct. A parse of the 13 MB payload took 103 ms in
  Python, offered as an order-of-magnitude reference only, not as a browser measurement.
- **Compression over a real network**, as stated above.
- **Equivalence gate**: not run, because no optimization was implemented. Nothing changed
  about the result, so there is nothing to compare. It becomes mandatory the moment
  compression or anything else is accepted.

## Delivered

Instrumentation only: `QueryStageTimings`, `ResponseWriteTimingMiddleware`, and one log line
each. Durations, byte counts and row counts -- never a filter value, a caption or a cell. No
public contract, DTO, compiler or query behavior changed.
