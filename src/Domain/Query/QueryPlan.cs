namespace SsasStudio.Domain.Query;

public enum QueryPlanColumnRole
{
    RowGroupBy,
    ColumnGroupBy,
    Measure,
    RowTotalFlag,
    ColumnTotalFlag,

    /// <summary>
    /// A synthesized named expression present in the compiled DAX purely so an
    /// <c>ORDER BY</c> clause can reference a measure-based sort/Top-Bottom-N ranking
    /// value by alias (docs/architecture/DAX_COMPILER.md "Sorting and Top/Bottom").
    /// <see cref="SsasStudio.Infrastructure.Ssas.Query.IQueryResultTransformer"/>
    /// deliberately never reads a column with this role into a cell or axis value — it
    /// exists only to shape presentation order server-side.
    /// </summary>
    SortKey
}

/// <summary>
/// One column of the compiled DAX's expected result shape. <paramref name="ReaderName"/>
/// is the exact, deterministic column name the ADOMD reader will expose for this column
/// (see <see cref="SsasStudio.Domain.Query.Naming"/>); the transformer looks columns up
/// by this name rather than by ordinal position, since SUMMARIZECOLUMNS's own output
/// column ordering groups all group-by columns first, then all generated
/// measure/total-flag columns, which is easy to get wrong by hand.
/// </summary>
public sealed record QueryPlanColumn(
    string ReaderName,
    QueryPlanColumnRole Role,
    string? ObjectId,
    string? Caption,
    string DataType,
    string? FormatString,
    int? AxisFieldIndex);

public sealed record QueryPlanEstimatedShape(int RowFieldCount, int ColumnFieldCount, int MeasureCount);

/// <summary>
/// Deterministic, safe-to-execute DAX plus everything the executor/transformer need to
/// run it and interpret the result. The only way to obtain one of these is
/// <see cref="IDaxCompiler.Compile"/> given an already-<see cref="IAnalysisValidator"/>-approved
/// <see cref="ValidatedAnalysis"/>; nothing else in the system builds DAX text.
/// </summary>
public sealed record QueryPlan(
    string ModelId,
    string Dax,
    IReadOnlyList<QueryPlanColumn> OutputColumns,
    TotalsFlags Totals,
    SuppressionFlags Suppression,
    IReadOnlyList<string> Warnings,
    string Fingerprint,
    QueryPlanEstimatedShape EstimatedShape);

public interface IDaxCompiler
{
    QueryPlan Compile(ValidatedAnalysis analysis, Metadata.ModelMetadata metadata, QueryLimits limits);
}
