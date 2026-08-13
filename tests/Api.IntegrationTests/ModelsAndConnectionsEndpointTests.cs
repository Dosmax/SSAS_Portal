using System.Net;
using System.Net.Http.Json;
using SsasStudio.Api.Contracts.Metadata;
using SsasStudio.Domain.Connections;
using SsasStudio.Domain.Metadata;

namespace SsasStudio.Api.IntegrationTests;

public sealed class ModelsAndConnectionsEndpointTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public ModelsAndConnectionsEndpointTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetConnections_Authenticated_ReturnsAuthorizedCatalogOnly()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/v1/connections");

        response.EnsureSuccessStatusCode();
        var connections = await response.Content.ReadFromJsonAsync<List<ConnectionProfile>>();
        Assert.NotNull(connections);
        Assert.Single(connections!);
        Assert.Equal(FakeConnectionCatalog.Known.Id, connections![0].Id);
    }

    [Fact]
    public async Task GetMetadata_KnownModelId_ReturnsMetadata()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/v1/models/{FakeConnectionCatalog.Known.Id}/metadata");

        response.EnsureSuccessStatusCode();
        // Deserialized as the PUBLIC contract, not the internal ModelMetadata: reading the
        // wire through the domain type would accept a body that leaked internal properties.
        var metadata = await response.Content.ReadFromJsonAsync<ModelMetadataResponse>();
        Assert.NotNull(metadata);
        Assert.NotEmpty(metadata!.Tables);
    }

    /// <summary>
    /// TASK-0021 boundary regression. The fake model gives "Category" a model-defined sort
    /// target that is a hidden column, which is the real corporate shape (measured: all 35
    /// visible columns that declare one point at a hidden target). The RELATION must not
    /// reach the browser: it is a query-plan detail, and following it would tell a caller
    /// which hidden column carries a visible one's business order.
    ///
    /// Scope note, stated rather than assumed: this does not assert the target's NAME is
    /// absent from the body. Hidden columns are themselves still serialized today -- a
    /// pre-existing exposure, deliberately deferred to TASK-0023 -- so the name appears as
    /// its own column entry either way. What this proves is that TASK-0021 adds no new
    /// disclosure on top of that.
    /// </summary>
    [Fact]
    public async Task GetMetadata_ColumnWithModelSortTarget_DoesNotSerializeTheRelation()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/v1/models/{FakeConnectionCatalog.Known.Id}/metadata");

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();

        // Raw body, not a parsed shape: any route back onto the wire fails this -- a mapped
        // property, a renamed one, or the domain record being returned directly again.
        Assert.DoesNotContain("sortByColumnName", body, StringComparison.OrdinalIgnoreCase);

        using var document = System.Text.Json.JsonDocument.Parse(body);
        var columns = document.RootElement.GetProperty("tables")[0].GetProperty("columns");
        var category = columns.EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Category");

        // The whole property set, so a relation cannot slip back in under another name.
        Assert.Equal(
            new[] { "name", "dataType", "isVisible" },
            category.EnumerateObject().Select(p => p.Name).ToArray());

        // The relation is genuinely present in what the endpoint was handed, so the
        // assertions above prove suppression rather than passing on an empty fixture.
        var snapshot = FakeMetadataService.BuildSnapshot(FakeConnectionCatalog.Known.Id);
        var internalColumn = snapshot.Tables.Single(t => t.Name == "Product").Columns.Single(c => c.Name == "Category");
        Assert.Equal(FakeMetadataService.HiddenSortTarget, internalColumn.SortByColumnName);
    }

    // Gap 3 (code-reviewer, test-coverage): ModelsController.GetMetadata returns the domain
    // ModelMetadata record directly via Ok(metadata) with no separate response DTO, so this
    // proves the raw HTTP JSON body -- not just the domain-level ModelMetadata proofs -- has
    // the Hierarchies/Levels shape a client would actually parse, camelCase-serialized as
    // "hierarchies"/"levels".
    [Fact]
    public async Task GetMetadata_KnownModelId_SerializesHierarchiesAndLevelsAsCamelCaseJson()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/v1/models/{FakeConnectionCatalog.Known.Id}/metadata");

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        using var document = System.Text.Json.JsonDocument.Parse(body);

        var table = document.RootElement.GetProperty("tables")[0];
        var hierarchy = table.GetProperty("hierarchies")[0];
        Assert.Equal("Category Hierarchy", hierarchy.GetProperty("name").GetString());
        Assert.True(hierarchy.GetProperty("isVisible").GetBoolean());

        var level = hierarchy.GetProperty("levels")[0];
        Assert.Equal("Category", level.GetProperty("name").GetString());
        Assert.True(level.GetProperty("isVisible").GetBoolean());
        Assert.Equal(0, level.GetProperty("ordinal").GetInt32());
        Assert.Equal("Category", level.GetProperty("columnName").GetString());
        Assert.Equal("string", level.GetProperty("dataType").GetString());
    }

    [Fact]
    public async Task GetMetadata_UnknownModelId_ReturnsModelAccessDeniedProblemDetails_NoNameLeak()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/v1/models/not-authorized-model/metadata");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("MODEL_ACCESS_DENIED", body);
        Assert.DoesNotContain("not-authorized-model", body);
    }

    [Fact]
    public async Task RunReferenceQuery_KnownModelId_ReturnsFixedResult()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsync($"/api/v1/models/{FakeConnectionCatalog.Known.Id}/reference-query", content: null);

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Category", body);
    }
}
