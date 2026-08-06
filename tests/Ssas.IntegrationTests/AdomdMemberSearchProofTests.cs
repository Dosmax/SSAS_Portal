using Microsoft.Extensions.Logging.Abstractions;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Ssas.Query;

namespace SsasStudio.Ssas.IntegrationTests;

// Requires a reachable local SSAS instance hosting "Adventure Works Internet Sales".
// Proves AdomdMemberSearchService executes a real, MemberSearchDaxBuilder-produced query
// end-to-end against SSAS, exercising the CONTAINSSTRING/TOPN shape SsasDaxCompilerTests
// and MemberSearchDaxBuilderTests only prove statically.
[Trait("Category", "RequiresSsas")]
public sealed class AdomdMemberSearchProofTests
{
    private static readonly ColumnAuthorization.ResolvedColumn ProductCategoryName =
        new("Product Category", "Product Category Name", "string");

    [Fact]
    public async Task SearchAsync_NoSearchText_ReturnsRealDistinctCategoryValues()
    {
        var service = new AdomdMemberSearchService(new FakeCallerIdentityAccessor(), NullLogger<AdomdMemberSearchService>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        var result = await service.SearchAsync(context, ProductCategoryName, null, 50, QueryLimits.CreateDefault(), CancellationToken.None);

        Assert.NotEmpty(result.Members);
        Assert.Contains(result.Members, m => m.Key == "Bikes");
        Assert.False(result.HasMore);
    }

    [Fact]
    public async Task SearchAsync_SearchText_FiltersToMatchingRealValues()
    {
        var service = new AdomdMemberSearchService(new FakeCallerIdentityAccessor(), NullLogger<AdomdMemberSearchService>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        var result = await service.SearchAsync(context, ProductCategoryName, "bik", 50, QueryLimits.CreateDefault(), CancellationToken.None);

        Assert.All(result.Members, m => Assert.Contains("bik", m.Key, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Members, m => m.Key == "Bikes");
    }

    [Fact]
    public async Task SearchAsync_SmallTake_ReportsHasMore()
    {
        var service = new AdomdMemberSearchService(new FakeCallerIdentityAccessor(), NullLogger<AdomdMemberSearchService>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        // Adventure Works Internet Sales has 4 product categories; requesting 1 must report
        // more are available rather than silently returning a short, complete-looking page.
        var result = await service.SearchAsync(context, ProductCategoryName, null, 1, QueryLimits.CreateDefault(), CancellationToken.None);

        Assert.Single(result.Members);
        Assert.True(result.HasMore);
    }

    // Real-SSAS proof that MemberSearchDaxBuilder's FORMAT(...) wrapping for non-string
    // types actually executes and filters against real SSAS, not just a static DAX-text
    // assertion (MemberSearchDaxBuilderTests only proves the shape, not that SSAS accepts
    // and evaluates it correctly).
    [Fact]
    public async Task SearchAsync_SearchTextAgainstNumericColumn_FiltersToMatchingRealValues()
    {
        var calendarYear = new ColumnAuthorization.ResolvedColumn("Date", "Calendar Year", "int64");
        var service = new AdomdMemberSearchService(new FakeCallerIdentityAccessor(), NullLogger<AdomdMemberSearchService>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        var unfiltered = await service.SearchAsync(context, calendarYear, null, 50, QueryLimits.CreateDefault(), CancellationToken.None);
        Assert.NotEmpty(unfiltered.Members);

        // Search for the last two digits of a real year value present in the unfiltered
        // page, so this proof holds regardless of exactly which years this local sample
        // model actually contains.
        var sampleYear = unfiltered.Members[0].Key;
        var searchText = sampleYear[^2..];

        var filtered = await service.SearchAsync(context, calendarYear, searchText, 50, QueryLimits.CreateDefault(), CancellationToken.None);

        Assert.NotEmpty(filtered.Members);
        Assert.All(filtered.Members, m => Assert.Contains(searchText, m.Key, StringComparison.Ordinal));
        Assert.Contains(filtered.Members, m => m.Key == sampleYear);
    }

    [Fact]
    public async Task SearchAsync_KeysRoundTripThroughTypedValueFormat()
    {
        var service = new AdomdMemberSearchService(new FakeCallerIdentityAccessor(), NullLogger<AdomdMemberSearchService>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        var result = await service.SearchAsync(context, ProductCategoryName, null, 50, QueryLimits.CreateDefault(), CancellationToken.None);

        Assert.All(result.Members, m => Assert.True(TypedValueFormat.IsWellFormed("string", m.Key)));
    }
}
