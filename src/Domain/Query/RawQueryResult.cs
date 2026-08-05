using SsasStudio.Domain.Identity;

namespace SsasStudio.Domain.Query;

/// <summary>
/// The raw shape returned by <see cref="ISsasQueryExecutor"/>: reader column names (must
/// match <see cref="QueryPlanColumn.ReaderName"/>) plus typed row values exactly as
/// materialized from ADOMD.NET (already fully read; the reader/connection are disposed
/// before this is returned, per docs/architecture/BACKEND.md "Dispose reader before
/// connection"). Values are CLR-typed (string/long/double/decimal/bool/DateTime/null);
/// nothing here is DAX or SQL text.
/// </summary>
public sealed record RawQueryResult(
    IReadOnlyList<string> ColumnNames,
    IReadOnlyList<IReadOnlyList<object?>> Rows,
    bool TruncatedBySourceRowLimit,
    TimeSpan Elapsed);

/// <summary>
/// Executes exactly the <see cref="QueryPlan.Dax"/> text produced by
/// <see cref="IDaxCompiler"/> — never anything else. There is no overload that accepts
/// raw DAX text from a caller; the only way to obtain a <see cref="QueryPlan"/> is
/// through the validator + compiler pipeline (see docs/architecture/DAX_COMPILER.md).
/// </summary>
public interface ISsasQueryExecutor
{
    Task<RawQueryResult> ExecuteAsync(EngineContext context, QueryPlan plan, QueryLimits limits, CancellationToken cancellationToken);
}
