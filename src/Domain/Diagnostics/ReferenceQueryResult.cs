namespace SsasStudio.Domain.Diagnostics;

/// <summary>
/// Result of the fixed, whitelisted reference DAX proof query. There is exactly one
/// reference query per model, defined server-side; no client input ever contributes to
/// its text (see docs/architecture/DAX_COMPILER.md "Safety and reliability" and the
/// project rule "never accept arbitrary user DAX").
/// </summary>
public sealed record ReferenceQueryResult(
    IReadOnlyList<string> ColumnNames,
    IReadOnlyList<IReadOnlyList<object?>> Rows,
    TimeSpan Elapsed);
