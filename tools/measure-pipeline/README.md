# measure-pipeline

> **Purpose:** Reproduce the TASK-0031, TASK-0033 and TASK-0035 measurements against a running API.
> **Read when:** Re-running any payload, compression or lazy-loading measurement, or before quoting one of those numbers.
> **Related:** [../../docs/tasks/TASK-0033-result-pipeline-profiling.md](../../docs/tasks/TASK-0033-result-pipeline-profiling.md), [../../docs/tasks/TASK-0035-response-compression.md](../../docs/tasks/TASK-0035-response-compression.md), [../../docs/tasks/TASK-0031-deep-hierarchy-performance-discovery.md](../../docs/tasks/TASK-0031-deep-hierarchy-performance-discovery.md)
> **Do not auto-load:** Unrelated tasks or product source.

A measurement instrument, not product code. Deliberately **outside `SsasStudio.slnx`**, so it
never builds, formats or ships with the application.

## Why it exists in this form

Three separate readings of the same cost were wrong before this existed, and all three failed
the same way. Two were subtractions treated as measurements. The third was a slow HTTP client:
PowerShell's `Invoke-WebRequest` buffers a 13 MB response into a string while the server blocks
on backpressure, so the server's own timers faithfully reported a 16-second write that was
really the client reading slowly.

So this harness is a **.NET console app** rather than a PowerShell script, for reasons that are
each load-bearing:

- It streams the response body and counts the bytes **before** decompressing, so "bytes on the
  wire" is an observation and "payload bytes" is a separate one. Neither is inferred.
- `AutomaticDecompression` is **off**. HttpClient would otherwise hand back the decompressed
  body and every compression assertion would hold whether or not anything compressed it.
- PowerShell 5.1 is .NET Framework and has **no `BrotliStream`** at all.
- It sends a per-request `X-Correlation-Id`, so the server's per-stage log lines can be joined
  to a client-side row instead of being matched by guesswork.

## Running it

Needs the API up on `http://localhost:5042` (`.vibe/commands.yaml` has the verified commands)
and the caller's Windows identity authorized on the corporate model. Read-only throughout: it
issues queries and exports, and changes nothing.

```
dotnet build -c Release
dotnet bin/Release/net10.0/measure.dll <mode>
```

| mode | what it measures |
|---|---|
| `compression` *(default)* | Accept-Encoding negotiation, the equivalence gate and its control, five warm runs per encoding with server CPU, two concurrent queries, and that `problem+json` is not compressed |
| `t31` | Monolithic vs. incremental session, both encodings, five runs each, per-expansion detail, and the concurrency limit |
| `levels <file>` | gzip and Brotli at each `CompressionLevel` against a payload on disk. **Compare its output to the `compression` mode's:** one-shot ratios do not predict streamed ones, which is how Brotli at `Fastest` looked like the obvious choice and turned out to be the worst |
| `exports` | Whether CSV compresses and XLSX does not |

## What it hard-codes, and why that is fine

The baseline analysis -- `income-statements-cube`, the 11-level `Responsibility Hierarchy`,
three measures, FY 2026/27, one branch filter -- is fixed in `Requests.Analysis`. A measurement
whose input drifts is not a measurement, and every number in the three task documents refers to
this exact shape. Change it and the documented figures no longer apply.

Those object names already appear throughout the task documents. Nothing here logs a cell
value, and no credential or connection string is present: authentication is
`UseDefaultCredentials`.

## What it cannot measure

Browser-side download, JSON parse, state construction and first paint. That needs browser
automation this environment does not have, and a Node or Python parse timing is not a browser's
parse timing. The `t31` figures are **server-to-client, measured at the client's socket** --
they are not first-paint numbers and must not be quoted as such.

Compression's benefit over a real network, for the same reason in reverse: loopback moves 13 MB
in 15 ms, so there is nothing here for compression to save.
