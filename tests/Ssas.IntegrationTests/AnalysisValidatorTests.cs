using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Query;

namespace SsasStudio.Ssas.IntegrationTests;

public sealed class AnalysisValidatorTests
{
    private static ModelMetadata BuildMetadata() => new(
        "test-model",
        "TestCube",
        new List<TableMetadata>
        {
            new(
                "Product",
                true,
                new List<ColumnMetadata>
                {
                    new("Name", "string", true),
                    new("Category", "string", true),
                    new("Hidden Column", "string", false)
                },
                Array.Empty<MeasureMetadata>(),
                new List<HierarchyMetadata>
                {
                    new(
                        "Product Hierarchy",
                        true,
                        new List<LevelMetadata> { new("Category Level", true, 0, "Category", "string") }),
                    new(
                        "Hidden Hierarchy",
                        false,
                        new List<LevelMetadata> { new("Name Level", true, 0, "Name", "string") }),
                    new(
                        "Hierarchy With Hidden Column Level",
                        true,
                        new List<LevelMetadata> { new("Hidden Column Level", false, 0, "Hidden Column", "string") }),
                }),
            new(
                "Internet Sales",
                true,
                Array.Empty<ColumnMetadata>(),
                new List<MeasureMetadata>
                {
                    new("Internet Total Sales", true, "decimal", "$#,0.00"),
                    new("Hidden Measure", false, "decimal", null)
                },
                Array.Empty<HierarchyMetadata>()),
            new(
                "Hidden Table",
                false,
                new List<ColumnMetadata> { new("X", "string", true) },
                Array.Empty<MeasureMetadata>(),
                new List<HierarchyMetadata>
                {
                    new("Hidden Table Hierarchy", true, new List<LevelMetadata> { new("X Level", true, 0, "X", "string") }),
                })
        },
        DateTimeOffset.UtcNow);

    private static AnalysisDefinition BaseDefinition(
        IReadOnlyList<AxisItem>? rows = null,
        IReadOnlyList<AxisItem>? columns = null,
        IReadOnlyList<AxisItem>? measures = null,
        IReadOnlyList<FilterAxisItem>? filters = null) => new(
        1,
        "test-model",
        "ssas-tabular-dax",
        rows ?? Array.Empty<AxisItem>(),
        columns ?? Array.Empty<AxisItem>(),
        measures ?? new List<AxisItem> { new("measure::Internet Sales::Internet Total Sales", "without-details") },
        filters ?? Array.Empty<FilterAxisItem>(),
        new TotalsFlags(false, false, false),
        new SuppressionFlags(true, true, false, false));

