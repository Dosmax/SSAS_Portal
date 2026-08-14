using SsasStudio.Domain.Query;

namespace SsasStudio.Infrastructure.Ssas.Query;

/// <summary>
/// How much rollup an axis asks SSAS for (TASK-0030). One decision, read by the compiler
/// when it builds <c>ROLLUPADDISSUBTOTAL</c> and by the transformer when it reads the flags
/// back, so the two can never disagree about what a flag column means.
/// </summary>
public enum AxisRollupMode
{
    /// <summary>No totals requested: plain group-by columns, no flag columns.</summary>
    None,

    /// <summary>
    /// One rollup per level. SSAS returns every intermediate granularity, which is what
    /// subtotals are.
    /// </summary>
    PerLevel,

    /// <summary>
    /// The whole axis rolled up as ONE group, via <c>ROLLUPGROUP</c>: detail rows plus a
    /// single grand-total row, and one flag column for the axis rather than one per level.
    /// </summary>
    Grouped,

    /// <summary>
    /// Intermediate subtotals with NO grand total: every field EXCEPT the outermost is rolled
    /// up, so SSAS returns a subtotal at each intermediate level but never the all-blank row.
    ///
    /// The grand total is excluded in the PLAN, not filtered out of the result. The row that
    /// would BE the grand total is the one where the outermost field is rolled up too, so
    /// leaving that field out of the rollup means it is never computed -- one granularity
    /// fewer, and every consumer (grid, CSV, XLSX) sees the same result without any of them
    /// having to know to hide a row.
    /// </summary>
    PerLevelWithoutGrandTotal
}

/// <summary>
/// Picks the rollup mode for an axis from the analysis's own totals flags.
///
/// Before TASK-0030 the compiler read <c>Totals.Rows</c>/<c>Totals.Columns</c> alone and
/// always rolled up every level, so turning "Show subtotals" off changed nothing about the
/// query: SSAS computed every intermediate granularity and the transformer then discarded
/// the ones the user had switched off. Measured on the corporate model, an 11-level
/// hierarchy returned 19,085 rows of which 16,148 were rollups nobody would see, and the
/// query took 11-15 seconds against 2.7 seconds for the same detail with no totals.
/// </summary>
public static class AxisRollup
{
    /// <param name="fieldCount">Fields on this axis. Zero means there is nothing to roll up.</param>
    /// <param name="totalsRequested">This axis's own grand-total flag.</param>
    /// <param name="subtotalsRequested">The analysis-wide subtotals flag, shared by both axes.</param>
    public static AxisRollupMode ModeFor(int fieldCount, bool totalsRequested, bool subtotalsRequested)
    {
        if (fieldCount == 0)
        {
            return AxisRollupMode.None;
        }

        // A single field has no intermediate level to subtotal -- nothing is grouped beneath
        // it to total up. Its only possible rollup IS the grand total, so subtotals alone
        // produce nothing here, and emitting one anyway would duplicate the detail row.
        if (fieldCount == 1)
        {
            return totalsRequested ? AxisRollupMode.Grouped : AxisRollupMode.None;
        }

        if (!totalsRequested)
        {
            return subtotalsRequested ? AxisRollupMode.PerLevelWithoutGrandTotal : AxisRollupMode.None;
        }

        return subtotalsRequested ? AxisRollupMode.PerLevel : AxisRollupMode.Grouped;
    }

    /// <summary>
    /// How many flag columns the axis carries. Per-level rollup reports one flag per field;
    /// a grouped rollup reports one for the whole axis.
    /// </summary>
    public static int FlagCountFor(AxisRollupMode mode, int fieldCount) => mode switch
    {
        AxisRollupMode.PerLevel => fieldCount,
        // The outermost field is left out of the rollup, which is exactly what stops the
        // grand total existing, so it carries no flag.
        AxisRollupMode.PerLevelWithoutGrandTotal => fieldCount - 1,
        AxisRollupMode.Grouped => 1,
        _ => 0
    };

    /// <summary>
    /// Which axis field a flag column describes. Per-level rollups number their flags from
    /// field 0; a rollup without a grand total starts at field 1, because field 0 is not
    /// rolled up at all; a grouped rollup's single flag stands for the whole axis and is
    /// reported against field 0.
    /// </summary>
    public static int FieldIndexForFlag(AxisRollupMode mode, int flagOrdinal) =>
        mode == AxisRollupMode.PerLevelWithoutGrandTotal ? flagOrdinal + 1 : flagOrdinal;
}
