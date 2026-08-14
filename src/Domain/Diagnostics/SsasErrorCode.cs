namespace SsasStudio.Domain.Diagnostics;

/// <summary>
/// Stable classification for ADOMD.NET failures, independent of the underlying exception
/// message text (which may contain server/internal detail that must not reach
/// unauthenticated or unauthorized callers). See docs/architecture/BACKEND.md "ADOMD handling".
/// </summary>
public enum SsasErrorCode
{
    Unknown = 0,
    AuthenticationFailed,
    AuthorizationDenied,
    ConnectionFailed,
    Timeout,
    Cancelled,
    ModelChanged,
    QuerySyntax,
    ServerUnavailable,

    /// <summary>
    /// CSV/XLSX file generation failed after an already-authorized query result was
    /// produced (TASK-0015, AC-13). Maps to the EXPORT_FAILED stable code
    /// (docs/architecture/API_CONTRACTS.md "Error contract"); never carries the raw
    /// underlying exception message.
    /// </summary>
    ExportFailed,

    /// <summary>
    /// The caller already has <see cref="Query.QueryLimits.MaxConcurrentInteractiveQueriesPerUser"/>
    /// interactive queries in flight (TASK-0016 hardening: previously declared but
    /// unenforced, per TASK-0015's own noted residual finding). Maps to the
    /// QUERY_CONCURRENCY_LIMIT stable code -- a new sibling of QUERY_TOO_LARGE in
    /// docs/architecture/API_CONTRACTS.md's "Error contract" list (that document should be
    /// updated to include it as a follow-up), never QUERY_TOO_LARGE itself, since this is a
    /// concurrency/rate condition, not a query-shape/estimate condition. Thrown by
    /// <c>QueriesController.RunQuery</c> before any SSAS work begins for the rejected
    /// request, so a caller at the cap can never starve out other users' short-lived ADOMD
    /// connections.
    /// </summary>
    ConcurrencyLimitExceeded
}
