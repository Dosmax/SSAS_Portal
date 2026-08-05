using System.Text.RegularExpressions;

namespace SsasStudio.Api.Correlation;

// Ensures every request has a correlation id, generating one when the caller did not
// supply one, and echoing it back on the response. Sanitized-logging evidence (
// docs/architecture/SECURITY.md "Secrets and telemetry") is keyed on this id, never on
// result values or filter contents.
public sealed class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-Id";

    // TASK-0016 hardening: the correlation ID flows verbatim into ~10 ILogger structured
    // log calls across the SSAS infrastructure layer and is reflected back on the
    // response header, so an unvalidated client-supplied value is a log-injection
    // (embedded CR/LF forging fake log lines) and minor amplification vector. Restricted
    // to a bounded, opaque-token shape -- alphanumeric plus hyphen, which comfortably
    // covers a GUID/UUID in any common format -- before it is ever used anywhere. Any
    // value that doesn't match (including one containing CR/LF, or an oversized one) is
    // ignored and a fresh server-side one is generated instead, exactly the same way as
    // when the header is absent.
    private static readonly Regex ValidCorrelationId = new("^[A-Za-z0-9-]{1,64}$", RegexOptions.Compiled);

    private readonly RequestDelegate _next;

    public CorrelationIdMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, ICorrelationIdAccessor accessor)
    {
        var correlationId = context.Request.Headers.TryGetValue(HeaderName, out var provided)
                             && !string.IsNullOrWhiteSpace(provided)
                             && ValidCorrelationId.IsMatch(provided.ToString())
            ? provided.ToString()
            : Guid.NewGuid().ToString("n");

        accessor.CorrelationId = correlationId;
        context.Response.Headers[HeaderName] = correlationId;

        await _next(context);
    }
}
