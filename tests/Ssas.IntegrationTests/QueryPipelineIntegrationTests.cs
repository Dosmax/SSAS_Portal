using Microsoft.Extensions.Logging.Abstractions;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Ssas.Dax;
using SsasStudio.Infrastructure.Ssas.Metadata;
using SsasStudio.Infrastructure.Ssas.Query;

namespace SsasStudio.Ssas.IntegrationTests;

// Requires a reachable local SSAS instance hosting "Adventure Works Internet Sales".
// Exercises the full validator -> compiler -> executor -> transformer pipeline against
// real metadata and real query execution, proving the whole chain (not just each stage in
// isolation) produces a usable crosstab. This is the closest thing to an end-to-end proof
// of "metadata tree -> shelves -> generated DAX -> result grid" (roadmap "Technical
// alpha" gate) available without a browser.
[Trait("Category", "RequiresSsas")]
public sealed class QueryPipelineIntegrationTests
{
    private static async Task<SsasStudio.Domain.Metadata.ModelMetadata> GetMetadataAsync()
    {
        var metadataService = new AdomdSsasMetadataService(new FakeCallerIdentityAccessor(), NullLogger<AdomdSsasMetadataService>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        return await metadataService.GetMetadataAsync(context, CancellationToken.None);
    }

    private static AnalysisDefinition Definition(
        string rowTable,
        string rowColumn,
        string measureTable,
        string measureName,
        TotalsFlags? totals = null,
        IReadOnlyList<FilterAxisItem>? filters = null) => new(
        1,
        LocalSsasFixture.ConnectionId,
        "ssas-tabular-dax",
        new List<AxisItem> { new($"column::{rowTable}::{rowColumn}", "without-details") },
        Array.Empty<AxisItem>(),
        new List<AxisItem> { new($"measure::{measureTable}::{measureName}", "without-details") },
        filters ?? Array.Empty<FilterAxisItem>(),
        totals ?? new TotalsFlags(false, false, false),
        new SuppressionFlags(true, true, false, false));

    [Fact]
    public async Task Pipeline_KnownGoodAnalysis_ProducesCrosstabWithRealValues()
    {
        var metadata = await GetMetadataAsync();
        var definition = Definition("Product Category", "Product Category Name", "Internet Sales", "Internet Total Sales");
        var limits = QueryLimits.CreateDefault();

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid, string.Join("; ", validation.Failures.Select(f => f.Detail)));

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        Assert.NotEmpty(result.RowAxis);
        Assert.Contains(result.RowAxis, a => a.Values[0] == "Bikes");
        Assert.Single(result.Measures);
        Assert.All(result.Cells, row => Assert.All(row, cell => Assert.Single(cell)));
    }

    [Fact]
    public async Task Pipeline_WithTotals_GrandTotalRow_MatchesSumOfDetailRows()
    {
        var metadata = await GetMetadataAsync();
        var definition = Definition(
            "Product Category", "Product Category Name",
            "Internet Sales", "Internet Total Sales",
            totals: new TotalsFlags(true, false, false));
        var limits = QueryLimits.CreateDefault();

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid);

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        var grandTotalIndex = result.RowAxis.ToList().FindIndex(a => a.IsGrandTotal);
        Assert.True(grandTotalIndex >= 0);

        var grandTotalValue = (decimal)result.Cells[grandTotalIndex][0][0].Raw!;
        var detailSum = result.RowAxis
            .Select((a, i) => (Axis: a, Index: i))
            .Where(x => !x.Axis.IsSubtotal)
            .Sum(x => (decimal)result.Cells[x.Index][0][0].Raw!);

