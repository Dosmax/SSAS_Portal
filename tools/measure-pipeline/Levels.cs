using System.Diagnostics;
using System.IO.Compression;

// Picks the algorithm and level from measurement rather than from reputation. TASK-0035's
// first configuration preferred Brotli at CompressionLevel.Fastest on the assumption that it
// beats gzip on both ratio and CPU. Measured against the real payload, it does not: .NET maps
// Brotli Fastest to quality 1, which is far weaker than gzip's fastest level.
internal static class Levels
{
    public static void Run(string path)
    {
        var payload = File.ReadAllBytes(path);
        Console.WriteLine($"payload: {payload.LongLength:N0} bytes ({payload.LongLength / 1024.0 / 1024.0:F2} MB)");
        Console.WriteLine();
        Console.WriteLine($"{"algorithm",-10} {"level",-14} {"compressed",12} {"ratio",8} {"cpu ms",8}");

        foreach (var level in new[] { CompressionLevel.Fastest, CompressionLevel.Optimal, CompressionLevel.SmallestSize })
        {
            Measure("gzip", level, payload, (dst, l) => new GZipStream(dst, l, leaveOpen: true));
            Measure("brotli", level, payload, (dst, l) => new BrotliStream(dst, l, leaveOpen: true));
        }
    }

    private static void Measure(string name, CompressionLevel level, byte[] payload, Func<Stream, CompressionLevel, Stream> make)
    {
        // Three passes, best time kept: a single pass on a shared machine measures whatever
        // else the OS was doing as much as it measures the codec.
        long compressed = 0;
        var best = double.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            using var dst = new MemoryStream();
            var sw = Stopwatch.StartNew();
            using (var codec = make(dst, level))
            {
                codec.Write(payload, 0, payload.Length);
            }
            sw.Stop();
            best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
            compressed = dst.Length;
        }

        Console.WriteLine($"{name,-10} {level,-14} {compressed,12:N0} {(double)payload.LongLength / compressed,7:F1}x {best,8:F0}");
    }
}
