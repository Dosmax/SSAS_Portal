using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;

// TASK-0031 remeasurement (commissioned after TASK-0033 showed the original comparison was
// contaminated by a slow HTTP client).
//
// What makes this comparable and the earlier one not:
//   - the SAME streaming consumer for both arms, so neither is penalised by the client
//   - the metadata cache warm for both, so neither pays TASK-0032's 700-2,700 ms read
//   - five warm runs per arm rather than one, so run-to-run SSAS variance is visible
//   - compression measured off AND on, so "bytes on the wire" means something
//   - a correlation id per request, so the server's own per-stage timings can be joined to
//     the client's measurement instead of being inferred by subtraction
//
// The old numbers -- 20.7 s monolithic against 1.65 s incremental, "12x" -- are not carried
// forward. They were taken with different clients and a cold metadata cache. Nothing here is
// compared against them.
internal static class T31
{
    private static string Base = "";

    internal sealed record Step(string Label, int Levels, string? Branch, int Requests, double FirstMs, double TotalMs, long WireBytes, double SsasMs, int Rows);

    private static string analysis(int levels, bool subtotals, string? branch) =>
        Requests.Analysis(levels, subtotals, branch);

    public static async Task RunAsync(string baseUrl)
    {
        Base = baseUrl;
        foreach (var encoding in new[] { "identity", "br" })
        {
            Console.WriteLine();
            Console.WriteLine($"################  Accept-Encoding: {encoding}  ################");

            using var client = NewClient();

            // --- Arm A: monolithic, the shape shipping today -----------------------------
            Console.WriteLine();
            Console.WriteLine("=== A. Monolithic: 11 levels, 3 measures, subtotals ON, one request ===");
            var monoJson = analysis(11, true, null);
            await post(client, "warm", monoJson, encoding, null); // warm SSAS and the cache

            var mono = new List<(double Total, double Ssas, long Wire, int Rows, string Corr)>();
            for (var i = 0; i < 5; i++)
            {
                var corr = $"t31-mono-{encoding}-{i}";
                var r = await post(client, "mono", monoJson, encoding, corr);
                mono.Add((r.TotalMs, r.SsasMs, r.Wire, r.Rows, corr));
            }

            Console.WriteLine(
                $"  requests=1  rows={mono[0].Rows:N0}  wire={mono[0].Wire:N0}  " +
                $"total avg={mono.Average(m => m.Total):F0}ms [{mono.Min(m => m.Total):F0}-{mono.Max(m => m.Total):F0}]  " +
                $"ssas avg={mono.Average(m => m.Ssas):F0}ms");
            Console.WriteLine($"  correlationIds: {string.Join(" ", mono.Select(m => m.Corr))}");

            // --- Arm B: the incremental session ------------------------------------------
            // One request per expansion, which is what "load the branch the user opened"
            // actually costs a user who drills from the root to the deepest level.
            Console.WriteLine();
            Console.WriteLine("=== B. Incremental session: one request per expansion, same end state ===");

            var sessionRuns = new List<(double First, double Total, long Wire, int Requests, double Ssas)>();
            List<Step>? detail = null;

            for (var run = 0; run < 5; run++)
            {
                var steps = new List<Step>();
                var sessionSw = Stopwatch.StartNew();
                double firstMs = 0;
                long wire = 0;
                double ssas = 0;

                for (var level = 1; level <= 11; level++)
                {
                    // Levels 1 and 2 are the collapsed tree and the root's children: no branch
                    // filter, because nothing has been drilled into yet. From level 3 the user
                    // has picked a branch, and only that branch is queried.
                    var branch = level >= 3 ? "BC CANCER" : null;
                    var corr = $"t31-inc-{encoding}-{run}-{level}";
                    var sw = Stopwatch.StartNew();
                    var r = await post(client, $"L{level}", analysis(level, true, branch), encoding, corr);
                    sw.Stop();

                    if (level == 1) firstMs = sw.Elapsed.TotalMilliseconds;
                    wire += r.Wire;
                    ssas += r.SsasMs;
                    steps.Add(new Step($"L{level}", level, branch, 1, sw.Elapsed.TotalMilliseconds,
                        sw.Elapsed.TotalMilliseconds, r.Wire, r.SsasMs, r.Rows));
                }

                sessionSw.Stop();
                sessionRuns.Add((firstMs, sessionSw.Elapsed.TotalMilliseconds, wire, 11, ssas));
                detail ??= steps;
            }

            Console.WriteLine(
                $"  requests=11  " +
                $"first response avg={sessionRuns.Average(s => s.First):F0}ms [{sessionRuns.Min(s => s.First):F0}-{sessionRuns.Max(s => s.First):F0}]  " +
                $"whole session avg={sessionRuns.Average(s => s.Total):F0}ms  " +
                $"wire total avg={sessionRuns.Average(s => s.Wire):N0}  " +
                $"ssas total avg={sessionRuns.Average(s => s.Ssas):F0}ms");
            Console.WriteLine();
            Console.WriteLine("  per expansion (first run):");
            foreach (var s in detail!)
            {
                Console.WriteLine($"    {s.Label,-4} levels={s.Levels,2} branch={(s.Branch ?? "-"),-10} " +
                                  $"rows={s.Rows,7:N0} wire={s.WireBytes,10:N0} total={s.TotalMs,8:F0}ms ssas={s.SsasMs,8:F0}ms");
            }

            // --- The honest comparison ----------------------------------------------------
            var monoAvg = mono.Average(m => m.Total);
            var firstAvg = sessionRuns.Average(s => s.First);
            var sessionAvg = sessionRuns.Average(s => s.Total);
            Console.WriteLine();
            Console.WriteLine($"  time to FIRST usable screen:  monolithic {monoAvg:F0}ms  vs  incremental {firstAvg:F0}ms  = {monoAvg / firstAvg:F1}x");
            Console.WriteLine($"  time to the SAME end state:   monolithic {monoAvg:F0}ms  vs  incremental {sessionAvg:F0}ms  = {monoAvg / sessionAvg:F1}x");
            Console.WriteLine($"  requests:                     monolithic 1  vs  incremental 11");
        }

        // --- The concurrency limit ------------------------------------------------------
        // MaxConcurrentInteractiveQueriesPerUser is 2. Eleven requests per expansion session
        // is fine while they are sequential, but any UI that fires expansions in parallel
        // meets this limit, and what it does then is part of the lazy-loading decision.
        Console.WriteLine();
        Console.WriteLine("=== C. Concurrency limit: 6 simultaneous queries from one identity ===");
        var monoBig = analysis(11, true, null);
        var tasks = Enumerable.Range(0, 6).Select(async i =>
        {
            using var c = NewClient();
            return await post(c, $"conc{i}", monoBig, "br", $"t31-conc-{i}");
        }).ToArray();
        var results = await Task.WhenAll(tasks);
        foreach (var group in results.GroupBy(r => r.Status).OrderBy(g => g.Key))
        {
            Console.WriteLine($"  HTTP {group.Key}: {group.Count()} of 6");
        }
    }

