namespace SsasStudio.Api.Exports;

/// <summary>
/// Wire shape returned by POST /exports and GET /exports/{id}
/// (docs/architecture/API_CONTRACTS.md "POST /exports"/"GET /exports/{id}"). <c>Status</c>
/// is always "completed": generation is synchronous inline (see
/// <c>Controllers.ExportsController</c>'s doc comment), so by the time a job exists at all
/// it already finished successfully -- a failure never produces a row, it produces an
/// EXPORT_FAILED Problem Details response instead.
/// </summary>
public sealed record ExportStatusResponse(
    Guid Id,
    string Name,
    string Format,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc);
