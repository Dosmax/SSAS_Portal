using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

// Measurement harness for TASK-0035 (response compression) and the TASK-0031 remeasurement.
//
// Written as a .NET console app on purpose. PowerShell 5.1 is .NET Framework and has no
// BrotliStream, and Invoke-WebRequest buffers a 13 MB body into a string -- the exact client
// confound that made TASK-0031 and TASK-0032 both misread where the time went. This reads the
// body as a stream, counts the bytes that arrive on the wire without decompressing them, and
// only then decompresses, so "bytes on the wire" and "payload bytes" are separate numbers
// rather than one number and an assumption.

const string Base = "http://localhost:5042/api/v1";
const string Model = "income-statements-cube";

var mode = args.Length > 0 ? args[0] : "compression";

static HttpClient NewClient()
{
    var handler = new HttpClientHandler
    {
        UseDefaultCredentials = true,
        // Off deliberately: the harness must SEE the compressed bytes. Automatic
        // decompression would hand back the payload and hide the number being measured.
        AutomaticDecompression = DecompressionMethods.None,
    };
    return new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
}

static string Analysis(int levels, bool subtotals, string? branchFilter = null) =>
    Requests.Analysis(levels, subtotals, branchFilter);

static async Task<Run> PostAsync(HttpClient client, string label, string json, string? acceptEncoding)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/queries")
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };
    // No header at all is a distinct case from "identity": the requirement is that a client
    // which says nothing still gets uncompressed bytes.
    if (acceptEncoding is not null)
    {
        request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);
    }

    var sw = Stopwatch.StartNew();
    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    var headersMs = sw.Elapsed.TotalMilliseconds;

    await using var stream = await response.Content.ReadAsStreamAsync();
    using var wire = new MemoryStream();
    await stream.CopyToAsync(wire);
    var totalMs = sw.Elapsed.TotalMilliseconds;

    var wireBytes = wire.ToArray();
    var encoding = response.Content.Headers.ContentEncoding.FirstOrDefault() ?? "identity";
    var vary = response.Headers.TryGetValues("Vary", out var v) ? string.Join(",", v) : "";

    // Decompress here rather than in the transport, so the payload is derived from the exact
    // bytes counted above and the two numbers cannot drift.
    byte[] payload;
    if (encoding == "br")
    {
        using var src = new MemoryStream(wireBytes);
        using var br = new BrotliStream(src, CompressionMode.Decompress);
        using var outMs = new MemoryStream();
        br.CopyTo(outMs);
        payload = outMs.ToArray();
    }
    else if (encoding == "gzip")
    {
        using var src = new MemoryStream(wireBytes);
        using var gz = new GZipStream(src, CompressionMode.Decompress);
        using var outMs = new MemoryStream();
        gz.CopyTo(outMs);
        payload = outMs.ToArray();
    }
    else
    {
        payload = wireBytes;
    }

    double ssasMs = 0;
    if ((int)response.StatusCode == 200)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.TryGetProperty("elapsed", out var e) &&
                TimeSpan.TryParse(e.GetString(), out var ts))
            {
                ssasMs = ts.TotalMilliseconds;
            }
        }
        catch (JsonException) { /* a Problem Details body has no elapsed; not an error here */ }
    }

    return new Run(label, (int)response.StatusCode, encoding, vary,
        wireBytes.LongLength, payload.LongLength, headersMs, totalMs - headersMs, totalMs, ssasMs, payload);
}

static void Print(Run r) => Console.WriteLine(
    $"{r.Label,-34} {r.Status} enc={r.Encoding,-9} wire={r.WireBytes,10:N0} payload={r.PayloadBytes,11:N0} " +
    $"hdr={r.HeadersMs,8:F0}ms body={r.BodyMs,7:F0}ms total={r.TotalMs,8:F0}ms ssas={r.ServerSsasMs,8:F0}ms vary='{r.Vary}'");

var client = NewClient();
var big = Analysis(11, subtotals: true);

if (mode == "t31")
{
    await T31.RunAsync(Base);
    return;
}

if (mode == "exports")
{
    await Exports.RunAsync(Base, big);
    return;
}

if (mode == "levels")
{
    Levels.Run(args.Length > 1 ? args[1] : "big.json");
    return;
}

