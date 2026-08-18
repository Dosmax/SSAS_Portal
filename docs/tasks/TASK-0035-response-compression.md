# TASK-0035 -- Response compression

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0035, on payload size, or before changing anything about how responses are encoded.
> **Related:** [README.md](README.md), [BACKLOG.md](BACKLOG.md), [TASK-0033-result-pipeline-profiling.md](TASK-0033-result-pipeline-profiling.md), [TASK-0031-deep-hierarchy-performance-discovery.md](TASK-0031-deep-hierarchy-performance-discovery.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Implemented, measured, reviewed. One IIS item deferred to the deployment gate.
Owner: Unassigned
Risk: medium (changes the bytes every client receives; changes no result)
Classification: P0, approved by the PO off TASK-0033's profile
Created: 2026-08-18
Updated: 2026-08-18

## What was approved, and on what basis

TASK-0033 disqualified four of five proposed optimizations by profiling: the query is 97%
SSAS, and everything the application does with the result costs about 230 ms of 10,600. Only
compression survived, and the PO approved it while recording honestly that **the benefit on a
real network is expectation, not evidence** -- every measurement available here is loopback,
where 13 MB already transfers in 15 ms and compression can only cost.

That framing still holds. What follows measures the size, the CPU and the equivalence. It does
not measure the benefit, because this machine has no link over which that benefit exists.

## Configuration

`src/Api/Program.cs`. Brotli preferred, gzip as fallback, an explicit MIME allow-list, and
`EnableForHttps = true`.

The middleware sits INSIDE `ResponseWriteTimingMiddleware` deliberately. Order decides what
gets counted: the timer installs its counting stream first, compression wraps that counter, so
the recorded bytes are the ones that actually go on the wire and the recorded duration
includes the compression CPU. Registering it the other way round would report the uncompressed
size and hide the cost -- both the wrong number.

### The allow-list, and what it excludes

`application/json`, `text/json`, `text/csv` -- and nothing else. What is left out matters more
than what is in:

| Excluded | Why |
|---|---|
| `application/problem+json` | An error body is the one response whose compressed SIZE could say something the caller was not told. It is also far too small for compression to buy anything. |
| XLSX | A ZIP container already. Recompressing spends CPU to save nothing. |
| everything else | Not enumerated, so not compressed. An allow-list fails closed; `ResponseCompressionDefaults.MimeTypes` would not. |

`text/csv` IS included: a large, repetitive text export, the same shape of win as the JSON, and
not a category the PO's exclusions cover.

### Why the two providers are on different levels

This asymmetry looks like an oversight and is not.

The obvious configuration -- `CompressionLevel.Fastest` for both, which is what "fast level"
literally asks for -- makes **Brotli worse than gzip**:

| over HTTP | compressed | ratio |
|---|---:|---:|
| gzip, Fastest | 632,022 | 21.6x |
| **brotli, Fastest** | **1,194,895** | **11.4x** |
| brotli, Optimal | 348,327 | 39.1x |

.NET maps Brotli's `Fastest` to quality 1, and quality 1 is hurt badly by the flush boundaries
that streaming a response necessarily produces. Compressed in ONE SHOT, the same payload is
383,304 bytes at that same level -- 3.1x smaller than what actually goes over the wire.

**An isolated codec benchmark predicts none of this.** Measured in one shot:

| algorithm | level | compressed | ratio | CPU |
|---|---|---:|---:|---:|
| gzip | Fastest | 619,955 | 22.0x | 7 ms |
| brotli | Fastest | 383,304 | 35.5x | 6 ms |
| gzip | Optimal | 324,427 | 42.0x | 20 ms |
| brotli | Optimal | 300,697 | 45.3x | 29 ms |
| gzip | SmallestSize | 317,479 | 42.9x | 73 ms |
| brotli | SmallestSize | 213,798 | 63.7x | **7,411 ms** |

Read the first two rows and Brotli-at-Fastest is the obvious pick. Over HTTP it is the worst
option on the list. Only measuring the real thing shows it. (This is the same lesson as
TASK-0033, in a different disguise: a number measured somewhere convenient is not the number.)

So Brotli runs at `Optimal` -- which is quality 4, not the quality 11 that `SmallestSize`
selects and that would cost 7.4 seconds -- and gzip stays at its fastest level, where it
already gives 22x for 7 ms.

## Measurements

`income-statements-cube`, `Responsibility Hierarchy` 11 levels, `Actual` + `Budget` +
`YTD Budget`, FY 2026/27, subtotals ON. 19,085 rows, 13,621,003 bytes uncompressed. Metadata
cache warm. Consumer: a .NET streaming client -- **not** PowerShell's `Invoke-WebRequest`,
whose buffering is what made TASK-0031 and TASK-0032 both misread the profile.

### Negotiation

| Accept-Encoding | Content-Encoding | bytes on the wire | Vary |
|---|---|---:|---|
| *(header absent)* | identity | 13,621,003 | *(absent)* |
| `identity` | identity | 13,621,003 | Accept-Encoding |
| `gzip` | gzip | 632,022 | Accept-Encoding |
| `br` | br | 348,327 | Accept-Encoding |
| `br, gzip` | br | 348,324 | Accept-Encoding |
| `deflate` | identity | 13,621,003 | Accept-Encoding |

`deflate` matters as much as the others: no deflate provider is registered, and a client asking
only for it gets plain bytes rather than something it cannot read.

### Equivalence gate -- and the first version of it that could not fail

Required by the PO: decompressed content must be byte- and semantically equivalent.

The first attempt compared raw bytes and reported **False for every case, including one
uncompressed response against another**. The cause had nothing to do with compression: each
response carries its own `correlationId`, and `elapsed` is that run's SSAS duration. Two
requests are never byte-identical, so a raw byte comparison across requests can only ever fail
-- which makes it useless as a gate rather than strict.

The gate now normalizes those two fields and only those two, and compares everything else --
every cell, caption, flag and semantic identity -- byte for byte. It carries its own control:

```
CONTROL identity vs identity (no compression involved): True

no Accept-Encoding header    equivalent to identity: True   payload=13,621,003 bytes
Accept-Encoding: identity    equivalent to identity: True   payload=13,621,003 bytes
Accept-Encoding: gzip        equivalent to identity: True   payload=13,621,003 bytes
Accept-Encoding: br          equivalent to identity: True   payload=13,621,003 bytes
Accept-Encoding: br, gzip    equivalent to identity: True   payload=13,621,003 bytes
Accept-Encoding: deflate     equivalent to identity: True   payload=13,621,003 bytes
EQUIVALENCE GATE: PASS
```

The control is the part that matters. Without it the gate proves the normalizer works, not
that compression is lossless.

### Size, time and CPU -- five warm runs each

| Accept-Encoding | wire bytes | total avg | SSAS avg | non-SSAS avg | server CPU/request |
|---|---:|---:|---:|---:|---:|
| identity | 13,621,003 | 11,388 ms | 10,991 ms | 397 ms | 1,788 ms |
| gzip | 632,023 | 11,300 ms | 10,846 ms | 455 ms | 1,722 ms |
| br | 348,326 | 11,196 ms | 10,717 ms | 479 ms | 1,772 ms |

**Compression's CPU cost is below this measurement's own noise.** Per-request server CPU is
1,722-1,788 ms whether the response is compressed or not -- gzip even measures marginally
cheaper than identity, which is noise, not a saving. The isolated benchmark puts the real codec
cost at 7 ms (gzip) and 29 ms (Brotli) against a ~1,750 ms per-request baseline.

Two concurrent queries, compression on: 12,852 ms wall clock for the pair, 3,562 ms of server
CPU -- 1,781 ms per request, the same as running them one at a time. No CPU blow-up under
concurrency.

### Exports

| format | content type | Content-Encoding | bytes |
|---|---|---|---:|
| CSV | `text/csv` | br | 159,566 |
| XLSX | `application/vnd...spreadsheetml.sheet` | **identity** | 1,759,353 |

As intended: the text export compresses, the ZIP container does not.

### Error bodies

`POST /queries` with an unauthorized model returns 403 `application/problem+json`, 177 bytes,
`Content-Encoding: identity`. Not compressed, as required.

## Tests

`tests/Api.IntegrationTests/ResponseCompressionTests.cs`, 11 tests.

**Proved able to fail.** Code review found that the equivalence test decoded using the encoding
the SERVER reported rather than the one requested -- so if compression were removed entirely,
the server would answer `identity`, the decode would be a no-op, and the test would degenerate
into comparing two uncompressed responses to each other and pass. That is the same shape of
dead assertion as TASK-0032's bounded-count test, found the same way: by an independent
reviewer asking whether the test could fail rather than whether it passed.

Fixed by asserting the encoding BEFORE decoding, decoding with what was ASKED FOR, and
asserting the compressed body is smaller and is not already readable JSON on the wire. With
`app.UseResponseCompression()` commented out, **6 of the 11 tests fail**; the 5 that still pass
are the identity/deflate/no-header cases, the control, and the problem+json exclusion, all of
which correctly hold either way.

## Security review -- two findings, both fixed

The PO required a review of compression side channels specifically. Both findings were real and
both are closed.

### Medium: the error-body exclusion was accidental, not designed

`SsasExceptionHandler` wrote its Problem Details with `WriteAsJsonAsync`'s short overload,
which defaults to `application/json` -- **which is in the compression allow-list**. So every
globally classified error (403 `MODEL_ACCESS_DENIED`, 429 `QUERY_CONCURRENCY_LIMIT`, 503
`SSAS_UNAVAILABLE`, 504 `QUERY_TIMEOUT`, 500 `UNEXPECTED_ERROR`) was NOT covered by the
exclusion this document claimed covered it.

Those bodies were not compressed in practice -- but only because `UseExceptionHandler` runs
outside `UseResponseCompression`, so the handler's direct write never reaches the middleware.
Safety by pipeline order. Any reordering, a natural enough refactor, would have started
compressing error bodies silently, and no test would have noticed: the existing exclusion test
only exercised the inline `ObjectResult(problem)` validation path, which genuinely negotiates
`application/problem+json`.

Fixed by stating the content type explicitly, which also settles an RFC 7807 compliance gap the
rules already required. A test now asserts the content type AND the absence of compression on
that specific path, so the exclusion no longer depends on middleware order.

### Low: `EnableForHttps = true` rested on an unstated invariant

`QueryResult` echoes the caller's `X-Correlation-Id` -- attacker-chosen text inside a
compressed body, which is structurally the shape BREACH needs. Review confirmed no secret sits
beside it in any response contract: no bearer or session token (authentication is Negotiate),
no anti-forgery token in a body, and the metadata contract's `physicalKey` is an HMAC digest
disclosed in full to the caller it belongs to -- not a secret from that caller -- with the
signing key never leaving `PhysicalKeyProtector`.

What was unstated is why the reflection point is harmless: sending a custom header cross-origin
requires a CORS preflight, and CORS is registered only under `IsDevelopment()`. Production
registers no policy at all. That is a real control, but it was an undocumented, untested
dependency of the compression decision.

Both invariants are now written into `Program.cs` beside the flag, and a test asserts that a
foreign origin cannot preflight a mutating endpoint. **What that test catches and does not:** it
fails if anyone registers a permissive policy (`AllowAnyOrigin`, or the attacker origin). It
does NOT fail if a narrowly scoped production policy is added later for a legitimate reason --
that case needs a human to revisit this decision, and the comment in `Program.cs` is what tells
them to.

### Clean

No request decompression is registered anywhere, so no zip-bomb surface is introduced. XLSX is
genuinely excluded. Nothing sensitive is served under the allow-listed types beyond the
caller's own data. RLS row-count inference from response size is a pre-existing TLS-length
channel that compression sharpens slightly but does not create -- exploiting it still requires
observing a specific other user's encrypted traffic.

## IIS -- stated, not verified

`src/Api/web.config` (new) sets `doDynamicCompression="false"`. IIS normally skips a response
that already carries `Content-Encoding`, so double compression is unlikely by default -- but
"unlikely by default" depends on how that particular server was configured, and the failure
mode is a corrupt body rather than a slow one. Disabling it makes the application the single
place compression happens on every server.

**Not verified against a real IIS.** No IIS instance was available. This is the correct
directive by documented behavior, not a measured result. At the deployment gate, confirm a
response arrives with exactly one `Content-Encoding` and decompresses to the expected bytes.

`doStaticCompression` stays true: the React bundle is pre-built static content IIS should still
compress and cache, and the middleware never sees those requests.

## Not proven

- **The benefit.** Loopback only. 13 MB costs 15 ms here; the case for compression is a LAN, a
  VPN or a home connection, and none of those exist on this machine. Approved on that basis and
  recorded as such.
- **IIS**, as above.
- **Browser-side download, parse and paint.** Still needs browser automation this environment
  does not have. Unchanged from TASK-0033.

## Delivered

`src/Api/Program.cs` (compression registration and middleware ordering), `src/Api/web.config`
(new), `tests/Api.IntegrationTests/ResponseCompressionTests.cs` (new, 11 tests),
`scripts/audit-repo-integrity.py` (web.config added to the essential-files list). **No DTO, no
public contract, no frontend change.**
