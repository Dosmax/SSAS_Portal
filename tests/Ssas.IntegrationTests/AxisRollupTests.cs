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
    // Grand total OFF, subtotals ON: a state the UI can express whose semantics this product
    // has never defined. Pinned to today's behavior (no rollup) rather than guessed at; see
    // TASK-0030's "reported, not decided" note.
    [InlineData(3, false, true, AxisRollupMode.None)]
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
    public void ModeFor_SingleField_IsGroupedEvenWithSubtotalsOn()
    {
        // One field has no intermediate level to subtotal, so its only rollup IS the grand
        // total. Both modes would emit the same DAX; Grouped keeps it on one path.
        Assert.Equal(AxisRollupMode.Grouped, AxisRollup.ModeFor(1, totalsRequested: true, subtotalsRequested: true));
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
