using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Ssas.Dax;

namespace SsasStudio.Ssas.IntegrationTests;

public sealed class SsasDaxCompilerTests
{
    private static ModelMetadata Metadata() => new(
        "test-model",
        "TestCube",
        new List<TableMetadata>
        {
            new("Product Category", true, new List<ColumnMetadata> { new("Product Category Name", "string", true) }, Array.Empty<MeasureMetadata>(), Array.Empty<HierarchyMetadata>()),
            new("Product Subcategory", true, new List<ColumnMetadata> { new("Product Subcategory Name", "string", true) }, Array.Empty<MeasureMetadata>(), Array.Empty<HierarchyMetadata>()),
            new("Internet Sales", true, Array.Empty<ColumnMetadata>(), new List<MeasureMetadata> { new("Internet Total Sales", true, "decimal", "$#,0.00") }, Array.Empty<HierarchyMetadata>())
        },
        DateTimeOffset.UtcNow);

    private static ValidatedAnalysis Analysis(
        IReadOnlyList<ResolvedFieldItem>? rows = null,
        IReadOnlyList<ResolvedFieldItem>? columns = null,
        IReadOnlyList<ResolvedFilterItem>? filters = null,
        TotalsFlags? totals = null,
        IReadOnlyList<ResolvedFieldItem>? measures = null)
    {
        var measure = new ResolvedFieldItem(ResolvedAxis.Measures, 0, "measure::Internet Sales::Internet Total Sales", AnalysisObjectKind.Measure, "Internet Sales", "Internet Total Sales", "decimal", "$#,0.00");
        return new ValidatedAnalysis(
            "test-model",
            rows ?? Array.Empty<ResolvedFieldItem>(),
            columns ?? Array.Empty<ResolvedFieldItem>(),
            measures ?? new List<ResolvedFieldItem> { measure },
            filters ?? Array.Empty<ResolvedFilterItem>(),
            totals ?? new TotalsFlags(false, false, false),
            new SuppressionFlags(true, true, false, false));
    }

    private static ResolvedFieldItem CategoryRow(int index = 0) =>
        new(ResolvedAxis.Rows, index, "column::Product Category::Product Category Name", AnalysisObjectKind.Column, "Product Category", "Product Category Name", "string", null);

    private static ResolvedFieldItem ProductNameRow(int index = 2) =>
        new(ResolvedAxis.Rows, index, "column::Product::Product Name", AnalysisObjectKind.Column, "Product", "Product Name", "string", null);

    private static ResolvedFieldItem SubcategoryRow(int index = 1) =>
        new(ResolvedAxis.Rows, index, "column::Product Subcategory::Product Subcategory Name", AnalysisObjectKind.Column, "Product Subcategory", "Product Subcategory Name", "string", null);

