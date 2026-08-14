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
    Grouped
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
        if (fieldCount == 0 || !totalsRequested)
        {
            // Subtotals without a grand total is a state the UI can express and this
            // codebase has never defined (see TASK-0030). Today it produces no rollup at
            // all, and that behavior is preserved here deliberately rather than guessed at:
            // emitting per-level rollups and then dropping the grand-total row would be a
            // new product decision, not a bug fix.
            return AxisRollupMode.None;
        }

        // A single field has no intermediate level to subtotal: its only rollup IS the grand
        // total, so both modes would emit the same one flag and the same one extra row.
        // Grouped keeps that case on one code path.
        return subtotalsRequested && fieldCount > 1 ? AxisRollupMode.PerLevel : AxisRollupMode.Grouped;
    }

    /// <summary>
    /// How many flag columns the axis carries. Per-level rollup reports one flag per field;
    /// a grouped rollup reports one for the whole axis.
    /// </summary>
    public static int FlagCountFor(AxisRollupMode mode, int fieldCount) => mode switch
    {
        AxisRollupMode.PerLevel => fieldCount,
        AxisRollupMode.Grouped => 1,
        _ => 0
    };
}
