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

    [Fact]
    public async Task SearchAsync_KeysRoundTripThroughTypedValueFormat()
    {
        var service = new AdomdMemberSearchService(new FakeCallerIdentityAccessor(), NullLogger<AdomdMemberSearchService>.Instance);
        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        var result = await service.SearchAsync(context, ProductCategoryName, null, 50, QueryLimits.CreateDefault(), CancellationToken.None);

        Assert.All(result.Members, m => Assert.True(TypedValueFormat.IsWellFormed("string", m.Key)));
    }
}