    [Fact]
    public void Validate_HappyPath_ReturnsValidatedAnalysis()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.True(result.IsValid);
        Assert.NotNull(result.Analysis);
        Assert.Single(result.Analysis!.Rows);
        Assert.Single(result.Analysis.Measures);
    }

    [Fact]
    public void Validate_UnknownObjectId_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::DoesNotExist", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnknownObject);
    }

    [Fact]
    public void Validate_HiddenColumn_IsTreatedAsUnknown_NeverAuthorized()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Hidden Column", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnknownObject);
    }

    [Fact]
    public void Validate_HiddenTableColumn_IsTreatedAsUnknown()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Hidden Table::X", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnknownObject);
    }

    [Fact]
    public void Validate_HiddenMeasure_IsTreatedAsUnknown()
    {
        var definition = BaseDefinition(measures: new List<AxisItem> { new("measure::Internet Sales::Hidden Measure", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnknownObject);
    }

    [Fact]
    public void Validate_MeasureOnRowsAxis_IsIneligible()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("measure::Internet Sales::Internet Total Sales", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.IneligibleAxis);
    }

    [Fact]
    public void Validate_ColumnOnMeasuresAxis_IsIneligible()
    {
        var definition = BaseDefinition(measures: new List<AxisItem> { new("column::Product::Category", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.IneligibleAxis);
    }

    [Fact]
    public void Validate_DuplicateOnSameAxis_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem>
        {
            new("column::Product::Category", "without-details"),
            new("column::Product::Category", "without-details")
        });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.DuplicateOnAxis);
    }

    [Fact]
    public void Validate_SameColumnOnBothRowsAndColumns_Fails()
    {
        var definition = BaseDefinition(
            rows: new List<AxisItem> { new("column::Product::Category", "without-details") },
            columns: new List<AxisItem> { new("column::Product::Category", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.DuplicateGroupByName);
    }

    [Fact]
    public void Validate_NoMeasures_Fails()
    {
        var definition = BaseDefinition(
            rows: new List<AxisItem> { new("column::Product::Category", "without-details") },
            measures: Array.Empty<AxisItem>());

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.NoMeasures);
    }

    [Fact]
    public void Validate_NoRowsOrColumns_Fails()
    {
        var definition = BaseDefinition();

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.NoRowsOrColumns);
    }

    [Fact]
    public void Validate_TooManyMeasures_Fails()
    {
        var measures = Enumerable.Range(0, 11).Select(_ => new AxisItem("measure::Internet Sales::Internet Total Sales", "without-details")).ToList();
        // Use distinct object ids is not possible with one measure in the fixture, so use
        // a limits object with a low MaxMeasures instead of relying on 11 distinct measures.
        var definition = BaseDefinition(
            rows: new List<AxisItem> { new("column::Product::Category", "without-details") },
            measures: new List<AxisItem> { new("measure::Internet Sales::Internet Total Sales", "without-details") });

        var limits = QueryLimits.CreateDefault();
        limits.MaxMeasures = 0;

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), limits);

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.TooManyMeasures);
    }

    [Fact]
    public void Validate_TooManyFieldsOnAxis_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem>
        {
            new("column::Product::Name", "without-details"),
            new("column::Product::Category", "without-details")
        });

        var limits = QueryLimits.CreateDefault();
        limits.MaxFieldsPerAxis = 1;

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), limits);

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.TooManyFieldsOnAxis);
    }

    [Fact]
    public void Validate_ModelMismatch_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with { ModelId = "other-model" };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.ModelMismatch);
    }

    [Fact]
    public void Validate_UnsupportedSchemaVersion_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with { SchemaVersion = 2 };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnsupportedSchemaVersion);
    }

    [Fact]
    public void Validate_FilterTypeMismatch_ClientClaimedTypeDoesNotMatchColumnDataType_Fails()
    {
        var filters = new List<FilterAxisItem>
        {
            new("column::Product::Category", "include", new List<FilterValue> { new("int64", "5", "5") })
        };
        var definition = BaseDefinition(
            rows: new List<AxisItem> { new("column::Product::Category", "without-details") },
            filters: filters);

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.FilterTypeMismatch);
    }

    [Fact]
    public void Validate_FilterValueMalformedForDeclaredType_Fails()
    {
        var metadataWithIntColumn = new ModelMetadata(
            "test-model",
            "TestCube",
            new List<TableMetadata>
            {
                new("Sales", true, new List<ColumnMetadata> { new("Quantity", "int64", true) }, new List<MeasureMetadata> { new("Total", true, "decimal", null) }, Array.Empty<HierarchyMetadata>())
            },
            DateTimeOffset.UtcNow);

        var filters = new List<FilterAxisItem>
        {
            new("column::Sales::Quantity", "include", new List<FilterValue> { new("int64", "not-a-number", "not-a-number") })
        };
        var definition = new AnalysisDefinition(
            1,
            "test-model",
            "ssas-tabular-dax",
            new List<AxisItem> { new("column::Sales::Quantity", "without-details") },
            Array.Empty<AxisItem>(),
            new List<AxisItem> { new("measure::Sales::Total", "without-details") },
            filters,
            new TotalsFlags(false, false, false),
            new SuppressionFlags(true, true, false, false));

        var result = new AnalysisValidator().Validate(definition, metadataWithIntColumn, QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.FilterValueFormat);
    }

    [Fact]
    public void Validate_EmptyFilterValues_IsAllowed_MeansAllNotAFailure()
    {
        var filters = new List<FilterAxisItem>
        {
            new("column::Product::Category", "include", Array.Empty<FilterValue>())
        };
        var definition = BaseDefinition(
            rows: new List<AxisItem> { new("column::Product::Category", "without-details") },
            filters: filters);

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.True(result.IsValid);
        Assert.Single(result.Analysis!.Filters);
        Assert.Empty(result.Analysis.Filters[0].Values);
    }

    [Fact]
    public void Validate_UnsupportedFilterMode_Fails()
    {
        var filters = new List<FilterAxisItem>
        {
            new("column::Product::Category", "sometimes", Array.Empty<FilterValue>())
        };
        var definition = BaseDefinition(
            rows: new List<AxisItem> { new("column::Product::Category", "without-details") },
            filters: filters);

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnsupportedFilterMode);
    }
    // --- Sorting and Top/Bottom N (TASK-0005) ---

    [Fact]
    public void Validate_SortByFieldAlreadyOnTargetAxis_ResolvesAsLabelSort()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            Sorts = new List<SortSpec> { new("rows", "column::Product::Category", "desc") }
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.True(result.IsValid, string.Join("; ", result.Failures.Select(f => f.Detail)));
        var sort = Assert.Single(result.Analysis!.Sorts!);
        Assert.Equal(ResolvedSortKind.Label, sort.Kind);
        Assert.Equal("desc", sort.Direction);
    }

    [Fact]
    public void Validate_SortByMeasureAlreadyInAnalysis_ResolvesAsMeasureSort()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            Sorts = new List<SortSpec> { new("rows", "measure::Internet Sales::Internet Total Sales", "asc") }
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.True(result.IsValid);
        var sort = Assert.Single(result.Analysis!.Sorts!);
        Assert.Equal(ResolvedSortKind.Measure, sort.Kind);
    }

    [Fact]
    public void Validate_SortByObjectNotAlreadyOnAnalysis_Fails_NeverDoesFreshAuthorizedLookup()
    {
        // "Name" is a real, authorized, visible column on Product -- but it is NOT part
        // of this analysis's rows/columns/measures. A sort must never become a fresh
        // authorization lookup, so this must fail even though the object itself would
        // otherwise be authorized.
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            Sorts = new List<SortSpec> { new("rows", "column::Product::Name", "asc") }
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.SortByNotOnAnalysis);
    }

    [Fact]
    public void Validate_SortByHiddenColumn_Fails_RejectedSameAsUnauthorizedFilterColumn()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            Sorts = new List<SortSpec> { new("rows", "column::Product::Hidden Column", "asc") }
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.SortByNotOnAnalysis);
    }

    [Fact]
    public void Validate_DuplicateSort_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            Sorts = new List<SortSpec>
            {
                new("rows", "column::Product::Category", "asc"),
                new("rows", "column::Product::Category", "desc")
            }
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.DuplicateSort);
    }

    [Fact]
    public void Validate_TooManySorts_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            Sorts = new List<SortSpec> { new("rows", "column::Product::Category", "asc") }
        };
        var limits = QueryLimits.CreateDefault();
        limits.MaxSorts = 0;

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), limits);

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.TooManySorts);
    }

    [Fact]
    public void Validate_UnsupportedSortTarget_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            Sorts = new List<SortSpec> { new("diagonal", "column::Product::Category", "asc") }
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnsupportedSortTarget);
    }

    [Fact]
    public void Validate_UnsupportedSortDirection_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            Sorts = new List<SortSpec> { new("rows", "column::Product::Category", "sideways") }
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnsupportedSortDirection);
    }

    [Fact]
    public void Validate_SortByMeasure_TargetAxisEmpty_Fails()
    {
        var definition = BaseDefinition(columns: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            Sorts = new List<SortSpec> { new("rows", "measure::Internet Sales::Internet Total Sales", "asc") }
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.SortTargetAxisEmpty);
    }

    [Fact]
    public void Validate_TopBottom_HappyPath_ResolvesAgainstAlreadyResolvedMeasure()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            TopBottom = new TopBottomSpec("rows", "measure::Internet Sales::Internet Total Sales", "top", 10)
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.True(result.IsValid, string.Join("; ", result.Failures.Select(f => f.Detail)));
        Assert.NotNull(result.Analysis!.TopBottom);
        Assert.Equal(10, result.Analysis.TopBottom!.Count);
    }

    [Fact]
    public void Validate_TopBottomByNotAMeasureAlreadyInAnalysis_Fails_NeverDoesFreshAuthorizedLookup()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            // "Hidden Measure" is authorized in metadata but not part of this analysis's
            // own Measures list; a fresh lookup must never be attempted.
            TopBottom = new TopBottomSpec("rows", "measure::Internet Sales::Hidden Measure", "top", 5)
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.TopBottomByNotAMeasure);
    }

    [Fact]
    public void Validate_TopBottomCountZero_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            TopBottom = new TopBottomSpec("rows", "measure::Internet Sales::Internet Total Sales", "top", 0)
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.TopBottomCountOutOfRange);
    }

    [Fact]
    public void Validate_TopBottomCountExceedsLimit_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            TopBottom = new TopBottomSpec("rows", "measure::Internet Sales::Internet Total Sales", "top", 5)
        };
        var limits = QueryLimits.CreateDefault();
        limits.MaxTopBottomCount = 3;

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), limits);

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.TopBottomCountOutOfRange);
    }

    [Fact]
    public void Validate_TopBottomTargetAxisEmpty_Fails()
    {
        var definition = BaseDefinition(columns: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            TopBottom = new TopBottomSpec("rows", "measure::Internet Sales::Internet Total Sales", "top", 5)
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.TopBottomTargetAxisEmpty);
    }

    [Fact]
    public void Validate_UnsupportedTopBottomDirection_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            TopBottom = new TopBottomSpec("rows", "measure::Internet Sales::Internet Total Sales", "middle", 5)
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnsupportedTopBottomDirection);
    }

    [Fact]
    public void Validate_UnsupportedTopBottomTarget_Fails()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") }) with
        {
            TopBottom = new TopBottomSpec("diagonal", "measure::Internet Sales::Internet Total Sales", "top", 5)
        };

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnsupportedTopBottomTarget);
    }

    // TASK-0017: Hierarchy/Level object IDs. A Level resolves to its underlying column
    // before validation, so from ResolvedFieldItem onward a level is indistinguishable
    // from the matching column -- these tests prove the visibility gating and the
    // resolution equivalence/duplicate-detection fix the architect plan required.

    [Fact]
    public void Validate_VisibleLevel_ResolvesToUnderlyingColumn()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("level::Product::Product Hierarchy::Category Level", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.True(result.IsValid);
        Assert.NotNull(result.Analysis);
        var row = Assert.Single(result.Analysis!.Rows);
        Assert.Equal(AnalysisObjectKind.Column, row.Kind);
        Assert.Equal("Product", row.TableName);
        Assert.Equal("Category", row.MemberName);
        Assert.Equal("string", row.DataType);
    }

    [Fact]
    public void Validate_LevelUnderHiddenHierarchy_IsTreatedAsUnknown()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("level::Product::Hidden Hierarchy::Name Level", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnknownObject);
    }

    // Proves the hierarchy's own IsHidden and the underlying resolved column's IsVisible
    // are BOTH actually enforced (not just one of the two), i.e. the pre-combined
    // LevelMetadata.IsVisible gate genuinely gates access -- a visible hierarchy whose
    // level resolves to a hidden column must still be rejected.
    [Fact]
    public void Validate_LevelResolvingToHiddenColumn_IsTreatedAsUnknown_EvenWhenHierarchyIsVisible()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("level::Product::Hierarchy With Hidden Column Level::Hidden Column Level", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnknownObject);
    }

    [Fact]
    public void Validate_LevelUnderHiddenTable_IsTreatedAsUnknown()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("level::Hidden Table::Hidden Table Hierarchy::X Level", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnknownObject);
    }

    [Fact]
    public void Validate_LevelAndItsUnderlyingColumn_ProduceIdenticalResolvedFields()
    {
        var levelDefinition = BaseDefinition(rows: new List<AxisItem> { new("level::Product::Product Hierarchy::Category Level", "without-details") });
        var columnDefinition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") });

        var levelResult = new AnalysisValidator().Validate(levelDefinition, BuildMetadata(), QueryLimits.CreateDefault());
        var columnResult = new AnalysisValidator().Validate(columnDefinition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.True(levelResult.IsValid);
        Assert.True(columnResult.IsValid);
        var levelRow = Assert.Single(levelResult.Analysis!.Rows);
        var columnRow = Assert.Single(columnResult.Analysis!.Rows);

        Assert.Equal(columnRow.TableName, levelRow.TableName);
        Assert.Equal(columnRow.MemberName, levelRow.MemberName);
        Assert.Equal(columnRow.DataType, levelRow.DataType);
        Assert.Equal(columnRow.Kind, levelRow.Kind);
    }

    // Required proof for the architect plan's section 4 correctness fix: once a level::...
    // ID and a column::... ID can resolve to the same physical (TableName, MemberName),
    // the ObjectId-keyed duplicate checks alone would miss it. Same axis -> DuplicateOnAxis.
    [Fact]
    public void Validate_ColumnAndItsLevel_OnSameAxis_Fails_DuplicateOnAxis()
    {
        var definition = BaseDefinition(rows: new List<AxisItem>
        {
            new("column::Product::Category", "without-details"),
            new("level::Product::Product Hierarchy::Category Level", "without-details"),
        });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.DuplicateOnAxis);
    }

    // Opposite axes -> DuplicateGroupByName (CheckCrossAxisDuplicate).
    [Fact]
    public void Validate_ColumnAndItsLevel_OnOppositeAxes_Fails_DuplicateGroupByName()
    {
        var definition = BaseDefinition(
            rows: new List<AxisItem> { new("column::Product::Category", "without-details") },
            columns: new List<AxisItem> { new("level::Product::Product Hierarchy::Category Level", "without-details") });

        var result = new AnalysisValidator().Validate(definition, BuildMetadata(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.DuplicateGroupByName);
    }

    // --- TASK-0021: threading the model-defined sort target -------------------------
    //
    // The validator is the one hop between the metadata snapshot and the compiler. What it
    // fails to carry, the compiler cannot use; what it carries wrongly, the compiler orders
    // by. Both the direct-column path and the level path are covered, plus the dangling-level
    // case, which must stay silent rather than throw or match another table's column.

    private const string SortTarget = "Category Sort Order";

    private static ModelMetadata MetadataWithModelSort(string levelColumnName = "Category") => new(
        "test-model",
        "TestCube",
        new List<TableMetadata>
        {
            new(
                "Product",
                true,
                new List<ColumnMetadata>
                {
                    new("Name", "string", true),
                    new("Category", "string", true, SortByColumnName: SortTarget),
                    // The target is hidden, which is the real corporate shape: the column
                    // carrying business order is not itself insertable.
                    new(SortTarget, "int64", false)
                },
                Array.Empty<MeasureMetadata>(),
                new List<HierarchyMetadata>
                {
                    new(
                        "Product Hierarchy",
                        true,
                        new List<LevelMetadata> { new("Category Level", true, 0, levelColumnName, "string") })
                }),
            new(
                "Internet Sales",
                true,
                // Same column name in another table, deliberately WITHOUT a sort relation:
                // resolution must stay scoped to the field's own table.
                new List<ColumnMetadata> { new("Category", "string", true) },
                new List<MeasureMetadata> { new("Internet Total Sales", true, "decimal", "$#,0.00") },
                Array.Empty<HierarchyMetadata>())
        },
        DateTimeOffset.UtcNow);

    [Fact]
    public void Validate_ColumnWithModelSort_CarriesTheTargetToTheResolvedField()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Category", "without-details") });

        var result = new AnalysisValidator().Validate(definition, MetadataWithModelSort(), QueryLimits.CreateDefault());

        Assert.True(result.IsValid);
        Assert.Equal(SortTarget, result.Analysis!.Rows.Single().SortByColumnName);
    }

    [Fact]
    public void Validate_ColumnWithoutModelSort_CarriesNoTarget()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Product::Name", "without-details") });

        var result = new AnalysisValidator().Validate(definition, MetadataWithModelSort(), QueryLimits.CreateDefault());

        Assert.True(result.IsValid);
        Assert.Null(result.Analysis!.Rows.Single().SortByColumnName);
    }

    [Fact]
    public void Validate_SameColumnNameInAnotherTable_DoesNotBorrowItsNeighboursRelation()
    {
        var definition = BaseDefinition(rows: new List<AxisItem> { new("column::Internet Sales::Category", "without-details") });

        var result = new AnalysisValidator().Validate(definition, MetadataWithModelSort(), QueryLimits.CreateDefault());

        Assert.True(result.IsValid);
        Assert.Null(result.Analysis!.Rows.Single().SortByColumnName);
    }

    [Fact]
    public void Validate_LevelWithModelSort_ResolvesTheTargetThroughItsUnderlyingColumn()
    {
        // A level is authorized as an ordinary reference to its underlying column, and the
        // relation is declared on that column -- not on the level.
        var definition = BaseDefinition(
            rows: new List<AxisItem> { new("level::Product::Product Hierarchy::Category Level", "without-details") });

        var result = new AnalysisValidator().Validate(definition, MetadataWithModelSort(), QueryLimits.CreateDefault());

        Assert.True(result.IsValid);
        Assert.Equal(SortTarget, result.Analysis!.Rows.Single().SortByColumnName);
    }

    [Fact]
    public void Validate_LevelWhoseColumnIsMissing_StaysValidWithNoTarget()
    {
        // A level pointing at a column that is not in the table -- renamed in the model, or
        // absent from this caller's snapshot. Ordering falls back to the caption; it must not
        // throw and must not reach for a same-named column elsewhere.
        var definition = BaseDefinition(
            rows: new List<AxisItem> { new("level::Product::Product Hierarchy::Category Level", "without-details") });

        var result = new AnalysisValidator().Validate(
            definition,
            MetadataWithModelSort(levelColumnName: "Renamed Away"),
            QueryLimits.CreateDefault());

        Assert.True(result.IsValid);
        Assert.Null(result.Analysis!.Rows.Single().SortByColumnName);
    }

    [Fact]
    public void Validate_ModelSortTargetItself_IsStillNotInsertable()
    {
        // Being someone's sort target grants no visibility of its own.
        var definition = BaseDefinition(rows: new List<AxisItem> { new($"column::Product::{SortTarget}", "without-details") });

        var result = new AnalysisValidator().Validate(definition, MetadataWithModelSort(), QueryLimits.CreateDefault());

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, f => f.Code == ValidationFailureCode.UnknownObject);
    }
}
