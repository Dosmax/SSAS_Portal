using SsasStudio.Infrastructure.Ssas.Query;

namespace SsasStudio.Ssas.IntegrationTests;

/// <summary>
/// TASK-0030. The totals state matrix, in one place, because the compiler and the
/// transformer both depend on agreeing about it: the compiler emits flag columns from this
/// decision and the transformer reads them back with it.
/// </summary>
public sealed class AxisRollupTests
{
    [Theory]
    // Grand total off, subtotals off: nothing to roll up.
    [InlineData(3, false, false, AxisRollupMode.None)]
    // Grand total on, subtotals off: the whole axis as ONE group -- the case that used to
    // ask SSAS for every intermediate granularity and then discard it.
    [InlineData(3, true, false, AxisRollupMode.Grouped)]
    // Grand total on, subtotals on: a rollup per level, unchanged.
    [InlineData(3, true, true, AxisRollupMode.PerLevel)]
    // Grand total OFF, subtotals ON: intermediate subtotals, no grand total. Defined by the
    // PO after TASK-0030 reported the state as undefined; the two controls are independent
    // and all four combinations are real.
    [InlineData(3, false, true, AxisRollupMode.PerLevelWithoutGrandTotal)]
    public void ModeFor_FollowsTheTotalsMatrix(int fields, bool totals, bool subtotals, AxisRollupMode expected)
    {
        Assert.Equal(expected, AxisRollup.ModeFor(fields, totals, subtotals));
    }

    [Fact]
    public void ModeFor_EmptyAxis_NeverRollsUp()
    {
        Assert.Equal(AxisRollupMode.None, AxisRollup.ModeFor(0, totalsRequested: true, subtotalsRequested: true));
    }

    [Fact]
    public void ModeFor_SingleField_IsGroupedWhenAGrandTotalIsWanted()
    {
        // One field has no intermediate level to subtotal, so its only rollup IS the grand
        // total. Both modes would emit the same DAX; Grouped keeps it on one path.
        Assert.Equal(AxisRollupMode.Grouped, AxisRollup.ModeFor(1, totalsRequested: true, subtotalsRequested: true));
    }

    [Fact]
    public void ModeFor_SingleFieldWithSubtotalsButNoGrandTotal_RollsNothingUp()
    {
        // Nothing is grouped beneath a single field, so there is no intermediate level to
        // subtotal. Emitting one would duplicate the detail row, which the state's own rules
        // forbid.
        Assert.Equal(AxisRollupMode.None, AxisRollup.ModeFor(1, totalsRequested: false, subtotalsRequested: true));
    }

    [Fact]
    public void FieldIndexForFlag_MapsAFlagToTheFieldItDescribes()
    {
        // Without a grand total the outermost field is not rolled up, so the first flag
        // describes field 1. Reading flags positionally would shift them all inwards.
        Assert.Equal(1, AxisRollup.FieldIndexForFlag(AxisRollupMode.PerLevelWithoutGrandTotal, 0));
        Assert.Equal(2, AxisRollup.FieldIndexForFlag(AxisRollupMode.PerLevelWithoutGrandTotal, 1));
        Assert.Equal(0, AxisRollup.FieldIndexForFlag(AxisRollupMode.PerLevel, 0));
        Assert.Equal(3, AxisRollup.FieldIndexForFlag(AxisRollupMode.PerLevel, 3));
        Assert.Equal(0, AxisRollup.FieldIndexForFlag(AxisRollupMode.Grouped, 0));
    }

    [Theory]
    [InlineData(5, 4)]
    [InlineData(2, 1)]
    public void FlagCountFor_WithoutAGrandTotal_LeavesTheOutermostFieldUnflagged(int fields, int expected)
    {
        Assert.Equal(expected, AxisRollup.FlagCountFor(AxisRollupMode.PerLevelWithoutGrandTotal, fields));
    }

    [Theory]
    [InlineData(AxisRollupMode.None, 5, 0)]
    [InlineData(AxisRollupMode.Grouped, 5, 1)]
    [InlineData(AxisRollupMode.PerLevel, 5, 5)]
    public void FlagCountFor_MatchesWhatTheCompilerEmits(AxisRollupMode mode, int fields, int expected)
    {
        Assert.Equal(expected, AxisRollup.FlagCountFor(mode, fields));
    }
}