    /// <summary>
    /// One measured request. The body is streamed and counted before any decompression, so
    /// "bytes on the wire" is an observation rather than an inference, and the correlation id
    /// is echoed into the server log so the per-stage split can be joined to this row.
    /// </summary>
    private static async Task<(int Status, long Wire, long Payload, double HeadersMs, double TotalMs, double SsasMs, int Rows, string Encoding)>
        post(HttpClient client, string label, string json, string? acceptEncoding, string? correlationId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/queries")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (acceptEncoding is not null) request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);
        if (correlationId is not null) request.Headers.TryAddWithoutValidation("X-Correlation-Id", correlationId);

        var sw = Stopwatch.StartNew();
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        var headersMs = sw.Elapsed.TotalMilliseconds;
        await using var stream = await response.Content.ReadAsStreamAsync();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        var totalMs = sw.Elapsed.TotalMilliseconds;

        var wire = buffer.ToArray();
        var encoding = response.Content.Headers.ContentEncoding.FirstOrDefault() ?? "identity";
        var payload = Decompress(wire, encoding);

        double ssasMs = 0;
        var rows = 0;
        if ((int)response.StatusCode == 200)
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.TryGetProperty("elapsed", out var e) && TimeSpan.TryParse(e.GetString(), out var ts))
                {
                    ssasMs = ts.TotalMilliseconds;
                }

                if (doc.RootElement.TryGetProperty("rowAxis", out var axis))
                {
                    rows = axis.GetArrayLength();
                }
            }
            catch (JsonException) { }
        }

        return ((int)response.StatusCode, wire.LongLength, payload.LongLength, headersMs, totalMs, ssasMs, rows, encoding);
    }

    private static byte[] Decompress(byte[] wire, string encoding)
    {
        if (encoding is not ("br" or "gzip")) return wire;
        using var source = new MemoryStream(wire);
        using var output = new MemoryStream();
        using Stream codec = encoding == "br"
            ? new BrotliStream(source, CompressionMode.Decompress)
            : new GZipStream(source, CompressionMode.Decompress);
        codec.CopyTo(output);
        return output.ToArray();
    }

    private static HttpClient NewClient() => new(new HttpClientHandler
    {
        UseDefaultCredentials = true,
        AutomaticDecompression = DecompressionMethods.None,
    })
    { Timeout = TimeSpan.FromMinutes(10) };
}
