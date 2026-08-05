using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Ssas.Query;

namespace SsasStudio.Ssas.IntegrationTests;

public sealed class SsasQueryResultTransformerTests
{
    private static QueryPlanColumn RowColumn(string table, string column, int index) =>
        new(SsasStudio.Domain.Query.Naming.GroupByReaderName(table, column), QueryPlanColumnRole.RowGroupBy, $"column::{table}::{column}", column, "string", null, index);

    private static QueryPlanColumn ColumnColumn(string table, string column, int index) =>
        new(SsasStudio.Domain.Query.Naming.GroupByReaderName(table, column), QueryPlanColumnRole.ColumnGroupBy, $"column::{table}::{column}", column, "string", null, index);

    private static QueryPlanColumn MeasureColumn(int index, string? formatString = null) =>
        new(SsasStudio.Domain.Query.Naming.AliasReaderName(SsasStudio.Domain.Query.Naming.MeasureAlias(index)), QueryPlanColumnRole.Measure, $"measure::Sales::M{index}", $"M{index}", "decimal", formatString, index);

    private static QueryPlanColumn RowFlag(int index) =>
        new(SsasStudio.Domain.Query.Naming.AliasReaderName(SsasStudio.Domain.Query.Naming.RowTotalFlagAlias(index)), QueryPlanColumnRole.RowTotalFlag, null, null, "boolean", null, index);

    private static readonly SuppressionFlags NoSuppression = new(false, false, false, false);

    private static QueryPlan Plan(IReadOnlyList<QueryPlanColumn> outputColumns, TotalsFlags totals, SuppressionFlags? suppression = null) =>
        new("test-model", "EVALUATE ...", outputColumns, totals, suppression ?? NoSuppression, Array.Empty<string>(), "fp", new QueryPlanEstimatedShape(1, 0, 1));

    [Fact]
    public void Transform_SimpleGrid_PivotsFlatRowsIntoDistinctRowColumnAxes()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Product Category", "Product Category Name", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false));

