namespace SsasStudio.Domain.Diagnostics;

/// <summary>
/// Thrown by the SSAS infrastructure layer after classifying a lower-level ADOMD.NET
/// exception. Carries only a stable code and a sanitized message safe to log or return
/// in a Problem Details response; never carries the raw provider exception message,
/// connection string, or query text.
/// </summary>
public sealed class SsasOperationException : Exception
{
    public SsasErrorCode ErrorCode { get; }

    public SsasOperationException(SsasErrorCode errorCode, string sanitizedMessage, Exception? inner = null)
        : base(sanitizedMessage, inner)
    {
        ErrorCode = errorCode;
    }
}
