using System.Net;
using System.Net.Http.Json;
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
        var metadata = await response.Content.ReadFromJsonAsync<ModelMetadata>();
        Assert.NotNull(metadata);
        Assert.NotEmpty(metadata!.Tables);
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