if (mode == "compression")
{
    Console.WriteLine("=== Warming the metadata cache and SSAS ===");
    await PostAsync(client, "warmup", big, "br, gzip");

    Console.WriteLine();
    Console.WriteLine("=== Accept-Encoding negotiation, 19,085-row baseline ===");
    var cases = new (string Label, string? Header)[]
    {
        ("no Accept-Encoding header", null),
        ("Accept-Encoding: identity", "identity"),
        ("Accept-Encoding: gzip", "gzip"),
        ("Accept-Encoding: br", "br"),
        ("Accept-Encoding: br, gzip", "br, gzip"),
        ("Accept-Encoding: deflate", "deflate"),
    };

    var runs = new List<Run>();
    foreach (var (label, header) in cases)
    {
        var run = await PostAsync(client, label, big, header);
        Print(run);
        runs.Add(run);
    }

    Console.WriteLine();
    Console.WriteLine("=== Equivalence gate: decompressed payload vs identity payload ===");
    // The first version of this gate compared raw bytes and reported False for EVERY case --
    // including one uncompressed response against another. The cause was not compression: each
    // response carries its own correlationId, and "elapsed" is that run's SSAS duration. Two
    // requests are never byte-identical, so a raw byte comparison across requests can only
    // ever fail, which makes it useless as a gate rather than strict.
    //
    // What has to be equal is the RESULT. Those two fields are normalized out and everything
    // else -- every cell, every caption, every flag, every semantic identity -- is compared
    // byte for byte. The control below proves the normalization is sufficient rather than
    // assumed: two identity responses must match each other after it.
    var identity = runs.First(r => r.Label == "Accept-Encoding: identity");
    var control = await PostAsync(client, "identity control", big, "identity");
    Console.WriteLine($"CONTROL identity vs identity (no compression involved): " +
                      $"{Normalize(control.Payload).AsSpan().SequenceEqual(Normalize(identity.Payload))}");
    Console.WriteLine();

    var allEqual = true;
    foreach (var r in runs)
    {
        var same = Normalize(r.Payload).AsSpan().SequenceEqual(Normalize(identity.Payload));
        allEqual &= same;
        Console.WriteLine($"{r.Label,-34} equivalent to identity: {same}   payload={r.PayloadBytes:N0} bytes");
    }
    Console.WriteLine($"EQUIVALENCE GATE: {(allEqual ? "PASS" : "FAIL")}");

    Console.WriteLine("=== Five warm runs each, compression OFF then ON ===");
    foreach (var header in new[] { "identity", "gzip", "br" })
    {
        var warm = new List<Run>();
        var cpu0 = ServerCpu();
        for (var i = 0; i < 5; i++)
        {
            warm.Add(await PostAsync(client, header, big, header));
        }
        var cpuUsed = ServerCpu() - cpu0;
        Console.WriteLine(
            $"Accept-Encoding: {header,-9} wire={warm[0].WireBytes,10:N0}  " +
            $"total avg={warm.Average(w => w.TotalMs),7:F0}ms  " +
            $"ssas avg={warm.Average(w => w.ServerSsasMs),7:F0}ms  " +
            $"non-SSAS avg={warm.Average(w => w.TotalMs - w.ServerSsasMs),6:F0}ms  " +
            $"body avg={warm.Average(w => w.BodyMs),6:F0}ms  " +
            $"server CPU total={cpuUsed.TotalMilliseconds,7:F0}ms ({cpuUsed.TotalMilliseconds / 5:F0}ms/request)");
    }

    Console.WriteLine("=== Two concurrent queries, compression ON ===");
    var procBefore = Process.GetProcessesByName("SsasStudio.Api").FirstOrDefault();
    var cpuBefore = procBefore?.TotalProcessorTime ?? TimeSpan.Zero;
    var wall = Stopwatch.StartNew();
    var pair = await Task.WhenAll(
        PostAsync(NewClient(), "concurrent A", big, "br"),
        PostAsync(NewClient(), "concurrent B", big, "br"));
    wall.Stop();
    var procAfter = Process.GetProcessesByName("SsasStudio.Api").FirstOrDefault();
    var cpuAfter = procAfter?.TotalProcessorTime ?? TimeSpan.Zero;
    foreach (var r in pair) Print(r);
    Console.WriteLine($"wall clock for the pair: {wall.Elapsed.TotalMilliseconds:F0}ms   " +
                      $"server CPU consumed: {(cpuAfter - cpuBefore).TotalMilliseconds:F0}ms");
    Console.WriteLine($"both payloads identical: {Normalize(pair[0].Payload).AsSpan().SequenceEqual(Normalize(pair[1].Payload))}");

    Console.WriteLine();
    Console.WriteLine("=== Error bodies (application/problem+json) must NOT be compressed ===");
    var badJson = """{"stateRevision":1,"runMode":"manual","analysis":{"schemaVersion":1,"modelId":"no-such-model","adapter":"ssas-tabular-dax","rows":[],"columns":[],"measures":[],"filters":[],"totals":{"rows":true,"columns":false,"subtotals":true},"suppression":{"blankRows":true,"blankColumns":true,"zeroRows":false,"zeroColumns":false}}}""";
    var err = await PostAsync(client, "unknown model -> problem+json", badJson, "br, gzip");
    Print(err);
    Console.WriteLine($"body: {Encoding.UTF8.GetString(err.Payload)[..Math.Min(200, err.Payload.Length)]}");
}