    [Fact]
    public void Compile_BaselineShape_IsEvaluateSummarizeColumns()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() });

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.StartsWith("EVALUATE\nSUMMARIZECOLUMNS(", plan.Dax);
        Assert.Contains("'Product Category'[Product Category Name]", plan.Dax);
        Assert.Contains("\"m0\", [Internet Total Sales]", plan.Dax);
    }

    [Fact]
    public void Compile_RowsBeforeColumnsBeforeFiltersBeforeMeasures_DeterministicOrdering()
    {
        var filters = new List<ResolvedFilterItem>
        {
            new("column::Product Subcategory::Product Subcategory Name", "Product Subcategory", "Product Subcategory Name", "string", "include", new List<ResolvedFilterValue> { new("Road Bikes", "string") })
        };
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow() },
            columns: new List<ResolvedFieldItem> { new(ResolvedAxis.Columns, 0, "column::Product Subcategory::Product Subcategory Name", AnalysisObjectKind.Column, "Product Subcategory", "Product Subcategory Name", "string", null) },
            filters: filters);

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        var rowsIndex = plan.Dax.IndexOf("'Product Category'", StringComparison.Ordinal);
        var colsIndex = plan.Dax.IndexOf("'Product Subcategory'[Product Subcategory Name]", StringComparison.Ordinal);
        var filterIndex = plan.Dax.IndexOf("TREATAS", StringComparison.Ordinal);
        var measureIndex = plan.Dax.IndexOf("\"m0\"", StringComparison.Ordinal);

        Assert.True(rowsIndex >= 0);
        Assert.True(colsIndex > rowsIndex);
        Assert.True(filterIndex > colsIndex);
        Assert.True(measureIndex > filterIndex);
    }

    [Fact]
    public void Compile_IncludeFilter_UsesTreatAs()
    {
        var filters = new List<ResolvedFilterItem>
        {
            new("column::Product Category::Product Category Name", "Product Category", "Product Category Name", "string", "include", new List<ResolvedFilterValue> { new("Bikes", "string"), new("Clothing", "string") })
        };
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() }, filters: filters);

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("TREATAS({\"Bikes\", \"Clothing\"}, 'Product Category'[Product Category Name])", plan.Dax);
    }

    [Fact]
    public void Compile_ExcludeFilter_UsesFilterAllNotIn()
    {
        var filters = new List<ResolvedFilterItem>
        {
            new("column::Product Category::Product Category Name", "Product Category", "Product Category Name", "string", "exclude", new List<ResolvedFilterValue> { new("Bikes", "string") })
        };
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() }, filters: filters);

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("FILTER(ALL('Product Category'[Product Category Name]), NOT('Product Category'[Product Category Name] IN {\"Bikes\"}))", plan.Dax);
    }

    [Fact]
    public void Compile_EmptyFilterValues_EmitsNoFilterExpression()
    {
        var filters = new List<ResolvedFilterItem>
        {
            new("column::Product Category::Product Category Name", "Product Category", "Product Category Name", "string", "include", Array.Empty<ResolvedFilterValue>())
        };
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() }, filters: filters);

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.DoesNotContain("TREATAS", plan.Dax);
        Assert.DoesNotContain("FILTER(ALL(", plan.Dax);
    }

    [Fact]
    public void Compile_TotalsRequested_WrapsAllRowFieldsInOneRollupAddIsSubtotal()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(true, false, true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("ROLLUPADDISSUBTOTAL('Product Category'[Product Category Name], \"__rowTotal0\", 'Product Subcategory'[Product Subcategory Name], \"__rowTotal1\")", plan.Dax);
        Assert.Contains(plan.OutputColumns, c => c.Role == QueryPlanColumnRole.RowTotalFlag && c.ReaderName == "[__rowTotal0]");
        Assert.Contains(plan.OutputColumns, c => c.Role == QueryPlanColumnRole.RowTotalFlag && c.ReaderName == "[__rowTotal1]");
    }

    [Fact]
    public void Compile_TotalsNotRequested_EmitsPlainGroupByColumns_NoRollup()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() }, totals: new TotalsFlags(false, false, false));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.DoesNotContain("ROLLUPADDISSUBTOTAL", plan.Dax);
    }

    [Fact]
    public void Compile_MeasureAlias_IsStableTechnicalToken_NotRawCaption()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() });

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        var measureColumn = Assert.Single(plan.OutputColumns, c => c.Role == QueryPlanColumnRole.Measure);
        Assert.Equal("[m0]", measureColumn.ReaderName);
        Assert.DoesNotContain("Internet Total Sales", measureColumn.ReaderName);
    }

    [Fact]
    public void Compile_OutputColumns_GroupByReaderName_MatchesTableColumnConvention()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() });

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        var rowColumn = Assert.Single(plan.OutputColumns, c => c.Role == QueryPlanColumnRole.RowGroupBy);
        Assert.Equal("Product Category[Product Category Name]", rowColumn.ReaderName);
    }

    [Fact]
    public void Compile_Fingerprint_IsDeterministic_ForSameInput()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() });
        var metadata = Metadata();

        var plan1 = new SsasDaxCompiler().Compile(analysis, metadata, QueryLimits.CreateDefault());
        var plan2 = new SsasDaxCompiler().Compile(analysis, metadata, QueryLimits.CreateDefault());

        Assert.Equal(plan1.Fingerprint, plan2.Fingerprint);
    }

    [Fact]
    public void Compile_Fingerprint_ChangesWhenSemanticStateChanges()
    {
        var metadata = Metadata();
        var withRows = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() });
        var withDifferentRows = Analysis(rows: new List<ResolvedFieldItem> { SubcategoryRow(0) });

        var plan1 = new SsasDaxCompiler().Compile(withRows, metadata, QueryLimits.CreateDefault());
        var plan2 = new SsasDaxCompiler().Compile(withDifferentRows, metadata, QueryLimits.CreateDefault());

        Assert.NotEqual(plan1.Fingerprint, plan2.Fingerprint);
    }

    [Fact]
    public void Compile_Fingerprint_IsInvariantToFilterAndFilterValueOrder()
    {
        var metadata = Metadata();
        var filterA = new ResolvedFilterItem(
            "column::Product Category::Product Category Name",
            "Product Category",
            "Product Category Name",
            "string",
            "include",
            new List<ResolvedFilterValue> { new("Bikes", "string"), new("Clothing", "string") });
        var filterB = new ResolvedFilterItem(
            "column::Product Subcategory::Product Subcategory Name",
            "Product Subcategory",
            "Product Subcategory Name",
            "string",
            "include",
            new List<ResolvedFilterValue> { new("Road Bikes", "string") });

        var filterAValuesReversed = new ResolvedFilterItem(
            filterA.ObjectId,
            filterA.TableName,
            filterA.ColumnName,
            filterA.DataType,
            filterA.Mode,
            new List<ResolvedFilterValue> { new("Clothing", "string"), new("Bikes", "string") });

        var analysisInOrder = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow() },
            filters: new List<ResolvedFilterItem> { filterA, filterB });
        var analysisFiltersReordered = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow() },
            filters: new List<ResolvedFilterItem> { filterB, filterAValuesReversed });

        var plan1 = new SsasDaxCompiler().Compile(analysisInOrder, metadata, QueryLimits.CreateDefault());
        var plan2 = new SsasDaxCompiler().Compile(analysisFiltersReordered, metadata, QueryLimits.CreateDefault());

        Assert.Equal(plan1.Fingerprint, plan2.Fingerprint);
    }

    [Fact]
    public void Compile_Fingerprint_ChangesWhenSortsOrTopBottomDiffer()
    {
        var metadata = Metadata();
        var baseline = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() });
        var withSort = baseline with
        {
            Sorts = new List<ResolvedSortItem>
            {
                new(ResolvedAxis.Rows, ResolvedSortKind.Label, "Product Category", "Product Category Name", "desc")
            }
        };
        var withTopBottom = baseline with
        {
            TopBottom = new ResolvedTopBottomItem(ResolvedAxis.Rows, "Internet Sales", "Internet Total Sales", "top", 3)
        };

        var planBaseline = new SsasDaxCompiler().Compile(baseline, metadata, QueryLimits.CreateDefault());
        var planWithSort = new SsasDaxCompiler().Compile(withSort, metadata, QueryLimits.CreateDefault());
        var planWithTopBottom = new SsasDaxCompiler().Compile(withTopBottom, metadata, QueryLimits.CreateDefault());

        Assert.NotEqual(planBaseline.Fingerprint, planWithSort.Fingerprint);
        Assert.NotEqual(planBaseline.Fingerprint, planWithTopBottom.Fingerprint);
        Assert.NotEqual(planWithSort.Fingerprint, planWithTopBottom.Fingerprint);
    }

    [Fact]
    public void Compile_Fingerprint_IsDeterministic_WhenSortsAndTopBottomPopulated()
    {
        var metadata = Metadata();
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() }) with
        {
            Sorts = new List<ResolvedSortItem>
            {
                new(ResolvedAxis.Rows, ResolvedSortKind.Label, "Product Category", "Product Category Name", "desc")
            },
            TopBottom = new ResolvedTopBottomItem(ResolvedAxis.Rows, "Internet Sales", "Internet Total Sales", "top", 3)
        };

        var plan1 = new SsasDaxCompiler().Compile(analysis, metadata, QueryLimits.CreateDefault());
        var plan2 = new SsasDaxCompiler().Compile(analysis, metadata, QueryLimits.CreateDefault());

        Assert.Equal(plan1.Fingerprint, plan2.Fingerprint);
    }

    [Fact]
    public void Compile_AdversarialNamesAndValues_NeverBreakOutOfIdentifierOrLiteral()
    {
        var adversarialMetadata = new ModelMetadata(
            "test-model",
            "TestCube",
            new List<TableMetadata>
            {
                new("O'Brien's Table", true, new List<ColumnMetadata> { new("Weird ] Column", "string", true) }, Array.Empty<MeasureMetadata>(), Array.Empty<HierarchyMetadata>()),
                new("Sales", true, Array.Empty<ColumnMetadata>(), new List<MeasureMetadata> { new("Total", true, "decimal", null) }, Array.Empty<HierarchyMetadata>())
            },
            DateTimeOffset.UtcNow);

        var rowField = new ResolvedFieldItem(ResolvedAxis.Rows, 0, "column::O'Brien's Table::Weird ] Column", AnalysisObjectKind.Column, "O'Brien's Table", "Weird ] Column", "string", null);
        var filters = new List<ResolvedFilterItem>
        {
            new("column::O'Brien's Table::Weird ] Column", "O'Brien's Table", "Weird ] Column", "string", "include", new List<ResolvedFilterValue> { new("\", 1)) // pwned", "string") })
        };
        var measure = new ResolvedFieldItem(ResolvedAxis.Measures, 0, "measure::Sales::Total", AnalysisObjectKind.Measure, "Sales", "Total", "decimal", null);
        var analysis = new ValidatedAnalysis(
            "test-model",
            new List<ResolvedFieldItem> { rowField },
            Array.Empty<ResolvedFieldItem>(),
            new List<ResolvedFieldItem> { measure },
            filters,
            new TotalsFlags(false, false, false),
            new SuppressionFlags(true, true, false, false));

        var plan = new SsasDaxCompiler().Compile(analysis, adversarialMetadata, QueryLimits.CreateDefault());

        Assert.Contains("'O''Brien''s Table'[Weird ]] Column]", plan.Dax);
        var expectedLiteral = DaxLiteralSerializer.Serialize("string", "\", 1)) // pwned");
        Assert.Contains(expectedLiteral, plan.Dax);

        // The malicious value must never terminate the DAX string literal early: every
        // double quote inside the literal's content is doubled.
        var literalStart = plan.Dax.IndexOf(expectedLiteral, StringComparison.Ordinal);
        Assert.True(literalStart >= 0);
    }
    // --- Sorting and Top/Bottom N (TASK-0005) ---

    private static ResolvedSortItem LabelSort(ResolvedAxis target, string tableName, string memberName, string direction) =>
        new(target, ResolvedSortKind.Label, tableName, memberName, direction);

    private static ResolvedSortItem MeasureSort(ResolvedAxis target, string measureTableName, string measureName, string direction) =>
        new(target, ResolvedSortKind.Measure, measureTableName, measureName, direction);

    [Fact]
    public void Compile_LabelSortOnRows_EmitsOrderByColumnReference()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() }) with
        {
            Sorts = new List<ResolvedSortItem> { LabelSort(ResolvedAxis.Rows, "Product Category", "Product Category Name", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("ORDER BY 'Product Category'[Product Category Name] DESC", plan.Dax);
    }

    [Fact]
    public void Compile_NoExplicitSort_StillEmitsDeterministicTieBreakerOrderBy()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) });

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains(
            "ORDER BY 'Product Category'[Product Category Name] ASC, 'Product Subcategory'[Product Subcategory Name] ASC",
            plan.Dax);
    }

    [Fact]
    public void Compile_MeasureSortOnRows_ProjectsSortKeyAggregatedAcrossOtherAxis()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow() },
            columns: new List<ResolvedFieldItem> { SubcategoryRow(0) with { Axis = ResolvedAxis.Columns } }) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Rows, "Internet Sales", "Internet Total Sales", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("\"__sortKey0\", IF(ISBLANK([Internet Total Sales]), BLANK(), CALCULATE([Internet Total Sales], ALL('Product Subcategory'[Product Subcategory Name])))", plan.Dax);
        Assert.Contains("ORDER BY [__sortKey0] DESC", plan.Dax);
        Assert.Contains(plan.OutputColumns, c => c.Role == QueryPlanColumnRole.SortKey && c.ReaderName == "[__sortKey0]");
    }

    [Fact]
    public void Compile_MeasureSortOnRows_WithFilterOnOtherAxisColumn_ReappliesFilterInsideCalculate()
    {
        var filters = new List<ResolvedFilterItem>
        {
            new("column::Product Subcategory::Product Subcategory Name", "Product Subcategory", "Product Subcategory Name", "string", "include", new List<ResolvedFilterValue> { new("Road Bikes", "string") })
        };
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow() },
            columns: new List<ResolvedFieldItem> { SubcategoryRow(0) with { Axis = ResolvedAxis.Columns } },
            filters: filters) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Rows, "Internet Sales", "Internet Total Sales", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // The Context Filter on 'Product Subcategory' (the OTHER axis for a Rows sort)
        // must be re-applied inside the sort key's CALCULATE alongside the ALL(...) that
        // clears the current row's own group-by combination -- otherwise the sort key
        // would silently aggregate over unfiltered data while the displayed cells (built
        // without this ALL() wrapper) correctly respect the filter, producing a
        // presentation order that does not match the filtered totals actually shown.
        Assert.Contains(
            "\"__sortKey0\", IF(ISBLANK([Internet Total Sales]), BLANK(), CALCULATE([Internet Total Sales], ALL('Product Subcategory'[Product Subcategory Name]), TREATAS({\"Road Bikes\"}, 'Product Subcategory'[Product Subcategory Name])))",
            plan.Dax);
        Assert.Contains("ORDER BY [__sortKey0] DESC", plan.Dax);
    }

    [Fact]
    public void Compile_MeasureSort_NoOtherAxis_UsesBareMeasureReference_NoAllWrapper()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() }) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Rows, "Internet Sales", "Internet Total Sales", "asc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("\"__sortKey0\", IF(ISBLANK([Internet Total Sales]), BLANK(), [Internet Total Sales])", plan.Dax);
        Assert.DoesNotContain("CALCULATE([Internet Total Sales]", plan.Dax);
        Assert.Contains("ORDER BY [__sortKey0] ASC", plan.Dax);
    }

    [Fact]
    public void Compile_TopBottomOnRows_EmitsDefineTopNAndTreatAsRestriction()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() }) with
        {
            TopBottom = new ResolvedTopBottomItem(ResolvedAxis.Rows, "Internet Sales", "Internet Total Sales", "top", 3)
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.StartsWith("DEFINE\n    VAR __topBottom =\n        TOPN(\n            3,", plan.Dax);
        Assert.Contains("\"@rank\", [Internet Total Sales]", plan.Dax);
        Assert.Contains("[@rank], 0, 'Product Category'[Product Category Name], 1", plan.Dax);
        Assert.Contains("TREATAS(SELECTCOLUMNS(__topBottom, \"k0\", 'Product Category'[Product Category Name]), 'Product Category'[Product Category Name])", plan.Dax);
        Assert.Contains("EVALUATE\nSUMMARIZECOLUMNS(", plan.Dax);
    }

    [Fact]
    public void Compile_BottomN_UsesAscendingRankOrder()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() }) with
        {
            TopBottom = new ResolvedTopBottomItem(ResolvedAxis.Rows, "Internet Sales", "Internet Total Sales", "bottom", 5)
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("[@rank], 1, 'Product Category'[Product Category Name], 1", plan.Dax);
    }

    [Fact]
    public void Compile_TopBottom_WithNoExplicitSort_DefaultsPresentationOrderToRank()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() }) with
        {
            TopBottom = new ResolvedTopBottomItem(ResolvedAxis.Rows, "Internet Sales", "Internet Total Sales", "top", 3)
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("\"__sortKey0\", IF(ISBLANK([Internet Total Sales]), BLANK(), [Internet Total Sales])", plan.Dax);
        Assert.Contains("ORDER BY [__sortKey0] DESC", plan.Dax);
    }

    [Fact]
    public void Compile_RowsAndColumnsBothHaveKeys_RowBlockPrecedesColumnBlockInOrderBy()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow() },
            columns: new List<ResolvedFieldItem> { SubcategoryRow(0) with { Axis = ResolvedAxis.Columns } }) with
        {
            Sorts = new List<ResolvedSortItem>
            {
                LabelSort(ResolvedAxis.Columns, "Product Subcategory", "Product Subcategory Name", "asc"),
                LabelSort(ResolvedAxis.Rows, "Product Category", "Product Category Name", "asc")
            }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        var orderByIndex = plan.Dax.IndexOf("ORDER BY", StringComparison.Ordinal);
        var rowKeyIndex = plan.Dax.IndexOf("'Product Category'[Product Category Name] ASC", orderByIndex, StringComparison.Ordinal);
        var colKeyIndex = plan.Dax.IndexOf("'Product Subcategory'[Product Subcategory Name] ASC", orderByIndex, StringComparison.Ordinal);

        Assert.True(rowKeyIndex >= 0 && colKeyIndex >= 0);
        Assert.True(rowKeyIndex < colKeyIndex, "Row-axis ORDER BY keys must precede column-axis keys regardless of the caller's own Sorts order, so IQueryResultTransformer's first-occurrence axis grouping stays coherent.");
    }

    [Fact]
    public void Compile_TopBottomAndSort_AdversarialNames_QuotedThroughCentralUtility()
    {
        var adversarialMetadata = new ModelMetadata(
            "test-model",
            "TestCube",
            new List<TableMetadata>
            {
                new("O'Brien's Table", true, new List<ColumnMetadata> { new("Weird ] Column", "string", true) }, Array.Empty<MeasureMetadata>(), Array.Empty<HierarchyMetadata>()),
                new("Sales", true, Array.Empty<ColumnMetadata>(), new List<MeasureMetadata> { new("Total", true, "decimal", null) }, Array.Empty<HierarchyMetadata>())
            },
            DateTimeOffset.UtcNow);

        var rowField = new ResolvedFieldItem(ResolvedAxis.Rows, 0, "column::O'Brien's Table::Weird ] Column", AnalysisObjectKind.Column, "O'Brien's Table", "Weird ] Column", "string", null);
        var measure = new ResolvedFieldItem(ResolvedAxis.Measures, 0, "measure::Sales::Total", AnalysisObjectKind.Measure, "Sales", "Total", "decimal", null);
        var analysis = new ValidatedAnalysis(
            "test-model",
            new List<ResolvedFieldItem> { rowField },
            Array.Empty<ResolvedFieldItem>(),
            new List<ResolvedFieldItem> { measure },
            Array.Empty<ResolvedFilterItem>(),
            new TotalsFlags(false, false, false),
            new SuppressionFlags(true, true, false, false),
            null,
            new ResolvedTopBottomItem(ResolvedAxis.Rows, "Sales", "Total", "top", 2));

        var plan = new SsasDaxCompiler().Compile(analysis, adversarialMetadata, QueryLimits.CreateDefault());

        Assert.Contains("'O''Brien''s Table'[Weird ]] Column]", plan.Dax);
        Assert.DoesNotContain("Weird ] Column]]]", plan.Dax);
    }

    [Fact]
    public void Compile_QueryPlan_CarriesTheValidatedAnalysisSuppressionFlagsUnchanged()
    {
        // QueryPlan.Suppression must be an exact pass-through of ValidatedAnalysis.Suppression
        // -- the compiler itself never applies suppression (that is
        // SsasQueryResultTransformer's job, post-execution, per docs/architecture/
        // DAX_COMPILER.md "Suppression"); it only needs to carry the flags to the
        // transformer.
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow() });

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Equal(analysis.Suppression, plan.Suppression);
    }

    // TASK-0017: proves the architect plan's core decision -- a level resolves to its
    // underlying column BEFORE it reaches the compiler, so SsasDaxCompiler exercises zero
    // new code paths for a level-resolved ResolvedFieldItem. Only ObjectId/Kind differ
    // between the two ResolvedFieldItems (AnalysisObjectKind.Column either way, per
    // AnalysisValidator.BuildAuthorizedObjects); the compiler never reads ObjectId's raw
    // structure or Kind beyond the Column/Measure split, so the compiled DAX text must be
    // byte-identical.
    [Fact]
    public void Compile_LevelResolvedField_CompilesByteIdenticalDaxToTheEquivalentColumnResolvedField()
    {
        var columnField = new ResolvedFieldItem(
            ResolvedAxis.Rows, 0, "column::Product Category::Product Category Name",
            AnalysisObjectKind.Column, "Product Category", "Product Category Name", "string", null);
        var levelField = new ResolvedFieldItem(
            ResolvedAxis.Rows, 0, "level::Product Category::Category Hierarchy::Category Level",
            AnalysisObjectKind.Column, "Product Category", "Product Category Name", "string", null);

        var columnAnalysis = Analysis(rows: new List<ResolvedFieldItem> { columnField });
        var levelAnalysis = Analysis(rows: new List<ResolvedFieldItem> { levelField });

        var columnPlan = new SsasDaxCompiler().Compile(columnAnalysis, Metadata(), QueryLimits.CreateDefault());
        var levelPlan = new SsasDaxCompiler().Compile(levelAnalysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Equal(columnPlan.Dax, levelPlan.Dax);
    }
    // --- TASK-0018: deterministic axis ordering -------------------------------------
    //
    // The defect was never a missing ORDER BY -- one has always been emitted, with every
    // axis field appended ASC as a tie-breaker. The defect is that those keys read only the
    // GROUPING VALUES, and a rollup row can carry values identical to a deeper row (a
    // ragged hierarchy padded with blanks, or a member whose remaining levels are blank).
    // Tied rows have no guaranteed order in DAX, so the same analysis could come back in a
    // different physical order between runs. ROLLUPADDISSUBTOTAL already emits a per-field
    // subtotal flag that distinguishes exactly those rows; it simply was not in the key.

    private static int IndexOfKey(string dax, string key)
    {
        var orderBy = dax.IndexOf("ORDER BY", StringComparison.Ordinal);
        Assert.True(orderBy >= 0, "the compiler must always emit an ORDER BY");
        var index = dax.IndexOf(key, orderBy, StringComparison.Ordinal);
        Assert.True(index >= 0, $"ORDER BY must contain '{key}'. Actual:\n{dax[orderBy..]}");
        return index;
    }

    [Fact]
    public void Compile_TotalsOnWithoutExplicitSort_OrdersBySubtotalFlagBeforeItsOwnFieldValue()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(true, false, true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // One flag per rolled-up field, each ahead of that field's own value key.
        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC") < IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] ASC"),
            "field 0's subtotal flag must precede field 0's value");
        Assert.True(
            IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] ASC") < IndexOfKey(plan.Dax, "[__rowTotal1] DESC"),
            "field 0's value must precede field 1's flag: the key is lexicographic, level by level");
        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal1] DESC") < IndexOfKey(plan.Dax, "'Product Subcategory'[Product Subcategory Name] ASC"),
            "field 1's subtotal flag must precede field 1's value");
    }

    // THE GATE for flag-before-value. Under a DESC label sort a rollup row's own value
    // column is BLANK, and BLANK sorts LAST in DESC -- so a key of "value DESC, flag DESC"
    // would place each subtotal AFTER the detail rows it summarizes. Putting the flag first
    // makes the structural relationship independent of the direction the user chose.
    [Fact]
    public void Compile_LabelSortDescendingWithTotals_KeepsSubtotalAheadOfItsOwnDetailRows()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(true, false, true)) with
        {
            Sorts = new List<ResolvedSortItem> { LabelSort(ResolvedAxis.Rows, "Product Category", "Product Category Name", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC") < IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] DESC"),
            "the subtotal flag must come BEFORE the user's DESC value key, or a DESC sort puts each subtotal after its own details");
    }

    [Fact]
    public void Compile_LabelSortAscendingWithTotals_KeepsTheSameStructuralPrecedence()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(true, false, true)) with
        {
            Sorts = new List<ResolvedSortItem> { LabelSort(ResolvedAxis.Rows, "Product Category", "Product Category Name", "asc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC") < IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] ASC"),
            "ASC and DESC must share one structural rule, not two");
    }

    [Fact]
    public void Compile_TotalsOff_EmitsNoSubtotalFlagKeys()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(false, false, false));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // No ROLLUPADDISSUBTOTAL means no flag columns exist to order by; the value keys
        // alone are already a total order, because every row is full detail.
        Assert.DoesNotContain("__rowTotal", plan.Dax[plan.Dax.IndexOf("ORDER BY", StringComparison.Ordinal)..]);
        Assert.Contains(
            "ORDER BY 'Product Category'[Product Category Name] ASC, 'Product Subcategory'[Product Subcategory Name] ASC",
            plan.Dax);
    }

    [Fact]
    public void Compile_ColumnAxisTotals_GetsTheSameStructuralKeysAsRows()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0) },
            columns: new List<ResolvedFieldItem> { SubcategoryRow(0) },
            totals: new TotalsFlags(true, true, true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC") < IndexOfKey(plan.Dax, "[__colTotal0] DESC"),
            "row-axis keys still precede column-axis keys, so the transformer's axis grouping stays coherent");
        Assert.True(
            IndexOfKey(plan.Dax, "[__colTotal0] DESC") < IndexOfKey(plan.Dax, "'Product Subcategory'[Product Subcategory Name] ASC"),
            "the column axis gets the same flag-before-value rule as rows");
    }

    // TASK-0022 replaced the flat measure key with one key per level. This asserts the
    // interleaved contract on a SINGLE-level axis, where the two are equivalent: the
    // deepest level removes only the other axis, so it is the same key the flat form used.
    [Fact]
    public void Compile_MeasureSortWithTotals_InterleavesFlagKeyAndValuePerLevel()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0) },
            totals: new TotalsFlags(true, false, true)) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Rows, "Sales", "Total Sales", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // Structural flag first: a rollup stays ahead of its own branch whatever the
        // measure says. Then the level key, then the semantic fallback.
        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC") < IndexOfKey(plan.Dax, "[__sortKey0] DESC"),
            "the structural flag must precede the measure key, or a measure sort can put a rollup after its own branch");
        Assert.True(
            IndexOfKey(plan.Dax, "[__sortKey0] DESC") < IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] ASC"),
            "the measure key decides sibling order, with the value key only breaking ties");
    }

    [Fact]
    public void Compile_TopBottomWithTotals_SelectsTheSetFirstAndStillOrdersDeterministically()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0) },
            totals: new TotalsFlags(true, false, true)) with
        {
            TopBottom = new ResolvedTopBottomItem(ResolvedAxis.Rows, "Sales", "Total Sales", "top", 3)
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // TOPN still restricts the set in its own DEFINE block, ahead of presentation.
        Assert.Contains("TOPN(", plan.Dax);
        Assert.True(
            IndexOfKey(plan.Dax, "[__sortKey0] DESC") < IndexOfKey(plan.Dax, "[__rowTotal0] DESC"),
            "Top/Bottom's own rank remains the presentation order, with the structural keys behind it");
    }

    // --- TASK-0022: hierarchy-aware nested measure sorting ---------------------------
    //
    // A measure sort must order SIBLINGS within their own parent. One flat key per member
    // scattered a branch's rows by their individual values; one key per level, each the
    // measure aggregated at that level's ancestor path, is constant across a branch, so the
    // branch takes its root's position and stays contiguous.

    private static ResolvedFieldItem CountryRow(int index = 0) =>
        new(ResolvedAxis.Columns, index, "column::Geography::Country", AnalysisObjectKind.Column, "Geography", "Country", "string", null);

    [Fact]
    public void Compile_NestedMeasureSort_EmitsOneLevelKeyPerFieldInterleavedWithFlagAndValue()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(true, false, true)) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Rows, "Sales", "Total Sales", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // Two levels -> two level keys, in field order.
        Assert.Contains("\"__sortKey0\"", plan.Dax);
        Assert.Contains("\"__sortKey1\"", plan.Dax);

        // Level 0: flag, key, value. Then level 1: flag, key, value.
        var order = new[]
        {
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC"),
            IndexOfKey(plan.Dax, "[__sortKey0] DESC"),
            IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] ASC"),
            IndexOfKey(plan.Dax, "[__rowTotal1] DESC"),
            IndexOfKey(plan.Dax, "[__sortKey1] DESC"),
            IndexOfKey(plan.Dax, "'Product Subcategory'[Product Subcategory Name] ASC"),
        };
        for (var i = 1; i < order.Length; i++)
        {
            Assert.True(order[i - 1] < order[i], $"ORDER BY key {i} is out of sequence:\n{plan.Dax}");
        }
    }

    [Fact]
    public void Compile_NestedMeasureSort_OuterLevelKeyRemovesDeeperSameAxisColumns()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(true, false, true)) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Rows, "Sales", "Total Sales", "asc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // Level 0's key must be the ancestor total: the deeper level is taken out of filter
        // context, which is what makes the key constant across the whole branch.
        Assert.Contains("\"__sortKey0\", IF(ISBLANK([Total Sales]), BLANK(), CALCULATE([Total Sales], ALL('Product Subcategory'[Product Subcategory Name])))", plan.Dax);

        // The deepest level removes nothing on a rows-only analysis, so it degenerates to
        // the bare measure -- byte-identical to the flat key this replaced.
        Assert.Contains("\"__sortKey1\", IF(ISBLANK([Total Sales]), BLANK(), [Total Sales])", plan.Dax);
    }

    [Fact]
    public void Compile_NestedMeasureSortWithOtherAxis_RemovesBothTheOtherAxisAndDeeperLevels()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            columns: new List<ResolvedFieldItem> { CountryRow(0) },
            totals: new TotalsFlags(true, true, true)) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Rows, "Sales", "Total Sales", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // One key per target-axis member regardless of how the other axis splits it, AND
        // constant across the branch.
        Assert.Contains("\"__sortKey0\", IF(ISBLANK([Total Sales]), BLANK(), CALCULATE([Total Sales], ALL('Geography'[Country], 'Product Subcategory'[Product Subcategory Name])))", plan.Dax);
        Assert.Contains("\"__sortKey1\", IF(ISBLANK([Total Sales]), BLANK(), CALCULATE([Total Sales], ALL('Geography'[Country])))", plan.Dax);
    }

    // The TASK-0005 High finding generalized: ALL(...) also clears the query's own Context
    // Filter on a removed column, so an overlapping filter must be re-applied. That now has
    // to hold for same-axis removals too, not just the other axis.
    [Fact]
    public void Compile_NestedMeasureSort_ReappliesAContextFilterThatOverlapsARemovedSameAxisColumn()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(true, false, true)) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Rows, "Sales", "Total Sales", "desc") },
            Filters = new List<ResolvedFilterItem>
            {
                new("column::Product Subcategory::Product Subcategory Name", "Product Subcategory", "Product Subcategory Name", "string", "include", new List<ResolvedFilterValue> { new("Mountain Bikes", "string") })
            }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // Level 0 removes the subcategory column, so the active filter on that same column
        // must be re-applied inside the same CALCULATE -- otherwise the ordering key is
        // computed over unfiltered data while the cells on screen are filtered.
        var level0 = plan.Dax.IndexOf("\"__sortKey0\"", StringComparison.Ordinal);
        var level0End = plan.Dax.IndexOf("\"__sortKey1\"", StringComparison.Ordinal);
        var level0Expr = plan.Dax[level0..level0End];
        Assert.Contains("ALL('Product Subcategory'[Product Subcategory Name])", level0Expr);
        Assert.Contains("Mountain Bikes", level0Expr);
    }

    [Fact]
    public void Compile_NestedMeasureSortOnColumns_GetsTheSameTreatmentAsRows()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CountryRow(0) },
            columns: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(true, true, true)) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Columns, "Sales", "Total Sales", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.True(
            IndexOfKey(plan.Dax, "[__colTotal0] DESC") < IndexOfKey(plan.Dax, "[__sortKey0] DESC"),
            "the column axis interleaves flag, level key and value exactly like rows");
        Assert.True(
            IndexOfKey(plan.Dax, "[__sortKey0] DESC") < IndexOfKey(plan.Dax, "[__colTotal1] DESC"),
            "level 0's key precedes level 1's flag");
    }

    [Fact]
    public void Compile_NestedMeasureSortWithSubtotalsOff_StillOrdersSiblingsWithinTheirParent()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(false, false, false)) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Rows, "Sales", "Total Sales", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // No flags exist without ROLLUPADDISSUBTOTAL, but the nesting still holds.
        Assert.DoesNotContain("__rowTotal", plan.Dax[plan.Dax.IndexOf("ORDER BY", StringComparison.Ordinal)..]);
        Assert.True(
            IndexOfKey(plan.Dax, "[__sortKey0] DESC") < IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] ASC"),
            "level 0 orders by its own measure key first");
        Assert.True(
            IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] ASC") < IndexOfKey(plan.Dax, "[__sortKey1] DESC"),
            "level 1's key only applies within a level-0 group");
    }

    [Fact]
    public void Compile_LabelSort_IsUnaffectedByTheNestedMeasureSortPath()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(true, false, true)) with
        {
            Sorts = new List<ResolvedSortItem> { LabelSort(ResolvedAxis.Rows, "Product Category", "Product Category Name", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // No measure key at all, and TASK-0018's flag-before-value rule still holds.
        Assert.DoesNotContain("__sortKey", plan.Dax);
        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC") < IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] DESC"),
            "label sorts keep TASK-0018 behavior unchanged");
    }


    // Regression guard for a review finding: an earlier version of BuildAxisOrderKeys
    // returned right after the first measure sort, silently discarding every other
    // explicit sort on the same axis. QueryLimits.MaxSorts exists because a compound
    // multi-key sort is part of the contract, and AnalysisValidator accepts several sorts
    // per axis, so a validated request must never lose part of itself in silence.
    [Fact]
    public void Compile_LabelSortThenMeasureSortOnSameAxis_HonorsBothInCallerOrder()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(true, false, true)) with
        {
            Sorts = new List<ResolvedSortItem>
            {
                LabelSort(ResolvedAxis.Rows, "Product Category", "Product Category Name", "desc"),
                MeasureSort(ResolvedAxis.Rows, "Sales", "Total Sales", "desc"),
            }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // The label sort keeps its stated precedence...
        Assert.True(
            IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] DESC") < IndexOfKey(plan.Dax, "[__sortKey0] DESC"),
            "the caller asked for the label sort first, so it must order before the measure keys");
        // ...and the measure sort still contributes its per-level keys rather than vanishing.
        Assert.Contains("\"__sortKey0\"", plan.Dax);
        Assert.Contains("\"__sortKey1\"", plan.Dax);
    }

    [Fact]
    public void Compile_TwoMeasureSortsOnSameAxis_BothContributeKeys()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0) },
            totals: new TotalsFlags(true, false, true)) with
        {
            Sorts = new List<ResolvedSortItem>
            {
                MeasureSort(ResolvedAxis.Rows, "Sales", "Total Sales", "desc"),
                MeasureSort(ResolvedAxis.Rows, "Sales", "Total Margin", "asc"),
            }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("[Total Sales]", plan.Dax);
        Assert.Contains("[Total Margin]", plan.Dax);
        Assert.True(
            IndexOfKey(plan.Dax, "[__sortKey0] DESC") < IndexOfKey(plan.Dax, "[__sortKey1] ASC"),
            "the second measure sort must break ties left by the first, in caller order");
    }

    // Duplicate ORDER BY keys are dropped: a repeat can never break a tie its first
    // occurrence did not, so emitting it twice would only lengthen the generated DAX.
    [Fact]
    public void Compile_SortRepeatingAFieldAlreadyKeyed_DoesNotEmitTheSameKeyTwice()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0) },
            totals: new TotalsFlags(true, false, true)) with
        {
            Sorts = new List<ResolvedSortItem>
            {
                MeasureSort(ResolvedAxis.Rows, "Sales", "Total Sales", "desc"),
                LabelSort(ResolvedAxis.Rows, "Product Category", "Product Category Name", "asc"),
            }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        var orderByIndex = plan.Dax.IndexOf("ORDER BY", StringComparison.Ordinal);
        var orderBy = plan.Dax.Substring(orderByIndex);
        var occurrences = orderBy.Split("'Product Category'[Product Category Name]").Length - 1;
        Assert.Equal(1, occurrences);
    }

    // --- TASK-0021: model-defined ordering (Sort By Column) ------------------------
    //
    // Default ordering follows the order the model author declared, not the caption's
    // alphabetical order. The key is projected as an extension column rather than grouped
    // by: grouping the sort target was measured to change cardinality (9 rows became 17).

    private static ResolvedFieldItem CategoryRowWithModelSort(int index = 0) =>
        new(ResolvedAxis.Rows, index, "column::Product Category::Product Category Name", AnalysisObjectKind.Column, "Product Category", "Product Category Name", "string", null, "Category Sort");

    [Fact]
    public void Compile_FieldWithModelSort_OrdersByTheModelKeyBeforeTheCaption()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRowWithModelSort() });

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // Projected, never grouped by -- the group-by list must not gain the hidden target,
        // or each display member would split by its own sort key.
        Assert.Contains("CALCULATE(MAX('Product Category'[Category Sort]))", plan.Dax);
        Assert.DoesNotContain("ROLLUPADDISSUBTOTAL", plan.Dax);
        Assert.True(
            IndexOfKey(plan.Dax, "[__sortKey0] ASC") < IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] ASC"),
            "the model key must order before the caption, which only breaks ties");
    }

    [Fact]
    public void Compile_FieldWithoutModelSort_KeepsTheCaptionOnlyOrdering()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRow(0) });

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // Nothing resolved -> no key projected, and TASK-0018 ordering is untouched. This is
        // also the shape a caller sees when OLS hides the target: absence, not a diagnostic.
        Assert.DoesNotContain("__sortKey", plan.Dax);
        Assert.Contains("ORDER BY 'Product Category'[Product Category Name] ASC", plan.Dax);
    }

    // The guard tests EVERY measure, not just one. SUMMARIZECOLUMNS drops a row only when
    // every extension column is blank, so guarding on a single measure would blank the key
    // -- degrading the order -- for a row another selected measure legitimately keeps.
    [Fact]
    public void Compile_ModelSortKey_IsBlankOnlyWhenEverySelectedMeasureIsBlank()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRowWithModelSort() },
            measures: new List<ResolvedFieldItem> { new ResolvedFieldItem(ResolvedAxis.Measures, 0, "measure::Internet Sales::Internet Total Sales", AnalysisObjectKind.Measure, "Internet Sales", "Internet Total Sales", "decimal", null), new ResolvedFieldItem(ResolvedAxis.Measures, 1, "measure::Internet Sales::Internet Margin", AnalysisObjectKind.Measure, "Internet Sales", "Internet Margin", "decimal", null) });

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains(
            "IF(ISBLANK([Internet Total Sales]) && ISBLANK([Internet Margin]), BLANK(), CALCULATE(MAX('Product Category'[Category Sort])))",
            plan.Dax);
    }

    [Fact]
    public void Compile_ExplicitLabelSort_OverridesTheModelOrder()
    {
        var analysis = Analysis(rows: new List<ResolvedFieldItem> { CategoryRowWithModelSort() }) with
        {
            Sorts = new List<ResolvedSortItem> { LabelSort(ResolvedAxis.Rows, "Product Category", "Product Category Name", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // The user asked for the label: the model key must not quietly reorder around it.
        Assert.DoesNotContain("__sortKey", plan.Dax);
        Assert.Contains("'Product Category'[Product Category Name] DESC", plan.Dax);
    }

    [Fact]
    public void Compile_ModelSortWithTotals_KeepsTheStructuralFlagAhead()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRowWithModelSort() },
            totals: new TotalsFlags(true, false, true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC") < IndexOfKey(plan.Dax, "[__sortKey0] ASC"),
            "a rollup still precedes its own branch; the model key only orders siblings");
    }

    [Fact]
    public void Compile_ModelSortOnColumns_GetsTheSameTreatmentAsRows()
    {
        var columnField = new ResolvedFieldItem(
            ResolvedAxis.Columns, 0, "column::Product Category::Product Category Name", AnalysisObjectKind.Column,
            "Product Category", "Product Category Name", "string", null, "Category Sort");
        var analysis = Analysis(columns: new List<ResolvedFieldItem> { columnField });

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.True(
            IndexOfKey(plan.Dax, "[__sortKey0] ASC") < IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] ASC"),
            "the column axis orders by the model key exactly like rows");
    }

    // --- TASK-0030: the rollup shape follows Totals.Subtotals ------------------------
    //
    // The compiler used to branch on Totals.Rows/Totals.Columns alone and always roll up
    // every level, so SSAS computed N+1 granularities and the transformer discarded the ones
    // the user had switched off. Measured on the corporate model: 19,085 rows of which 16,148
    // were rollups nobody would see, 11-15s against 2.7s for the same detail.
    //
    // Every test below fails on that implementation.

    private static ResolvedFieldItem CountryColumn(int index = 0) =>
        new(ResolvedAxis.Columns, index, "column::Geography::Country", AnalysisObjectKind.Column, "Geography", "Country", "string", null);

    private static ResolvedFieldItem CityColumn(int index = 1) =>
        new(ResolvedAxis.Columns, index, "column::Geography::City", AnalysisObjectKind.Column, "Geography", "City", "string", null);

    [Fact]
    public void Compile_GrandTotalWithoutSubtotals_RollsTheWholeAxisUpAsOneGroup()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(Rows: true, Columns: false, Subtotals: false));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains(
            "ROLLUPADDISSUBTOTAL(ROLLUPGROUP('Product Category'[Product Category Name], 'Product Subcategory'[Product Subcategory Name]), \"__rowTotal0\")",
            plan.Dax);

        // One flag for the axis, not one per level: the deeper granularities are not being
        // requested at all, so there is nothing for a second flag to describe.
        Assert.DoesNotContain("__rowTotal1", plan.Dax);
    }

    [Fact]
    public void Compile_GrandTotalWithSubtotals_KeepsThePerLevelRollup()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(Rows: true, Columns: false, Subtotals: true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains(
            "ROLLUPADDISSUBTOTAL('Product Category'[Product Category Name], \"__rowTotal0\", 'Product Subcategory'[Product Subcategory Name], \"__rowTotal1\")",
            plan.Dax);
        Assert.DoesNotContain("ROLLUPGROUP", plan.Dax);
    }

    [Fact]
    public void Compile_NoTotals_RollsNothingUp()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(Rows: false, Columns: false, Subtotals: false));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.DoesNotContain("ROLLUP", plan.Dax);
        Assert.DoesNotContain("__rowTotal", plan.Dax);
    }

    [Fact]
    public void Compile_SubtotalsWithoutAGrandTotal_RollsUpEveryFieldButTheOutermost()
    {
        // The grand total is the row where EVERY field is rolled up, so leaving the outermost
        // field out of the rollup is what stops it existing -- excluded in the plan, never
        // computed, rather than filtered out of the result afterwards.
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(Rows: false, Columns: false, Subtotals: true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("'Product Category'[Product Category Name]", plan.Dax);
        Assert.Contains(
            "ROLLUPADDISSUBTOTAL('Product Subcategory'[Product Subcategory Name], \"__rowTotal1\")",
            plan.Dax);
        // Field 0 is grouped by plainly: no flag, so no all-blank row can appear.
        Assert.DoesNotContain("__rowTotal0", plan.Dax);
        Assert.DoesNotContain("ROLLUPGROUP", plan.Dax);
    }

    [Fact]
    public void Compile_ColumnsAxis_FollowsTheSameRuleAsRows()
    {
        var analysis = Analysis(
            columns: new List<ResolvedFieldItem> { CountryColumn(0), CityColumn(1) },
            totals: new TotalsFlags(Rows: false, Columns: true, Subtotals: false));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains(
            "ROLLUPADDISSUBTOTAL(ROLLUPGROUP('Geography'[Country], 'Geography'[City]), \"__colTotal0\")",
            plan.Dax);
        Assert.DoesNotContain("__colTotal1", plan.Dax);
    }

    [Fact]
    public void Compile_BothAxesAtOnce_GroupsEachIndependently()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            columns: new List<ResolvedFieldItem> { CountryColumn(0), CityColumn(1) },
            totals: new TotalsFlags(Rows: true, Columns: true, Subtotals: false));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("ROLLUPGROUP('Product Category'[Product Category Name], 'Product Subcategory'[Product Subcategory Name])", plan.Dax);
        Assert.Contains("ROLLUPGROUP('Geography'[Country], 'Geography'[City])", plan.Dax);
        Assert.DoesNotContain("__rowTotal1", plan.Dax);
        Assert.DoesNotContain("__colTotal1", plan.Dax);
    }

    [Fact]
    public void Compile_OneFieldWithoutSubtotals_IsUnchanged_BecauseItsOnlyRollupIsTheGrandTotal()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0) },
            totals: new TotalsFlags(Rows: true, Columns: false, Subtotals: false));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // No ROLLUPGROUP wrapper for a single column: grouping one thing is the thing itself,
        // and the emitted DAX stays byte-identical to what a per-level rollup would produce.
        Assert.Contains("ROLLUPADDISSUBTOTAL('Product Category'[Product Category Name], \"__rowTotal0\")", plan.Dax);
        Assert.DoesNotContain("ROLLUPGROUP", plan.Dax);
    }

    [Fact]
    public void Compile_GroupedRollup_OrdersTheGrandTotalAheadOfEveryDetailRow()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(Rows: true, Columns: false, Subtotals: false));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // One structural key, first, DESC -- the grand total's flag is TRUE and sorts ahead.
        // A second flag key would reference a column the query no longer returns.
        Assert.Contains("ORDER BY [__rowTotal0] DESC", plan.Dax);
        Assert.DoesNotContain("[__rowTotal1] DESC", plan.Dax);
        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC") < IndexOfKey(plan.Dax, "'Product Category'[Product Category Name] ASC"),
            "the grand total must precede the details it summarizes");
    }

    [Fact]
    public void Compile_GroupedRollup_StillEmitsOneFlagOutputColumnPerAxis()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            columns: new List<ResolvedFieldItem> { CountryColumn(0), CityColumn(1) },
            totals: new TotalsFlags(Rows: true, Columns: true, Subtotals: false));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // The plan's own column list must match the query, or the reader lookup throws on a
        // column the result does not carry.
        Assert.Single(plan.OutputColumns, c => c.Role == QueryPlanColumnRole.RowTotalFlag);
        Assert.Single(plan.OutputColumns, c => c.Role == QueryPlanColumnRole.ColumnTotalFlag);
        Assert.Equal(2, plan.OutputColumns.Count(c => c.Role == QueryPlanColumnRole.RowGroupBy));
        Assert.Equal(2, plan.OutputColumns.Count(c => c.Role == QueryPlanColumnRole.ColumnGroupBy));
    }

    [Fact]
    public void Compile_GroupedRollupWithALabelSortOnADeeperField_StillPutsTheGrandTotalFirst()
    {
        // The structural flag describes the WHOLE axis in grouped mode, so it has to lead the
        // ORDER BY whichever field the user sorted. Sorting a deeper field DESC without it
        // puts the grand total -- whose value is blank, and blank sorts LAST under DESC --
        // beneath every detail row it summarizes.
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(Rows: true, Columns: false, Subtotals: false)) with
        {
            Sorts = new List<ResolvedSortItem>
            {
                LabelSort(ResolvedAxis.Rows, "Product Subcategory", "Product Subcategory Name", "desc")
            }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("ORDER BY [__rowTotal0] DESC", plan.Dax);
        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC")
                < IndexOfKey(plan.Dax, "'Product Subcategory'[Product Subcategory Name] DESC"),
            "the axis flag must lead, or a DESC label sort buries the grand total");
    }

    [Fact]
    public void Compile_GroupedRollupWithALabelSortOnADeeperField_AscendingAlsoBreaksTheTie()
    {
        // ASC would put the blank-valued grand total first by luck, but a genuine (Blank)
        // member on the sorted field ties with it and DAX guarantees no order between ties.
        // The flag is what separates them -- the same reason TASK-0018 emits it at all.
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(Rows: true, Columns: false, Subtotals: false)) with
        {
            Sorts = new List<ResolvedSortItem>
            {
                LabelSort(ResolvedAxis.Rows, "Product Subcategory", "Product Subcategory Name", "asc")
            }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal0] DESC")
                < IndexOfKey(plan.Dax, "'Product Subcategory'[Product Subcategory Name] ASC"),
            "a blank member must never tie with the grand total");
    }

    // --- The fourth totals state: subtotals with no grand total ----------------------

    [Fact]
    public void Compile_FourthState_OnColumns_FollowsTheSameRule()
    {
        var analysis = Analysis(
            columns: new List<ResolvedFieldItem> { CountryColumn(0), CityColumn(1) },
            totals: new TotalsFlags(Rows: false, Columns: false, Subtotals: true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.Contains("ROLLUPADDISSUBTOTAL('Geography'[City], \"__colTotal1\")", plan.Dax);
        Assert.DoesNotContain("__colTotal0", plan.Dax);
    }

    [Fact]
    public void Compile_FourthState_OnBothAxes_ExcludesBothGrandTotals()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            columns: new List<ResolvedFieldItem> { CountryColumn(0), CityColumn(1) },
            totals: new TotalsFlags(Rows: false, Columns: false, Subtotals: true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.DoesNotContain("__rowTotal0", plan.Dax);
        Assert.DoesNotContain("__colTotal0", plan.Dax);
        Assert.Contains("__rowTotal1", plan.Dax);
        Assert.Contains("__colTotal1", plan.Dax);
    }

    [Fact]
    public void Compile_FourthState_MixedWithAGrandTotalOnTheOtherAxis()
    {
        // The two axes decide independently: Rows wants its grand total, Columns does not.
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            columns: new List<ResolvedFieldItem> { CountryColumn(0), CityColumn(1) },
            totals: new TotalsFlags(Rows: true, Columns: false, Subtotals: true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // Rows: per-level with a grand total. Columns: subtotals only.
        Assert.Contains("__rowTotal0", plan.Dax);
        Assert.Contains("__rowTotal1", plan.Dax);
        Assert.DoesNotContain("__colTotal0", plan.Dax);
        Assert.Contains("__colTotal1", plan.Dax);
    }

    [Fact]
    public void Compile_FourthState_SingleFieldAxis_RollsNothingUp()
    {
        // Nothing is grouped beneath one field, so there is no intermediate level to
        // subtotal, and a rollup here would duplicate the detail row.
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0) },
            totals: new TotalsFlags(Rows: false, Columns: false, Subtotals: true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.DoesNotContain("ROLLUP", plan.Dax);
        Assert.DoesNotContain("__rowTotal", plan.Dax);
    }

    [Fact]
    public void Compile_FourthState_ThreeFields_FlagsEveryLevelBelowTheOutermost()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1), ProductNameRow(2) },
            totals: new TotalsFlags(Rows: false, Columns: false, Subtotals: true));

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.DoesNotContain("__rowTotal0", plan.Dax);
        Assert.Contains("__rowTotal1", plan.Dax);
        Assert.Contains("__rowTotal2", plan.Dax);
        Assert.Equal(2, plan.OutputColumns.Count(c => c.Role == QueryPlanColumnRole.RowTotalFlag));
        Assert.Equal(
            new int?[] { 1, 2 },
            plan.OutputColumns.Where(c => c.Role == QueryPlanColumnRole.RowTotalFlag).Select(c => c.AxisFieldIndex).ToArray());
    }

    [Fact]
    public void Compile_FourthState_LabelSortOnADeepField_KeepsThatLevelsSubtotalAhead()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(Rows: false, Columns: false, Subtotals: true)) with
        {
            Sorts = new List<ResolvedSortItem>
            {
                LabelSort(ResolvedAxis.Rows, "Product Subcategory", "Product Subcategory Name", "desc")
            }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        // Field 1's own subtotal must still precede field 1's detail rows in both directions.
        Assert.True(
            IndexOfKey(plan.Dax, "[__rowTotal1] DESC")
                < IndexOfKey(plan.Dax, "'Product Subcategory'[Product Subcategory Name] DESC"),
            "a level's subtotal must lead its own rows whichever way they are sorted");
    }

    [Fact]
    public void Compile_FourthState_LabelSortOnTheOutermostField_HasNoStructuralKeyToEmit()
    {
        // Field 0 is not rolled up in this mode, so there is no structural row to place ahead
        // of it -- and no flag column to reference. Referencing one would be a query error.
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(Rows: false, Columns: false, Subtotals: true)) with
        {
            Sorts = new List<ResolvedSortItem>
            {
                LabelSort(ResolvedAxis.Rows, "Product Category", "Product Category Name", "asc")
            }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.DoesNotContain("__rowTotal0", plan.Dax);
        Assert.Contains("'Product Category'[Product Category Name] ASC", plan.Dax);
    }

    [Fact]
    public void Compile_FourthState_MeasureSort_KeepsEachLevelsSubtotalAheadOfItsBranch()
    {
        var analysis = Analysis(
            rows: new List<ResolvedFieldItem> { CategoryRow(0), SubcategoryRow(1) },
            totals: new TotalsFlags(Rows: false, Columns: false, Subtotals: true)) with
        {
            Sorts = new List<ResolvedSortItem> { MeasureSort(ResolvedAxis.Rows, "Internet Sales", "Total Sales", "desc") }
        };

        var plan = new SsasDaxCompiler().Compile(analysis, Metadata(), QueryLimits.CreateDefault());

        Assert.DoesNotContain("[__rowTotal0]", plan.Dax);
        Assert.Contains("[__rowTotal1] DESC", plan.Dax);
    }
}
