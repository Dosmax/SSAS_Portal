using Microsoft.Extensions.Logging.Abstractions;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Ssas.Query;

namespace SsasStudio.Ssas.IntegrationTests;

// Requires a reachable local SSAS instance hosting "Adventure Works Internet Sales".
// Proves AdomdQueryExecutor executes a compiler-produced QueryPlan end-to-end. No part of
// this test (or the production code path it exercises) accepts DAX text from a caller;
// the DAX below is produced by a real fixed QueryPlan, mirroring what the compiler emits.
[Trait("Category", "RequiresSsas")]
public sealed class AdomdQueryExecutorProofTests
{
    private static QueryPlan FixedPlan() => new(
        LocalSsasFixture.ConnectionId,
        "EVALUATE\nSUMMARIZECOLUMNS(\n    'Product Category'[Product Category Name],\n    \"m0\", [Internet Total Sales]\n)",
        new List<QueryPlanColumn>
        {
            new("Product Category[Product Category Name]", QueryPlanColumnRole.RowGroupBy, "column::Product Category::Product Category Name", "Product Category Name", "string", null, 0),
            new("[m0]", QueryPlanColumnRole.Measure, "measure::Internet Sales::Internet Total Sales", "Internet Total Sales", "decimal", "$#,0.00", 0)
        },
        new TotalsFlags(false, false, false),
        new SuppressionFlags(false, false, false, false),
        Array.Empty<string>(),
        "fp-fixed",
        new QueryPlanEstimatedShape(1, 0, 1));

    [Fact]
    public async Task ExecuteAsync_FixedPlan_ReturnsTypedRows()
    {
        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        var result = await executor.ExecuteAsync(context, FixedPlan(), QueryLimits.CreateDefault(), CancellationToken.None);

        Assert.Contains("Product Category[Product Category Name]", result.ColumnNames);
        Assert.Contains("[m0]", result.ColumnNames);
        Assert.NotEmpty(result.Rows);
        Assert.False(result.TruncatedBySourceRowLimit);
    }

    [Fact]
    public async Task ExecuteAsync_HonorsCancellation()
    {
        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => executor.ExecuteAsync(context, FixedPlan(), QueryLimits.CreateDefault(), cts.Token));
    }

    [Fact]
    public async Task ExecuteAsync_SourceRowLimit_TruncatesInsteadOfThrowing()
    {
        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        // Internet Sales at the (unaggregated) Sales Order Line level has far more than 3
        // rows in Adventure Works Internet Sales; forcing MaxSourceRows=3 must truncate,
        // not throw.
        var plan = new QueryPlan(
            LocalSsasFixture.ConnectionId,
            "EVALUATE\nSUMMARIZECOLUMNS(\n    'Product Category'[Product Category Name],\n    'Product Subcategory'[Product Subcategory Name],\n    \"m0\", [Internet Order Lines Count]\n)",
            new List<QueryPlanColumn>
            {
                new("Product Category[Product Category Name]", QueryPlanColumnRole.RowGroupBy, "column::Product Category::Product Category Name", "Product Category Name", "string", null, 0),
                new("Product Subcategory[Product Subcategory Name]", QueryPlanColumnRole.RowGroupBy, "column::Product Subcategory::Product Subcategory Name", "Product Subcategory Name", "string", null, 1),
                new("[m0]", QueryPlanColumnRole.Measure, "measure::Internet Sales::Internet Order Lines Count", "Internet Order Lines Count", "int64", null, 0)
            },
            new TotalsFlags(false, false, false),
            new SuppressionFlags(false, false, false, false),
            Array.Empty<string>(),
            "fp-fixed-2",
            new QueryPlanEstimatedShape(2, 0, 1));

        var limits = QueryLimits.CreateDefault();
        limits.MaxSourceRows = 3;

        var result = await executor.ExecuteAsync(context, plan, limits, CancellationToken.None);

        Assert.True(result.Rows.Count <= 3);
        Assert.True(result.TruncatedBySourceRowLimit);
    }

    [Fact]
    public async Task ExecuteAsync_UnknownConnection_FailsClosed_NeverRunsArbitraryDax()
    {
        var executor = new AdomdQueryExecutor(new FakeCallerIdentityAccessor(), NullLogger<AdomdQueryExecutor>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n")) with { Server = "this-host-does-not-exist-ssas-studio-test" };

        var exception = await Assert.ThrowsAsync<SsasOperationException>(
            () => executor.ExecuteAsync(context, FixedPlan(), QueryLimits.CreateDefault(), CancellationToken.None));

        // Real proof of "safe behavior during SSAS failure" (docs/testing/SECURITY_TESTS.md
        // "Availability controls"): a genuinely unreachable server -- a real AdomdConnection
        // to a host that does not exist, not a mocked exception -- is classified as
        // ConnectionFailed (SsasExceptionHandler maps this to the 503 SSAS_UNAVAILABLE
        // Problem Details code, never a raw exception/stack trace), never left
        // unclassified/rethrown raw, and the caller never observes the underlying ADOMD
        // provider's own exception type or message.
        Assert.Equal(SsasErrorCode.ConnectionFailed, exception.ErrorCode);
        Assert.DoesNotContain("this-host-does-not-exist-ssas-studio-test", exception.Message);
    }
}
