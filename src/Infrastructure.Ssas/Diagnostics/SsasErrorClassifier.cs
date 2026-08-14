using Microsoft.AnalysisServices.AdomdClient;
using SsasStudio.Domain.Diagnostics;

namespace SsasStudio.Infrastructure.Ssas.Diagnostics;

/// <summary>
/// Maps low-level ADOMD.NET/BCL exceptions to a stable <see cref="SsasErrorCode"/> and a
/// sanitized message. Never forwards the raw provider exception message (it can contain
/// server names, object names, or other internal detail) to callers; the sanitized
/// message here is what is safe to log and to return in a Problem Details response.
/// See docs/architecture/BACKEND.md "ADOMD handling" and
/// docs/testing/SECURITY_TESTS.md "Secrets and telemetry".
/// </summary>
public static class SsasErrorClassifier
{
    public static SsasOperationException Classify(Exception exception)
    {
        switch (exception)
        {
            case OperationCanceledException:
                return new SsasOperationException(
                    SsasErrorCode.Cancelled,
                    "The SSAS operation was cancelled.",
                    exception);

            case TimeoutException:
                return new SsasOperationException(
                    SsasErrorCode.Timeout,
                    "The SSAS operation timed out.",
                    exception);

            case AdomdConnectionException:
                return new SsasOperationException(
                    SsasErrorCode.ConnectionFailed,
                    "Could not open a connection to the analysis server.",
                    exception);

            case AdomdUnknownResponseException:
            case AdomdErrorResponseException:
                return ClassifyServerResponse(exception);

            case AdomdException:
                return new SsasOperationException(
                    SsasErrorCode.Unknown,
                    "The analysis server rejected the request.",
                    exception);

            default:
                return new SsasOperationException(
                    SsasErrorCode.Unknown,
                    "An unexpected error occurred while contacting the analysis server.",
                    exception);
        }
    }

    private static SsasOperationException ClassifyServerResponse(Exception exception)
    {
        var message = exception.Message ?? string.Empty;

        if (message.Contains("access", StringComparison.OrdinalIgnoreCase)
            && message.Contains("denied", StringComparison.OrdinalIgnoreCase))
        {
            return new SsasOperationException(
                SsasErrorCode.AuthorizationDenied,
                "The effective identity is not authorized for this catalog.",
                exception);
        }

        if (message.Contains("logon", StringComparison.OrdinalIgnoreCase)
            || message.Contains("authenticat", StringComparison.OrdinalIgnoreCase))
        {
            return new SsasOperationException(
                SsasErrorCode.AuthenticationFailed,
                "The analysis server could not authenticate the effective identity.",
                exception);
        }

        return new SsasOperationException(
            SsasErrorCode.QuerySyntax,
            "The analysis server rejected the request as invalid.",
            exception);
    }
}