        // The total is evaluated by SSAS, never summed client-side as the primary value;
        // this assertion only cross-checks that SSAS's own grand total is consistent with
        // its own detail rows for a plain additive currency measure (sanity check, not a
        // re-implementation of totals logic).
        Assert.Equal(detailSum, grandTotalValue);
    }

    [Fact]
    public async Task Pipeline_WithIncludeFilter_RestrictsToRequestedMembersOnly()
    {
        var metadata = await GetMetadataAsync();
        var filters = new List<FilterAxisItem>
        {
            new("column::Product Category::Product Category Name", "include", new List<FilterValue> { new("string", "Bikes", "Bikes") })
        };
        var definition = Definition("Product Category", "Product Category Name", "Internet Sales", "Internet Total Sales", filters: filters);
        var limits = QueryLimits.CreateDefault();

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid);

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        Assert.All(result.RowAxis, a => Assert.Equal("Bikes", a.Values[0]));
    }

    [Fact]
    public async Task Pipeline_InvalidAnalysis_UnknownObjectId_FailsValidation_NeverReachesCompiler()
    {
        var metadata = await GetMetadataAsync();
        var definition = Definition("Product Category", "Not A Real Column", "Internet Sales", "Internet Total Sales");

        var validation = new AnalysisValidator().Validate(definition, metadata, QueryLimits.CreateDefault());

        Assert.False(validation.IsValid);
        Assert.Contains(validation.Failures, f => f.Code == ValidationFailureCode.UnknownObject);
    }
    // --- Sorting and Top/Bottom N (TASK-0005) ---
    // These prove the DEFINE VAR TOPN(...)/TREATAS restriction and ORDER BY shapes the
    // compiler emits actually execute against a real SSAS instance and produce correctly
    // ordered/limited results -- not just plausible-looking DAX text. In particular they
    // empirically confirm TOPN's "order" argument semantics (0 = descending/highest
    // first, 1 = ascending/lowest first) that SsasDaxCompiler.BuildTopBottomDefine relies
    // on, against real Adventure Works Internet Sales category sales data.

    [Fact]
    public async Task Pipeline_TopN_ByMeasure_ReturnsExactCountRankedDescending()
    {
        var metadata = await GetMetadataAsync();
        var definition = Definition("Product Category", "Product Category Name", "Internet Sales", "Internet Total Sales") with
        {
            TopBottom = new TopBottomSpec("rows", "measure::Internet Sales::Internet Total Sales", "top", 3)
        };
        var limits = QueryLimits.CreateDefault();

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid, string.Join("; ", validation.Failures.Select(f => f.Detail)));

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        Assert.Equal(3, result.RowAxis.Count);
        Assert.Equal("Bikes", result.RowAxis[0].Values[0]);

        var values = result.RowAxis.Select((a, i) => (decimal)result.Cells[i][0][0].Raw!).ToList();
        for (var i = 1; i < values.Count; i++)
        {
            Assert.True(values[i - 1] >= values[i], "Top N rows must be presented in descending measure order.");
        }
    }

    [Fact]
    public async Task Pipeline_BottomN_ByMeasure_ExcludesLargestCategory_AscendingOrder()
    {
        var metadata = await GetMetadataAsync();
        var definition = Definition("Product Category", "Product Category Name", "Internet Sales", "Internet Total Sales") with
        {
            TopBottom = new TopBottomSpec("rows", "measure::Internet Sales::Internet Total Sales", "bottom", 2)
        };
        var limits = QueryLimits.CreateDefault();

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid, string.Join("; ", validation.Failures.Select(f => f.Detail)));

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        Assert.Equal(2, result.RowAxis.Count);
        Assert.DoesNotContain(result.RowAxis, a => a.Values[0] == "Bikes");

        var values = result.RowAxis.Select((a, i) => (decimal)result.Cells[i][0][0].Raw!).ToList();
        for (var i = 1; i < values.Count; i++)
        {
            Assert.True(values[i - 1] <= values[i], "Bottom N rows must be presented in ascending measure order.");
        }
    }

    [Fact]
    public async Task Pipeline_SortByMeasureDescending_NoTopBottom_OrdersAllRows()
    {
        var metadata = await GetMetadataAsync();
        var definition = Definition("Product Category", "Product Category Name", "Internet Sales", "Internet Total Sales") with
        {
            Sorts = new List<SortSpec> { new("rows", "measure::Internet Sales::Internet Total Sales", "desc") }
        };
        var limits = QueryLimits.CreateDefault();

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid);

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        Assert.Equal("Bikes", result.RowAxis[0].Values[0]);
        var values = result.RowAxis.Select((a, i) => (decimal)result.Cells[i][0][0].Raw!).ToList();
        for (var i = 1; i < values.Count; i++)
        {
            Assert.True(values[i - 1] >= values[i]);
        }
    }

    [Fact]
    public async Task Pipeline_SortByLabelAscending_OrdersAlphabetically()
    {
        var metadata = await GetMetadataAsync();
        var definition = Definition("Product Category", "Product Category Name", "Internet Sales", "Internet Total Sales") with
        {
            Sorts = new List<SortSpec> { new("rows", "column::Product Category::Product Category Name", "asc") }
        };
        var limits = QueryLimits.CreateDefault();

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid);

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        var labels = result.RowAxis.Select(a => a.Values[0]).ToList();
        var sortedLabels = labels.OrderBy(l => l, StringComparer.Ordinal).ToList();
        Assert.Equal(sortedLabels, labels);
    }

    [Fact]
    public async Task Pipeline_SortByMeasure_WithFilterOnOtherAxisColumn_MatchesFilteredTotals_NotUnfilteredTotals()
    {
        var metadata = await GetMetadataAsync();

        // Empirically confirmed real Adventure Works Internet Sales data (see
        // SsasDaxCompiler.AddSortKeyColumn doc comment): unfiltered category totals rank
        // Bikes (~28.3M) >> Accessories (~700,760) > Clothing (~339,772). "Jerseys"
        // (a Clothing subcategory) sells ~172,950.68 while "Cleaners" (an Accessories
        // subcategory) sells only ~7,218.60 -- so restricting Product Subcategory (the
        // OTHER axis for this Rows sort) to just these two members flips the FILTERED
        // ranking to Clothing > Accessories (Bikes has no combination with either
        // filtered subcategory, so it drops out of the result entirely; SUMMARIZECOLUMNS
        // never emits an all-blank row). Before the High-severity fix,
        // AddSortKeyColumn's CALCULATE(measure, ALL(otherAxis)) ignored this Context
        // Filter entirely and would have kept sorting by the UNFILTERED category totals
        // (Accessories before Clothing) -- the wrong order for what is actually
        // displayed.
        var filters = new List<FilterAxisItem>
        {
            new(
                "column::Product Subcategory::Product Subcategory Name",
                "include",
                new List<FilterValue> { new("string", "Jerseys", "Jerseys"), new("string", "Cleaners", "Cleaners") })
        };
        var definition = Definition("Product Category", "Product Category Name", "Internet Sales", "Internet Total Sales", filters: filters) with
        {
            Columns = new List<AxisItem> { new("column::Product Subcategory::Product Subcategory Name", "without-details") },
            Sorts = new List<SortSpec> { new("rows", "measure::Internet Sales::Internet Total Sales", "desc") }
        };
        var limits = QueryLimits.CreateDefault();

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid, string.Join("; ", validation.Failures.Select(f => f.Detail)));

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        Assert.Equal(2, result.RowAxis.Count);
        Assert.Equal("Clothing", result.RowAxis[0].Values[0]);
        Assert.Equal("Accessories", result.RowAxis[1].Values[0]);
    }

    [Fact]
    public async Task Pipeline_TotalsAndSortOnSameAxis_ExecutesSuccessfully_OrdersDetailRowsByMeasure()
    {
        var metadata = await GetMetadataAsync();
        var definition = Definition(
            "Product Category", "Product Category Name",
            "Internet Sales", "Internet Total Sales",
            totals: new TotalsFlags(true, false, false)) with
        {
            Sorts = new List<SortSpec> { new("rows", "measure::Internet Sales::Internet Total Sales", "desc") }
        };
        var limits = QueryLimits.CreateDefault();

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid, string.Join("; ", validation.Failures.Select(f => f.Detail)));

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        // AppendAxis wraps the Rows axis in ROLLUPADDISSUBTOTAL(...) because Totals.Rows
        // is requested, while BuildAxisOrderKeys' ORDER BY still references the plain
        // 'Product Category'[Product Category Name] tie-breaker and the "__sortKeyN"
        // alias -- never the ROLLUPADDISSUBTOTAL(...) wrapper itself. Executing this
        // against real SSAS is the proof that combining Totals with a measure Sort on the
        // same axis never produces an invalid/erroring ORDER BY.
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        var grandTotalIndex = result.RowAxis.ToList().FindIndex(a => a.IsGrandTotal);
        Assert.True(grandTotalIndex >= 0);

        var detailValues = result.RowAxis
            .Select((a, i) => (Axis: a, Index: i))
            .Where(x => !x.Axis.IsSubtotal)
            .Select(x => (decimal)result.Cells[x.Index][0][0].Raw!)
            .ToList();
        for (var i = 1; i < detailValues.Count; i++)
        {
            Assert.True(detailValues[i - 1] >= detailValues[i], "Detail rows must be presented in descending measure order.");
        }

        // Empirically confirmed against real Adventure Works Internet Sales data: the
        // grand total (the sum across every category) is the single largest value, so it
        // sorts first under DESC.
        Assert.Equal(0, grandTotalIndex);
    }

    [Fact]
    public async Task Pipeline_TopBottom_ByUnauthorizedMeasureNotInAnalysis_FailsValidation_NeverReachesCompiler()
    {
        var metadata = await GetMetadataAsync();
        var definition = Definition("Product Category", "Product Category Name", "Internet Sales", "Internet Total Sales") with
        {
            TopBottom = new TopBottomSpec("rows", "measure::Internet Sales::Not A Real Measure", "top", 3)
        };

        var validation = new AnalysisValidator().Validate(definition, metadata, QueryLimits.CreateDefault());

        Assert.False(validation.IsValid);
        Assert.Contains(validation.Failures, f => f.Code == ValidationFailureCode.TopBottomByNotAMeasure);
    }

    // --- TASK-0016 hardening: hard row/cell caps (docs/testing/SECURITY_TESTS.md
    // "Availability controls") ---
    // QueryLimits.MaxSourceRows already has a real-SSAS proof
    // (AdomdQueryExecutorProofTests.ExecuteAsync_SourceRowLimit_TruncatesInsteadOfThrowing).
    // MaxRenderedCells' enforcement logic itself was previously only proven against
    // synthetic/mocked RawQueryResult data (SsasQueryResultTransformerTests, which never
    // touches ADOMD) -- correct for the transformer's pure pivot/trim logic, but it never
    // proved the limit actually gets applied to a real result shape produced by a real
    // SSAS query. This test closes that gap: Product Category x Product Subcategory
    // against real Adventure Works Internet Sales data produces well over 5 rendered
    // cells (dozens of category/subcategory combinations x 1 measure), so a MaxRenderedCells
    // of 5 must genuinely trim the real result, not just a hand-built one.
    [Fact]
    public async Task Pipeline_MaxRenderedCellLimit_RealData_TruncatesToStayWithinLimit()
    {
        var metadata = await GetMetadataAsync();
        var definition = Definition("Product Category", "Product Category Name", "Internet Sales", "Internet Total Sales") with
        {
            Columns = new List<AxisItem> { new("column::Product Subcategory::Product Subcategory Name", "without-details") }
        };
        var limits = QueryLimits.CreateDefault();
        limits.MaxRenderedCells = 5;

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid, string.Join("; ", validation.Failures.Select(f => f.Detail)));

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        // Sanity check that this real query genuinely exceeds the limit before
        // truncation, so a passing assertion below is not vacuous.
        Assert.True(raw.Rows.Count > limits.MaxRenderedCells);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        Assert.True((long)result.RowAxis.Count * result.ColumnAxis.Count <= limits.MaxRenderedCells);
        Assert.True(result.TruncatedByCellLimit);
        Assert.NotEmpty(result.RowAxis);
        Assert.NotEmpty(result.ColumnAxis);
    }

    // TASK-0017: Hierarchy/Level, real-SSAS proof. Inserts level::Date::Calendar::Year on
    // Rows (not column::Date::Calendar Year) against the real local Adventure Works
    // Internet Sales model, executes end to end, and confirms the crosstab groups by
    // "Calendar Year" values correctly -- the same real values the equivalent
    // column::Date::Calendar Year query already proves elsewhere, now reached via the
    // level object ID instead.
    [Fact]
    public async Task Pipeline_LevelOnRows_ResolvesToUnderlyingColumn_GroupsByRealCalendarYearValues()
    {
        var metadata = await GetMetadataAsync();
        var definition = new AnalysisDefinition(
            1,
            LocalSsasFixture.ConnectionId,
            "ssas-tabular-dax",
            new List<AxisItem> { new("level::Date::Calendar::Year", "without-details") },
            Array.Empty<AxisItem>(),
            new List<AxisItem> { new("measure::Internet Sales::Internet Total Sales", "without-details") },
            Array.Empty<FilterAxisItem>(),
            new TotalsFlags(false, false, false),
            new SuppressionFlags(true, true, false, false));
        var limits = QueryLimits.CreateDefault();

        var validation = new AnalysisValidator().Validate(definition, metadata, limits);
        Assert.True(validation.IsValid, string.Join("; ", validation.Failures.Select(f => f.Detail)));

        // The level resolved to the underlying "Calendar Year" column, not a new object
        // kind -- same proof as AnalysisValidatorTests.Validate_VisibleLevel_ResolvesToUnderlyingColumn,
        // now against the real model's own metadata shape.
        var row = Assert.Single(validation.Analysis!.Rows);
        Assert.Equal("Date", row.TableName);
        Assert.Equal("Calendar Year", row.MemberName);

        var plan = new SsasDaxCompiler().Compile(validation.Analysis!, metadata, limits);

        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));
        var raw = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        var result = new SsasQueryResultTransformer().Transform(plan, raw, limits);

        Assert.NotEmpty(result.RowAxis);
        // Adventure Works Internet Sales has real Internet sales activity in calendar year
        // 2013; a plausible-but-wrong "always empty"/miscompiled level query would not.
        Assert.Contains(result.RowAxis, a => a.Values[0] == "2013");
        Assert.Single(result.Measures);
    }
}
