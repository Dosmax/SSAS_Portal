using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SsasStudio.Api.Correlation;
using SsasStudio.Domain.Diagnostics;

namespace SsasStudio.Api.ErrorHandling;

// Converts SsasOperationException (and anything unexpected) into RFC 7807 Problem
// Details with one of the stable codes from docs/architecture/API_CONTRACTS.md
// "Error contract". Never includes the raw provider exception message, connection
// string, query text, or stack trace in the response body.
public sealed class SsasExceptionHandler : IExceptionHandler
{
    private readonly ILogger<SsasExceptionHandler> _logger;

    // IExceptionHandler is registered as a singleton by AddExceptionHandler<T>, so the
    // per-request ICorrelationIdAccessor (scoped) must be resolved from
    // HttpContext.RequestServices inside TryHandleAsync rather than constructor-injected.
    public SsasExceptionHandler(ILogger<SsasExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, code, title) = Classify(exception);
        var correlationId = httpContext.RequestServices.GetRequiredService<ICorrelationIdAccessor>().CorrelationId;

        _logger.LogError(
            exception,
            "Unhandled request failure. correlationId={CorrelationId} code={Code} status={Status}",
            correlationId, code, status);

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Type = $"https://ssas-studio/problems/{code}",
            Extensions =
            {
                ["code"] = code,
                ["correlationId"] = correlationId
            }
        };

        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
        return true;
    }

    private static (int Status, string Code, string Title) Classify(Exception exception)
    {
        if (exception is SsasOperationException ssasException)
        {
            return ssasException.ErrorCode switch
            {
                SsasErrorCode.AuthenticationFailed => (403, "MODEL_ACCESS_DENIED", "Access denied."),
                SsasErrorCode.AuthorizationDenied => (403, "MODEL_ACCESS_DENIED", "Access denied."),
                SsasErrorCode.ConnectionFailed => (503, "SSAS_UNAVAILABLE", "The analysis server is unavailable."),
                SsasErrorCode.ServerUnavailable => (503, "SSAS_UNAVAILABLE", "The analysis server is unavailable."),
                SsasErrorCode.Timeout => (504, "QUERY_TIMEOUT", "The request timed out."),
                SsasErrorCode.Cancelled => (400, "QUERY_CANCELLED", "The request was cancelled."),
                SsasErrorCode.ModelChanged => (409, "MODEL_OBJECT_CHANGED", "The model changed since the request was built."),
                SsasErrorCode.QuerySyntax => (400, "INVALID_ANALYSIS", "The request could not be processed."),
                SsasErrorCode.ExportFailed => (500, "EXPORT_FAILED", "The export could not be generated."),
                SsasErrorCode.ConcurrencyLimitExceeded => (429, "QUERY_CONCURRENCY_LIMIT", "Too many concurrent queries for this user."),
                _ => (500, "UNEXPECTED_ERROR", "An unexpected error occurred.")
            };
        }

        if (exception is OperationCanceledException)
        {
            return (400, "QUERY_CANCELLED", "The request was cancelled.");
        }

        return (500, "UNEXPECTED_ERROR", "An unexpected error occurred.");
    }
}
