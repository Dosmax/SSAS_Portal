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

    // --- TASK-0030: reading back a GROUPED rollup ------------------------------------
    //
    // A grouped rollup carries ONE flag for the whole axis. Read with the per-level rule
    // (All() over an array sized to the field count), the grand total's remaining N-1
    // entries are false, so it is classified as an intermediate subtotal and then dropped by
    // the very filter that exists to hide intermediate subtotals. The total disappears and
    // the result is indistinguishable from a query with no totals at all -- which is exactly
    // what the first measurement of this shape produced, and why "the row counts matched" was
    // not proof of anything.

    private static QueryPlanColumn ColumnFlag(int index) =>
        new(SsasStudio.Domain.Query.Naming.AliasReaderName(SsasStudio.Domain.Query.Naming.ColumnTotalFlagAlias(index)), QueryPlanColumnRole.ColumnTotalFlag, null, null, "boolean", null, index);

    /// <summary>
    /// Two row fields, one grouped flag: detail rows plus the single all-blank grand total,
    /// which is what ROLLUPADDISSUBTOTAL(ROLLUPGROUP(a, b), "__rowTotal0") returns.
    /// </summary>
    private static (QueryPlan Plan, RawQueryResult Raw) GroupedRowsFixture()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Product", "Category", 0),
            RowColumn("Product", "Subcategory", 1),
            RowFlag(0),
            MeasureColumn(0)
        };

        var plan = Plan(outputColumns, new TotalsFlags(Rows: true, Columns: false, Subtotals: false));

        var raw = new RawQueryResult(
            new List<string> { "Product[Category]", "Product[Subcategory]", "[__rowTotal0]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { null, null, true, 300m },
                new object?[] { "Bikes", "Road", false, 100m },
                new object?[] { "Bikes", "Mountain", false, 120m },
                new object?[] { "Clothing", "Gloves", false, 80m }
            },
            false,
            TimeSpan.FromMilliseconds(10));

        return (plan, raw);
    }

    [Fact]
    public void Transform_GroupedRollup_KeepsTheGrandTotal()
    {
        var (plan, raw) = GroupedRowsFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        var grandTotals = result.RowAxis.Where(r => r.IsGrandTotal).ToList();
        Assert.Single(grandTotals);
        Assert.Equal(4, result.RowAxis.Count);
    }

    [Fact]
    public void Transform_GroupedRollup_PutsTheGrandTotalFirstAndCarriesItsValue()
    {
        var (plan, raw) = GroupedRowsFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.True(result.RowAxis[0].IsGrandTotal);
        Assert.Equal(300m, result.Cells[0][0][0].Raw);
    }

    [Fact]
    public void Transform_GroupedRollup_ReportsTheGrandTotalAsRolledUpInEveryField()
    {
        // The per-field flags drive indentation and drill affordances downstream, so they
        // must describe the ROW, not the wire format that happened to carry one flag.
        var (plan, raw) = GroupedRowsFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        var total = result.RowAxis.Single(r => r.IsGrandTotal);
        Assert.Equal(new[] { true, true }, total.FieldIsRolledUp);
    }

    [Fact]
    public void Transform_GroupedRollup_LeavesEveryDetailRowUntouched()
    {
        var (plan, raw) = GroupedRowsFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        var details = result.RowAxis.Where(r => !r.IsGrandTotal).ToList();
        Assert.Equal(3, details.Count);
        Assert.All(details, d => Assert.False(d.IsSubtotal));
        Assert.Equal(
            new[] { "Bikes|Road", "Bikes|Mountain", "Clothing|Gloves" },
            details.Select(d => string.Join("|", d.Values)).ToArray());
    }

    [Fact]
    public void Transform_GroupedRollup_ProducesNoIntermediateSubtotal()
    {
        var (plan, raw) = GroupedRowsFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.DoesNotContain(result.RowAxis, r => r.IsSubtotal && !r.IsGrandTotal);
    }

    [Fact]
    public void Transform_PerLevelRollup_IsUnchangedByTheGroupedPath()
    {
        // Subtotals ON: the old reading rule still applies, flag per field, and an
        // intermediate subtotal is still an intermediate subtotal.
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Product", "Category", 0),
            RowColumn("Product", "Subcategory", 1),
            RowFlag(0),
            RowFlag(1),
            MeasureColumn(0)
        };

        var plan = Plan(outputColumns, new TotalsFlags(Rows: true, Columns: false, Subtotals: true));

        var raw = new RawQueryResult(
            new List<string> { "Product[Category]", "Product[Subcategory]", "[__rowTotal0]", "[__rowTotal1]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { null, null, true, true, 300m },
                new object?[] { "Bikes", null, false, true, 220m },
                new object?[] { "Bikes", "Road", false, false, 100m },
                new object?[] { "Bikes", "Mountain", false, false, 120m }
            },
            false,
            TimeSpan.FromMilliseconds(10));

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Single(result.RowAxis, r => r.IsGrandTotal);
        Assert.Single(result.RowAxis, r => r.IsSubtotal && !r.IsGrandTotal);
        Assert.Equal(4, result.RowAxis.Count);
    }

    [Fact]
    public void Transform_GroupedRollupOnColumns_BehavesLikeRows()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            ColumnColumn("Geography", "Country", 0),
            ColumnColumn("Geography", "City", 1),
            ColumnFlag(0),
            MeasureColumn(0)
        };

        var plan = Plan(outputColumns, new TotalsFlags(Rows: false, Columns: true, Subtotals: false));

        var raw = new RawQueryResult(
            new List<string> { "Geography[Country]", "Geography[City]", "[__colTotal0]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { null, null, true, 300m },
                new object?[] { "Canada", "Vancouver", false, 180m },
                new object?[] { "Canada", "Toronto", false, 120m }
            },
            false,
            TimeSpan.FromMilliseconds(10));

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Single(result.ColumnAxis, c => c.IsGrandTotal);
        Assert.Equal(3, result.ColumnAxis.Count);
        Assert.DoesNotContain(result.ColumnAxis, c => c.IsSubtotal && !c.IsGrandTotal);
    }

    [Fact]
    public void Transform_GroupedRollupOnBothAxes_KeepsBothGrandTotals()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Product", "Category", 0),
            RowColumn("Product", "Subcategory", 1),
            ColumnColumn("Geography", "Country", 0),
            ColumnColumn("Geography", "City", 1),
            RowFlag(0),
            ColumnFlag(0),
            MeasureColumn(0)
        };

        var plan = Plan(outputColumns, new TotalsFlags(Rows: true, Columns: true, Subtotals: false));

        var raw = new RawQueryResult(
            new List<string>
            {
                "Product[Category]", "Product[Subcategory]", "Geography[Country]", "Geography[City]",
                "[__rowTotal0]", "[__colTotal0]", "[m0]"
            },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { null, null, null, null, true, true, 300m },
                new object?[] { null, null, "Canada", "Vancouver", true, false, 180m },
                new object?[] { "Bikes", "Road", null, null, false, true, 100m },
                new object?[] { "Bikes", "Road", "Canada", "Vancouver", false, false, 100m }
            },
            false,
            TimeSpan.FromMilliseconds(10));

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Single(result.RowAxis, r => r.IsGrandTotal);
        Assert.Single(result.ColumnAxis, c => c.IsGrandTotal);
    }

    // Coverage gaps named by the independent code review: suppression and truncation had no
    // test alongside a grouped rollup, and both read the total flags.

    [Fact]
    public void Transform_GroupedRollup_BlankSuppressionNeverRemovesTheGrandTotal()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Product", "Category", 0),
            RowColumn("Product", "Subcategory", 1),
            RowFlag(0),
            MeasureColumn(0)
        };

        var plan = Plan(
            outputColumns,
            new TotalsFlags(Rows: true, Columns: false, Subtotals: false),
            new SuppressionFlags(BlankRows: true, BlankColumns: false, ZeroRows: false, ZeroColumns: false));

        var raw = new RawQueryResult(
            new List<string> { "Product[Category]", "Product[Subcategory]", "[__rowTotal0]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { null, null, true, 220m },
                new object?[] { "Bikes", "Road", false, 100m },
                // An all-blank detail row: suppression's actual target.
                new object?[] { "Bikes", "Gravel", false, null },
                new object?[] { "Bikes", "Mountain", false, 120m }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Single(result.RowAxis, r => r.IsGrandTotal);
        Assert.Equal(3, result.RowAxis.Count);
        Assert.DoesNotContain(result.RowAxis, r => r.Values.SequenceEqual(new[] { "Bikes", "Gravel" }));
    }

    [Fact]
    public void Transform_GroupedRollup_ZeroSuppressionNeverRemovesTheGrandTotal()
    {
        // A grand total of zero is a fact about the data, not an empty row. Suppression
        // removes rows that carry nothing; the total carries the answer.
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Product", "Category", 0),
            RowColumn("Product", "Subcategory", 1),
            RowFlag(0),
            MeasureColumn(0)
        };

        var plan = Plan(
            outputColumns,
            new TotalsFlags(Rows: true, Columns: false, Subtotals: false),
            new SuppressionFlags(BlankRows: false, BlankColumns: false, ZeroRows: true, ZeroColumns: false));

        var raw = new RawQueryResult(
            new List<string> { "Product[Category]", "Product[Subcategory]", "[__rowTotal0]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { null, null, true, 0m },
                new object?[] { "Bikes", "Road", false, 100m },
                new object?[] { "Bikes", "Gravel", false, 0m }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Single(result.RowAxis, r => r.IsGrandTotal);
        Assert.DoesNotContain(result.RowAxis, r => r.Values.SequenceEqual(new[] { "Bikes", "Gravel" }));
    }

    [Fact]
    public void Transform_GroupedRollup_TruncationKeepsTheGrandTotalAndStillWarns()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Product", "Category", 0),
            RowFlag(0),
            MeasureColumn(0)
        };

        var plan = Plan(outputColumns, new TotalsFlags(Rows: true, Columns: false, Subtotals: false));

        var rows = new List<IReadOnlyList<object?>> { new object?[] { null, true, 45m } };
        rows.AddRange(Enumerable.Range(0, 10).Select(i => (IReadOnlyList<object?>)new object?[] { $"Cat{i}", false, (decimal)i }));
        var raw = new RawQueryResult(new List<string> { "Product[Category]", "[__rowTotal0]", "[m0]" }, rows, false, TimeSpan.Zero);

        var limits = QueryLimits.CreateDefault();
        limits.MaxVisibleAxisItems = 3;

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        // The total leads the axis, so a cap that keeps the first N keeps it -- and the
        // warning still fires, because rows really were dropped.
        Assert.Equal(3, result.RowAxis.Count);
        Assert.True(result.RowAxis[0].IsGrandTotal);
        Assert.True(result.TruncatedByRowLimit);
    }

    // --- The fourth totals state: subtotals with no grand total ----------------------
    //
    // Field 0 is not rolled up, so the flag list starts at field 1 and no row can have every
    // field rolled up. Reading the flags positionally instead of by their field index would
    // shift each one inwards and turn an L1 subtotal into an L0 one.

    private static QueryPlanColumn RowFlagForField(int fieldIndex) =>
        new(SsasStudio.Domain.Query.Naming.AliasReaderName(SsasStudio.Domain.Query.Naming.RowTotalFlagAlias(fieldIndex)), QueryPlanColumnRole.RowTotalFlag, null, null, "boolean", null, fieldIndex);

    private static (QueryPlan Plan, RawQueryResult Raw) NoGrandTotalFixture()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            RowColumn("Product", "Category", 0),
            RowColumn("Product", "Subcategory", 1),
            RowFlagForField(1),
            MeasureColumn(0)
        };

        var plan = Plan(outputColumns, new TotalsFlags(Rows: false, Columns: false, Subtotals: true));

        var raw = new RawQueryResult(
            new List<string> { "Product[Category]", "Product[Subcategory]", "[__rowTotal1]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Bikes", null, true, 220m },
                new object?[] { "Bikes", "Road", false, 100m },
                new object?[] { "Bikes", "Mountain", false, 120m },
                new object?[] { "Clothing", null, true, 80m },
                new object?[] { "Clothing", "Gloves", false, 80m },
                // A genuine (Blank) member: null VALUE, but not rolled up.
                new object?[] { "Clothing", null, false, 15m }
            },
            false,
            TimeSpan.Zero);

        return (plan, raw);
    }

    [Fact]
    public void Transform_NoGrandTotal_KeepsEveryIntermediateSubtotal()
    {
        var (plan, raw) = NoGrandTotalFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Equal(2, result.RowAxis.Count(r => r.IsSubtotal));
        Assert.Equal(new[] { "Bikes", "Clothing" }, result.RowAxis.Where(r => r.IsSubtotal).Select(r => r.Values[0]).ToArray());
    }

    [Fact]
    public void Transform_NoGrandTotal_HasNoGrandTotal()
    {
        var (plan, raw) = NoGrandTotalFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.DoesNotContain(result.RowAxis, r => r.IsGrandTotal);
    }

    [Fact]
    public void Transform_NoGrandTotal_LosesNoLeafRowAndChangesNoValue()
    {
        var (plan, raw) = NoGrandTotalFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        var leafIndexes = Enumerable.Range(0, result.RowAxis.Count).Where(i => !result.RowAxis[i].IsSubtotal).ToList();
        Assert.Equal(4, leafIndexes.Count);
        Assert.Equal(
            new[] { "Bikes|Road", "Bikes|Mountain", "Clothing|Gloves", "Clothing|" },
            leafIndexes.Select(i => string.Join("|", result.RowAxis[i].Values)).ToArray());

        Assert.Equal(
            new object?[] { 100m, 120m, 80m, 15m },
            leafIndexes.Select(i => result.Cells[i][0][0].Raw).ToArray());
    }

    [Fact]
    public void Transform_NoGrandTotal_TellsAStructuralRollupApartFromARealBlankMember()
    {
        // Both rows carry a null Subcategory. Only one of them is a rollup, and the flag --
        // not the nullness -- is what says so.
        var (plan, raw) = NoGrandTotalFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        var nullSubcategoryRows = result.RowAxis.Where(r => r.Values[1] is null).ToList();
        Assert.Equal(3, nullSubcategoryRows.Count);
        Assert.Equal(2, nullSubcategoryRows.Count(r => r.IsSubtotal));

        var realBlank = nullSubcategoryRows.Single(r => !r.IsSubtotal);
        Assert.Equal("Clothing", realBlank.Values[0]);
        Assert.Equal(new[] { false, false }, realBlank.FieldIsRolledUp);
    }

    [Fact]
    public void Transform_NoGrandTotal_PlacesEachFlagAgainstTheFieldItDescribes()
    {
        var (plan, raw) = NoGrandTotalFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        var subtotal = result.RowAxis.First(r => r.IsSubtotal);
        // Field 0 keeps its value and is NOT rolled up; field 1 is. Reading positionally would
        // produce [true, false] and label an L1 subtotal as an L0 one.
        Assert.Equal(new[] { false, true }, subtotal.FieldIsRolledUp);
    }

    [Fact]
    public void Transform_NoGrandTotal_KeepsParentAndChildrenContiguous()
    {
        var (plan, raw) = NoGrandTotalFixture();

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        // Each subtotal leads its own branch, and no branch is re-entered.
        var categories = result.RowAxis.Select(r => r.Values[0]).ToArray();
        Assert.Equal(new[] { "Bikes", "Bikes", "Bikes", "Clothing", "Clothing", "Clothing" }, categories);
        Assert.True(result.RowAxis[0].IsSubtotal);
        Assert.True(result.RowAxis[3].IsSubtotal);
    }

    [Fact]
    public void Transform_NoGrandTotal_OnColumns_BehavesLikeRows()
    {
        var outputColumns = new List<QueryPlanColumn>
        {
            ColumnColumn("Geography", "Country", 0),
            ColumnColumn("Geography", "City", 1),
            new(SsasStudio.Domain.Query.Naming.AliasReaderName(SsasStudio.Domain.Query.Naming.ColumnTotalFlagAlias(1)), QueryPlanColumnRole.ColumnTotalFlag, null, null, "boolean", null, 1),
            MeasureColumn(0)
        };

        var plan = Plan(outputColumns, new TotalsFlags(Rows: false, Columns: false, Subtotals: true));

        var raw = new RawQueryResult(
            new List<string> { "Geography[Country]", "Geography[City]", "[__colTotal1]", "[m0]" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Canada", null, true, 300m },
                new object?[] { "Canada", "Vancouver", false, 180m },
                new object?[] { "Canada", "Toronto", false, 120m }
            },
            false,
            TimeSpan.Zero);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, QueryLimits.CreateDefault());

        Assert.Single(result.ColumnAxis, c => c.IsSubtotal);
        Assert.DoesNotContain(result.ColumnAxis, c => c.IsGrandTotal);
        Assert.Equal(3, result.ColumnAxis.Count);
    }
}