        var raw = new RawQueryResult(
            new List<string> { "Product Category[Product Category Name]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", 100.5m },
                new object?[] { "Clothing", 20.0m }
            },
            false,
            TimeSpan.FromMilliseconds(10));

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Equal(2, result.RowAxis.Count);
        Assert.Single(result.ColumnAxis);
        Assert.Equal("Bikes", result.RowAxis[0].Values[0]);
        Assert.Equal("Clothing", result.RowAxis[1].Values[0]);
        Assert.Equal(100.5m, result.Cells[0][0][0].Raw);
        Assert.False(result.Cells[0][0][0].IsBlank);
    }

    [Fact]
    public void Transform_SparseCombination_ProducesBlankCell()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            ColumnColumn("Year", "Value", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Year[Value]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", "2012", 100m },
                new object?[] { "Clothing", "2013", 20m }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Equal(2, result.RowAxis.Count);
        Assert.Equal(2, result.ColumnAxis.Count);
        // Bikes/2013 never occurred in the raw rows -> must be a blank cell, not missing.
        var bikesRowIndex = result.RowAxis.ToList().FindIndex(a => a.Values[0] == "Bikes");
        var year2013ColIndex = result.ColumnAxis.ToList().FindIndex(a => a.Values[0] == "2013");
        Assert.True(result.Cells[bikesRowIndex][year2013ColIndex][0].IsBlank);
    }

    [Fact]
    public void Transform_TotalsWithSubtotalsFalse_KeepsOnlyDetailAndGrandTotal()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            RowFlag(0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(true, false, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "[__rowTotal0]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", false, 100m },
                new object?[] { "Clothing", false, 20m },
                new object?[] { null, true, 120m } // grand total row
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Equal(3, result.RowAxis.Count);
        Assert.Contains(result.RowAxis, a => a.IsGrandTotal);
        Assert.DoesNotContain(result.RowAxis, a => a.IsSubtotal && !a.IsGrandTotal);
    }

    [Fact]
    public void Transform_TotalsWithSubtotalsTrue_KeepsIntermediateSubtotalRows()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            RowColumn("Subcategory", "Name", 1),
            RowFlag(0),
            RowFlag(1),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(true, false, true));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Subcategory[Name]", "[__rowTotal0]", "[__rowTotal1]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", "Mountain", false, false, 10m },
                new object?[] { "Bikes", null, false, true, 10m }, // per-category subtotal
                new object?[] { null, null, true, true, 10m } // grand total
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Equal(3, result.RowAxis.Count);
        Assert.Contains(result.RowAxis, a => a.IsSubtotal && !a.IsGrandTotal);
        Assert.Contains(result.RowAxis, a => a.IsGrandTotal);
    }

    [Fact]
    public void Transform_GenuinelyNullDetailValue_IsNotFlaggedAsRolledUp()
    {
        // Finding 3 (code-reviewer): a genuinely-null detail-level dimension value (a
        // real blank/unknown Subcategory for "Bikes") must be distinguishable from a
        // subtotal-rollup placeholder purely via the per-field FieldIsRolledUp signal --
        // never by inferring from Values being null, since both cases produce a null
        // Values entry.
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            RowColumn("Subcategory", "Name", 1),
            RowFlag(0),
            RowFlag(1),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(true, false, true));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Subcategory[Name]", "[__rowTotal0]", "[__rowTotal1]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                // A genuine blank/unknown Subcategory value -- both per-field total
                // flags are false, so this is NOT a subtotal rollup despite Values[1]
                // being null.
                new object?[] { "Bikes", null, false, false, 10m },
                new object?[] { "Bikes", "Mountain", false, false, 5m },
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        var blankSubcategory = result.RowAxis.Single(a => a.Values[0] == "Bikes" && a.Values[1] == null);
        Assert.False(blankSubcategory.IsSubtotal);
        Assert.False(blankSubcategory.FieldIsRolledUp[0]);
        Assert.False(blankSubcategory.FieldIsRolledUp[1]);
    }

    [Fact]
    public void Transform_SubtotalRow_FlagsOnlyTheRolledUpFieldAsRolledUp()
    {
        // The counterpart to the test above: a genuine per-category subtotal row (Bikes'
        // own rollup across Subcategory) DOES set FieldIsRolledUp for the rolled-up field
        // (Subcategory), while the still-present Category field is not rolled up.
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            RowColumn("Subcategory", "Name", 1),
            RowFlag(0),
            RowFlag(1),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(true, false, true));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Subcategory[Name]", "[__rowTotal0]", "[__rowTotal1]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", "Mountain", false, false, 5m },
                new object?[] { "Bikes", null, false, true, 5m }, // per-category subtotal
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        var subtotal = result.RowAxis.Single(a => a.IsSubtotal && !a.IsGrandTotal);
        Assert.False(subtotal.FieldIsRolledUp[0]);
        Assert.True(subtotal.FieldIsRolledUp[1]);
    }

    [Fact]
    public void Transform_MeasureWithCurrencyFormatString_ProducesFormattedDisplayText()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            MeasureColumn(0, "\\$#,0.00")
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "[m0]" },
            new List<IReadOnlyList<object?>> { new object?[] { "Bikes", 1234.5m } },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Equal("$1,234.50", result.Cells[0][0][0].Display);
    }

    [Fact]
    public void Transform_NullMeasureValue_IsBlank_NotZero()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "[m0]" },
            new List<IReadOnlyList<object?>> { new object?[] { "Bikes", null } },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.True(result.Cells[0][0][0].IsBlank);
        Assert.Null(result.Cells[0][0][0].Raw);
    }

    [Fact]
    public void Transform_RowAxisTruncation_WarnsAndCaps()
    {
        var outputColumns = new List<QueryPlanColumn> { RowColumn("Category", "Name", 0), MeasureColumn(0) };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false));

        var rows = Enumerable.Range(0, 10).Select(i => (IReadOnlyList<object?>)new object?[] { $"Cat{i}", (decimal)i }).ToList();
        var raw = new RawQueryResult(new List<string> { "Category[Name]", "[m0]" }, rows, false, TimeSpan.Zero);

        var limits = QueryLimits.CreateDefault();
        limits.MaxVisibleAxisItems = 3;

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        Assert.Equal(3, result.RowAxis.Count);
        Assert.True(result.TruncatedByRowLimit);
        Assert.Contains(result.Warnings, w => w.Contains("truncated", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Transform_CellLimitExceededWithSingleRow_TrimsColumnsToo()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            ColumnColumn("Year", "Value", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false));

        // A single row combined with 20 distinct columns * 1 measure = 20 rendered cells,
        // which exceeds a MaxRenderedCells of 5. Row-trimming alone cannot help (only one
        // row exists), so columns must be trimmed to stay within the limit.
        var rows = Enumerable.Range(0, 20)
            .Select(i => (IReadOnlyList<object?>)new object?[] { "OnlyCategory", $"Y{i}", (decimal)i })
            .ToList();
        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Year[Value]", "[m0]" },
            rows,
            false,
            TimeSpan.Zero);

        var limits = QueryLimits.CreateDefault();
        limits.MaxRenderedCells = 5;

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        Assert.Single(result.RowAxis);
        Assert.True(result.ColumnAxis.Count <= 5);
        Assert.True(result.TruncatedByCellLimit);
        Assert.True((long)result.RowAxis.Count * result.ColumnAxis.Count <= limits.MaxRenderedCells);
        Assert.Contains(result.Warnings, w => w.Contains("rendered-cell limit", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Transform_BlankRowSuppression_HidesRowsWhereEveryCellIsBlankAcrossAllColumnsAndMeasures()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            ColumnColumn("Year", "Value", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false), new SuppressionFlags(true, false, false, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Year[Value]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", "2012", 100m },
                new object?[] { "Bikes", "2013", 50m },
                new object?[] { "EmptyCat", "2012", null }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Contains(result.RowAxis, a => a.Values[0] == "Bikes");
        Assert.DoesNotContain(result.RowAxis, a => a.Values[0] == "EmptyCat");
        Assert.Contains(result.Warnings, w => w.Contains("suppress", StringComparison.OrdinalIgnoreCase) && w.Contains("row", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Transform_ZeroRowSuppression_HidesRowsWhereEveryNonBlankCellIsNumericZero()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            ColumnColumn("Year", "Value", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false), new SuppressionFlags(false, false, true, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Year[Value]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", "2012", 100m },
                new object?[] { "Bikes", "2013", 50m },
                new object?[] { "ZeroCat", "2012", 0m },
                new object?[] { "ZeroCat", "2013", 0m }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Contains(result.RowAxis, a => a.Values[0] == "Bikes");
        Assert.DoesNotContain(result.RowAxis, a => a.Values[0] == "ZeroCat");
    }

    [Fact]
    public void Transform_ZeroRowSuppression_HidesRowWithMixOfZeroAndBlankCellsButNoNonZeroValue()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            ColumnColumn("Year", "Value", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false), new SuppressionFlags(false, false, true, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Year[Value]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", "2012", 100m },
                new object?[] { "Bikes", "2013", 50m },
                new object?[] { "MixedCat", "2012", 0m }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.DoesNotContain(result.RowAxis, a => a.Values[0] == "MixedCat");
    }

    [Fact]
    public void Transform_ZeroRowSuppression_NeverHidesAPurelyBlankRow_WhenZeroRowsIsTheOnlyFlagSet()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            ColumnColumn("Year", "Value", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false), new SuppressionFlags(false, false, true, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Year[Value]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", "2012", 100m },
                new object?[] { "BlankCat", "2012", null }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Contains(result.RowAxis, a => a.Values[0] == "BlankCat");
    }

    [Fact]
    public void Transform_BlankColumnSuppression_HidesColumnsWhereEveryCellIsBlank()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            ColumnColumn("Year", "Value", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false), new SuppressionFlags(false, true, false, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Year[Value]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", "2012", 100m },
                new object?[] { "Clothing", "2012", 20m },
                new object?[] { "Bikes", "2013", null }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Contains(result.ColumnAxis, a => a.Values[0] == "2012");
        Assert.DoesNotContain(result.ColumnAxis, a => a.Values[0] == "2013");
        Assert.Contains(result.Warnings, w => w.Contains("suppress", StringComparison.OrdinalIgnoreCase) && w.Contains("column", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Transform_Suppression_NeverHidesSubtotalOrGrandTotalRows()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            RowFlag(0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(true, false, false), new SuppressionFlags(true, false, true, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "[__rowTotal0]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", false, 100m },
                new object?[] { null, true, 0m }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Contains(result.RowAxis, a => a.IsGrandTotal);
    }

    [Fact]
    public void Transform_SuppressionFlagsAllFalse_KeepsBlankAndZeroRowsUnchanged()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", 100m },
                new object?[] { "ZeroCat", 0m }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Equal(2, result.RowAxis.Count);
    }

    [Fact]
    public void Transform_RowAndColumnSuppressionBothActive_EachEvaluatedAgainstTheOriginalOtherAxis_NotCascaded()
    {
        // ZeroRows (rows) and BlankColumns (columns) are both active simultaneously.
        // "ZeroCat" qualifies for ZeroRows suppression (every non-blank cell across BOTH
        // columns is a genuine zero). Column "2013"'s only non-blank cell across the
        // ORIGINAL row set is ZeroCat's own (zero, non-blank) cell -- if column
        // suppression were wrongly cascaded (evaluated against the already-row-suppressed
        // kept rows instead of the original full row set), "2013" would look entirely
        // blank once ZeroCat is removed and get wrongly suppressed too, even though
        // BlankColumns alone must never remove a column that had a real (zero, non-blank)
        // value anywhere in the original data.
        //
        // (BlankRows + BlankColumns together cannot expose this cascading bug: a row that
        // qualifies for BlankRows is, by definition, blank everywhere, so it can never be
        // the sole source of any column's only real data -- removing it can never change
        // any column's blank-ness. Mixed flags are required to actually prove
        // independence, which is why this test uses ZeroRows + BlankColumns instead.)
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            ColumnColumn("Year", "Value", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false), new SuppressionFlags(false, true, true, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Year[Value]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", "2012", 100m },
                new object?[] { "ZeroCat", "2012", 0m },
                new object?[] { "ZeroCat", "2013", 0m }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.DoesNotContain(result.RowAxis, a => a.Values[0] == "ZeroCat");
        Assert.Contains(result.ColumnAxis, a => a.Values[0] == "2013");
        Assert.Contains(result.RowAxis, a => a.Values[0] == "Bikes");
        Assert.Contains(result.ColumnAxis, a => a.Values[0] == "2012");
    }

    [Fact]
    public void Transform_SparseWideCrosstabWithSuppressionActive_CompletesQuicklyAndSuppressesCorrectly()
    {
        // Models the sparse/wide attack surface from the security-reviewer finding: many
        // distinct row AND column members driven purely by the number of actual fact rows
        // (bounded by QueryLimits.MaxSourceRows), arranged as a "diagonal" so almost every
        // rows x columns combination is a miss -- the worst case for a naive
        // O(distinctRows * distinctColumns) suppression pass. ApplySuppression must cost
        // roughly O(actual fact rows) instead.
        const int diagonalSize = 1000;

        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Category", "Name", 0),
            ColumnColumn("Year", "Value", 0),
            MeasureColumn(0)
        };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false), new SuppressionFlags(true, true, false, false));

        var rows = new List<IReadOnlyList<object?>>(diagonalSize + 2);
        for (var i = 0; i < diagonalSize; i++)
        {
            rows.Add(new object?[] { $"Row{i}", $"Col{i}", (decimal)(i + 1) });
        }

        // One genuinely all-blank row (paired to an existing column) and one genuinely
        // all-blank column (paired to an existing row) -- both must still be suppressed
        // correctly despite the diagonal's large distinct-member cardinality.
        rows.Add(new object?[] { "EmptyRow", "Col0", null });
        rows.Add(new object?[] { "Row0", "EmptyColumn", null });

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "Year[Value]", "[m0]" },
            rows,
            false,
            TimeSpan.Zero);

        // Raise the axis-count/rendered-cell limits well above this fixture's size so
        // MaxVisibleAxisItems/MaxRenderedCells truncation (an unrelated, pre-existing
        // concern) never masks which specific rows/columns suppression itself kept.
        var limits = QueryLimits.CreateDefault();
        limits.MaxVisibleAxisItems = diagonalSize + 10;
        limits.MaxRenderedCells = (diagonalSize + 10) * (diagonalSize + 10);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);
        stopwatch.Stop();

        Assert.DoesNotContain(result.RowAxis, a => a.Values[0] == "EmptyRow");
        Assert.DoesNotContain(result.ColumnAxis, a => a.Values[0] == "EmptyColumn");
        Assert.Contains(result.RowAxis, a => a.Values[0] == "Row0");
        Assert.Contains(result.RowAxis, a => a.Values[0] == $"Row{diagonalSize - 1}");
        Assert.Contains(result.ColumnAxis, a => a.Values[0] == "Col0");
        Assert.Contains(result.ColumnAxis, a => a.Values[0] == $"Col{diagonalSize - 1}");

        // Generous bound proving the single-pass rewrite stays fast for a wide sparse
        // axis, without asserting big-O directly (per docs/TESTING.md conventions).
        Assert.True(stopwatch.ElapsedMilliseconds < 5000, $"Suppression took {stopwatch.ElapsedMilliseconds}ms, expected under 5000ms.");
    }

    [Fact]
    public void Transform_SourceRowTruncationFlag_AddsWarning()
    {
        var outputColumns = new List<QueryPlanColumn> { RowColumn("Category", "Name", 0), MeasureColumn(0) };
        var plan = Plan(outputColumns, new TotalsFlags(false, false, false));

        var raw = new RawQueryResult(
            new List<string> { "Category[Name]", "[m0]" },
            new List<IReadOnlyList<object?>> { new object?[] { "Bikes", 1m } },
            true,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Contains(result.Warnings, w => w.Contains("Source rows", StringComparison.OrdinalIgnoreCase));
    }
}