Console.WriteLine();
Console.WriteLine("done");

static TimeSpan ServerCpu()
{
    var p = Process.GetProcessesByName("SsasStudio.Api").FirstOrDefault();
    if (p is null) return TimeSpan.Zero;
    p.Refresh();
    return p.TotalProcessorTime;
}

// Blanks the two per-request fields, and ONLY those two. Anything else that differed would
// still fail the gate, which is the point -- this must not become a way to explain away a
// real difference.
static byte[] Normalize(byte[] payload)
{
    var text = Encoding.UTF8.GetString(payload);
    text = System.Text.RegularExpressions.Regex.Replace(
        text, "\"correlationId\":\"[^\"]*\"", "\"correlationId\":\"<normalized>\"");
    text = System.Text.RegularExpressions.Regex.Replace(
        text, "\"elapsed\":\"[^\"]*\"", "\"elapsed\":\"<normalized>\"");
    return Encoding.UTF8.GetBytes(text);
}

sealed record Run(
    string Label,
    int Status,
    string Encoding,
    string Vary,
    long WireBytes,
    long PayloadBytes,
    double HeadersMs,
    double BodyMs,
    double TotalMs,
    double ServerSsasMs,
    byte[] Payload);

internal static class Requests
{
    private const string Model = "income-statements-cube";

    public static string Analysis(int levels, bool subtotals, string? branchFilter = null)
    {
        var rows = new StringBuilder();
        for (var i = 1; i <= Math.Min(levels, 10); i++)
        {
            if (rows.Length > 0) rows.Append(',');
            rows.Append($$"""{"objectId":"level::Responsibility Tree::Responsibility Hierarchy::Responsibility L{{i}}","insertion":"without-details"}""");
        }
        if (levels >= 11)
        {
            rows.Append(',');
            rows.Append("""{"objectId":"level::Responsibility Tree::Responsibility Hierarchy::Responsibility","insertion":"without-details"}""");
        }

        var filters = new StringBuilder();
        filters.Append("""{"objectId":"level::Fiscal Period::All FYs::Year","mode":"include","values":[{"type":"string","key":"FY 2026/27","caption":"FY 2026/27"}]}""");
        if (branchFilter is not null)
        {
            filters.Append(',');
            filters.Append($$"""{"objectId":"level::Responsibility Tree::Responsibility Hierarchy::Responsibility L2","mode":"include","values":[{"type":"string","key":"{{branchFilter}}","caption":"{{branchFilter}}"}]}""");
        }

        var measures = string.Join(",", new[] { "Actual", "Budget", "YTD Budget" }
            .Select(m => $$"""{"objectId":"measure::Measure Group::{{m}}","insertion":"without-details"}"""));

        return "{\"stateRevision\":1,\"runMode\":\"manual\",\"culture\":null,\"analysis\":{"
             + "\"schemaVersion\":1,\"modelId\":\"" + Model + "\",\"adapter\":\"ssas-tabular-dax\","
             + "\"rows\":[" + rows + "],\"columns\":[],\"measures\":[" + measures + "],"
             + "\"filters\":[" + filters + "],"
             + "\"totals\":{\"rows\":true,\"columns\":false,\"subtotals\":" + (subtotals ? "true" : "false") + "},"
             + "\"suppression\":{\"blankRows\":true,\"blankColumns\":true,\"zeroRows\":false,\"zeroColumns\":false}}}";
    }
}
