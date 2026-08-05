using SsasStudio.Domain.Query;

namespace SsasStudio.Domain.Export;

/// <summary>
/// POST /exports request body (docs/architecture/API_CONTRACTS.md "POST /exports").
/// <paramref name="Analysis"/> is the exact same semantic <see cref="AnalysisDefinition"/>
/// shape POST /queries already accepts -- object IDs and typed filter values only, never
/// DAX text, table names, or column names supplied free-form; it is re-validated and
/// re-compiled by the same <see cref="IAnalysisValidator"/>/<see cref="IDaxCompiler"/>
/// pipeline POST /queries uses (see <c>ExportsController</c>). <paramref name="Format"/>
/// must be exactly "csv" or "xlsx" (<see cref="ExportFormatExtensions.TryParse"/>);
/// anything else is rejected as INVALID_ANALYSIS. <paramref name="Name"/> is an optional
/// display name (e.g. the currently open saved analysis's own name) used only to derive
/// the downloaded file's name -- never used for authorization, and sanitized before ever
/// reaching a filename or HTTP header (see <c>ExportsController.SanitizeFileName</c>).
/// </summary>
public sealed record ExportRequest(AnalysisDefinition Analysis, string Format, string? Name = null);
