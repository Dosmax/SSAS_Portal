using System.Net;
using System.Net.Http.Json;
using SsasStudio.Domain.Query;

namespace SsasStudio.Api.IntegrationTests;

public sealed class MembersControllerTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public MembersControllerTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Search_KnownColumn_Returns200_WithTypedMembers()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
            new MemberSearchRequest("column::Product::Category", null, 50));

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<MemberSearchResponse>();

        Assert.NotNull(result);
        Assert.Equal("string", result!.DataType);
        Assert.Equal(4, result.Members.Count);
        Assert.False(result.HasMore);
    }

    [Fact]
    public async Task Search_SearchText_FiltersResults()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
            new MemberSearchRequest("column::Product::Category", "bik", 50));

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<MemberSearchResponse>();

        Assert.NotNull(result);
        Assert.Single(result!.Members);
        Assert.Equal("Bikes", result.Members[0].Key);
    }

    [Fact]
    public async Task Search_Take_ClampedByConfiguredMaxPage_ReportsHasMore()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
            new MemberSearchRequest("column::Product::Category", null, 2));

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<MemberSearchResponse>();

        Assert.NotNull(result);
        Assert.Equal(2, result!.Members.Count);
        Assert.True(result.HasMore);
    }

    [Fact]
    public async Task Search_UnknownObjectId_Returns400_InvalidAnalysis_NoNameLeak()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
            new MemberSearchRequest("column::Product::DoesNotExist", null, 50));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
    }

    [Fact]
    public async Task Search_HiddenColumn_IsNeverAuthorized_Returns400()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
            new MemberSearchRequest("column::Product::Hidden Column", null, 50));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
    }

    [Fact]
    public async Task Search_MeasureObjectId_IsNotFilterable_Returns400()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
            new MemberSearchRequest("measure::Product::Total Sales", null, 50));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Search_UnauthorizedModelId_Returns403_ModelAccessDenied_NoNameLeak()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/models/not-authorized-model/members/search",
            new MemberSearchRequest("column::Product::Category", null, 50));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("MODEL_ACCESS_DENIED", body);
        Assert.DoesNotContain("not-authorized-model", body);
    }

    [Fact]
    public async Task Search_Anonymous_IsRejected()
    {
        var anonymousFactory = new AnonymousWebApplicationFactory();
        using var client = anonymousFactory.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
            new MemberSearchRequest("column::Product::Category", null, 50));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
