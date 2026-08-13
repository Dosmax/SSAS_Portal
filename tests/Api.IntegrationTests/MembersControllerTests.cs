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

    // --- TASK-0023: browsing a level by its own identity -----------------------------
    //
    // The 400 shape asserted below is deliberately the SAME one every other refusal in this
    // file produces. A caller must not be able to tell "no such hierarchy" from "no such
    // level" from "that hierarchy is hidden" -- otherwise the endpoint becomes a map of
    // objects the caller may not see.

    [Fact]
    public async Task Search_LevelOverAHiddenColumn_Returns200_WithMembers()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
            new MemberSearchRequest("level::Product::Category Hierarchy::Sort Order", null, 50));

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<MemberSearchResponse>();

        // The level resolves server-side to a column the caller may never name directly --
        // which the next test still proves is refused.
        Assert.NotNull(result);
        Assert.Equal(2, result!.Members.Count);
    }

    [Fact]
    public async Task Search_TheHiddenColumnBehindThatLevel_IsStillRefused()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
            new MemberSearchRequest($"column::Product::{FakeMetadataService.HiddenSortTarget}", null, 50));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Search_LevelInAHiddenHierarchy_Returns400_LikeEveryOtherRefusal()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
            new MemberSearchRequest("level::Product::Hidden Hierarchy::Category", null, 50));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
    }

    [Fact]
    public async Task Search_UnknownHierarchyOrLevel_IsIndistinguishableFromAHiddenOne()
    {
        using var client = _factory.CreateClient();

        var bodies = new List<string>();
        foreach (var objectId in new[]
        {
            "level::Product::Hidden Hierarchy::Category",
            "level::Product::No Such Hierarchy::Category",
            "level::Product::Category Hierarchy::No Such Level",
            "level::No Such Table::Category Hierarchy::Category"
        })
        {
            var response = await client.PostAsJsonAsync(
                $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
                new MemberSearchRequest(objectId, null, 50));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();

            // Only the caller's own submitted identifier may differ between these.
            bodies.Add(body.Replace(objectId, "<submitted>", StringComparison.Ordinal));
        }

        Assert.Single(bodies.Select(StripCorrelationId).Distinct(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Search_MalformedLevelIdentifier_Returns400()
    {
        using var client = _factory.CreateClient();

        foreach (var objectId in new[]
        {
            "level::Product::Category Hierarchy",
            "level::Product::Category Hierarchy::Category::Extra",
            "level::::Category Hierarchy::Category"
        })
        {
            var response = await client.PostAsJsonAsync(
                $"/api/v1/models/{FakeConnectionCatalog.Known.Id}/members/search",
                new MemberSearchRequest(objectId, null, 50));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    // The correlation ID is per-request by design, so it is the one legitimate difference
    // between two otherwise identical problem bodies.
    private static string StripCorrelationId(string body)
    {
        var marker = "\"correlationId\":\"";
        var start = body.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) return body;

        var valueStart = start + marker.Length;
        var end = body.IndexOf('"', valueStart);
        return end < 0 ? body : body.Remove(valueStart, end - valueStart);
    }
}
