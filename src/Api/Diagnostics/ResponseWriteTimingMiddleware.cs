namespace SsasStudio.Api.Diagnostics;

/// <summary>
/// Times the phase AFTER the action returns -- JSON serialization, any compression, and the
/// write to the wire -- and records how many bytes actually left the server (TASK-0033).
///
/// A timer inside the controller cannot see this: the action returns an object and ASP.NET
/// serializes it afterwards. Without measuring here, that whole phase lands in the gap
/// between "action duration" and "request duration" and gets attributed to whatever the last
/// guess was, which is exactly the mistake TASK-0031 made.
///
/// Serialization and the write are reported TOGETHER, deliberately. The serializer writes
/// incrementally into the response stream, so the two interleave; splitting them would need a
/// buffering step that changes the very cost being measured. Reporting one number and saying
/// what is in it beats reporting two numbers that are not real.
///
/// Byte counts and durations only, never content.
/// </summary>
public sealed class ResponseWriteTimingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ResponseWriteTimingMiddleware> _logger;

    public ResponseWriteTimingMiddleware(RequestDelegate next, ILogger<ResponseWriteTimingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Only the query and export paths are large enough for this to be interesting, and
        // measuring every request would add noise to logs for no benefit.
        if (!context.Request.Path.StartsWithSegments("/api/v1/queries")
            && !context.Request.Path.StartsWithSegments("/api/v1/exports"))
        {
            await _next(context);
            return;
        }

        var counting = new CountingStream(context.Response.Body);
        context.Response.Body = counting;

        var requestStart = System.Diagnostics.Stopwatch.GetTimestamp();
        long actionDoneAt = 0;

        // Fires once the response has been decided but before the body is written, which is
        // the closest observable boundary to "the action finished".
        context.Response.OnStarting(() =>
        {
            actionDoneAt = System.Diagnostics.Stopwatch.GetTimestamp();
            return Task.CompletedTask;
        });

        try
        {
            await _next(context);
        }
        finally
        {
            var end = System.Diagnostics.Stopwatch.GetTimestamp();
            var totalMs = System.Diagnostics.Stopwatch.GetElapsedTime(requestStart, end).TotalMilliseconds;
            var writeMs = actionDoneAt == 0
                ? 0
                : System.Diagnostics.Stopwatch.GetElapsedTime(actionDoneAt, end).TotalMilliseconds;

            _logger.LogInformation(
                "Response write. path={Path} status={Status} totalMs={TotalMs:F0} serializeAndWriteMs={WriteMs:F0} bytes={Bytes} encoding={Encoding}",
                context.Request.Path.Value,
                context.Response.StatusCode,
                totalMs,
                writeMs,
                counting.BytesWritten,
                context.Response.Headers.ContentEncoding.ToString() is { Length: > 0 } enc ? enc : "identity");

            context.Response.Body = counting.Inner;
        }
    }

    /// <summary>
    /// Counts bytes as they pass through, without buffering them. Buffering would change the
    /// cost this middleware exists to measure.
    /// </summary>
    private sealed class CountingStream : Stream
    {
        public CountingStream(Stream inner) => Inner = inner;

        public Stream Inner { get; }

        public long BytesWritten { get; private set; }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => Inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => Inner.FlushAsync(cancellationToken);

        public override void Write(byte[] buffer, int offset, int count)
        {
            BytesWritten += count;
            Inner.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            BytesWritten += buffer.Length;
            Inner.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            BytesWritten += count;
            return Inner.WriteAsync(buffer, offset, count, cancellationToken);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            BytesWritten += buffer.Length;
            return Inner.WriteAsync(buffer, cancellationToken);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
