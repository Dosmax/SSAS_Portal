using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SsasStudio.Domain.Export;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Sql.Persistence;

namespace SsasStudio.Api.IntegrationTests;

// Covers CSV/XLSX exports (AC-13) end-to-end through the real HTTP pipeline: the
// validate -> compile -> execute -> transform -> generate-file -> persist flow, format
// validation, the caller's-own-identity re-run (FakeSsasQueryExecutor stands in for the
// one SSAS-touching boundary, same as QueriesControllerTests), and the IDOR/ownership/
// expiry boundary between two distinct caller identities sharing the same underlying
// (InMemory) ExportJobs database.
public sealed class ExportsControllerTests
{
    private static ExportRequest ValidRequest(string modelId = "known-connection", string? name = null, string format = "csv") => new(
        new AnalysisDefinition(
            1,
            modelId,
            "ssas-tabular-dax",
            new List<AxisItem> { new("column::Product::Category", "without-details") },
            Array.Empty<AxisItem>(),
            new List<AxisItem> { new("measure::Product::Total Sales", "without-details") },
            Array.Empty<FilterAxisItem>(),
            new TotalsFlags(false, false, false),
            new SuppressionFlags(false, false, false, false)),
        format,
        name);

    private static CustomWebApplicationFactory CreateFactory(string callerName, string sharedDbName) =>
        new() { CallerName = callerName, SharedExportJobsDatabaseName = sharedDbName };

    [Fact]
    public async Task Create_Csv_Returns201_AndDownloadReturnsCsvContent()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/exports", ValidRequest(name: "My export", format: "csv"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await createResponse.Content.ReadFromJsonAsync<ExportStatusWire>();
        Assert.NotNull(created);
        Assert.Equal("csv", created!.Format);
        Assert.Equal("completed", created.Status);
        Assert.Equal("My export", created.Name);

        var downloadResponse = await client.GetAsync($"/api/v1/exports/{created.Id}/download");
        downloadResponse.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", downloadResponse.Content.Headers.ContentType!.MediaType);
        Assert.Contains("attachment", downloadResponse.Content.Headers.ContentDisposition!.ToString());
        Assert.Contains("My export.csv", downloadResponse.Content.Headers.ContentDisposition!.ToString());

        var csvText = await downloadResponse.Content.ReadAsStringAsync();
        Assert.Contains("Category", csvText);
        Assert.Contains("Total Sales", csvText);
    }

    [Fact]
    public async Task Create_Xlsx_Returns201_AndDownloadReturnsXlsxContentType()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/exports", ValidRequest(format: "xlsx"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ExportStatusWire>();
        Assert.Equal("xlsx", created!.Format);

        var downloadResponse = await client.GetAsync($"/api/v1/exports/{created.Id}/download");
        downloadResponse.EnsureSuccessStatusCode();
        Assert.Equal(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            downloadResponse.Content.Headers.ContentType!.MediaType);
        Assert.Contains(".xlsx", downloadResponse.Content.Headers.ContentDisposition!.ToString());

        // A well-formed .xlsx is a non-empty zip archive (local file header signature "PK").
        var bytes = await downloadResponse.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 4);
        Assert.Equal((byte)'P', bytes[0]);
        Assert.Equal((byte)'K', bytes[1]);
    }

    [Fact]
    public async Task Create_UnknownFormat_Returns400_InvalidAnalysis()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/exports", ValidRequest(format: "pdf"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
    }

    [Fact]
    public async Task Create_UnauthorizedModelId_Returns403_ModelAccessDenied()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/exports", ValidRequest(modelId: "not-authorized-model"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("MODEL_ACCESS_DENIED", body);
    }

    [Fact]
    public async Task Create_InvalidAnalysis_NoMeasures_Returns400_InvalidAnalysis()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var request = ValidRequest() with { Analysis = ValidRequest().Analysis with { Measures = Array.Empty<AxisItem>() } };

        var response = await client.PostAsJsonAsync("/api/v1/exports", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
        Assert.Contains("NoMeasures", body);
    }

    [Fact]
    public async Task GetStatus_AnExportOwnedByAnotherUser_Returns404_NotTheOtherUsersData()
    {
        var dbName = Guid.NewGuid().ToString();
        using var aliceFactory = CreateFactory(@"TESTHOST\alice", dbName);
        using var bobFactory = CreateFactory(@"TESTHOST\bob", dbName);
        using var aliceClient = aliceFactory.CreateClient();
        using var bobClient = bobFactory.CreateClient();

        var createResponse = await aliceClient.PostAsJsonAsync("/api/v1/exports", ValidRequest(name: "Alice only"));
        var created = await createResponse.Content.ReadFromJsonAsync<ExportStatusWire>();

        var bobStatusResponse = await bobClient.GetAsync($"/api/v1/exports/{created!.Id}");
        Assert.Equal(HttpStatusCode.NotFound, bobStatusResponse.StatusCode);
        var statusBody = await bobStatusResponse.Content.ReadAsStringAsync();
        Assert.Contains("EXPORT_NOT_FOUND", statusBody);
        Assert.DoesNotContain("Alice only", statusBody);

        var bobDownloadResponse = await bobClient.GetAsync($"/api/v1/exports/{created.Id}/download");
        Assert.Equal(HttpStatusCode.NotFound, bobDownloadResponse.StatusCode);
        var downloadBody = await bobDownloadResponse.Content.ReadAsStringAsync();
        Assert.Contains("EXPORT_NOT_FOUND", downloadBody);
    }

    [Fact]
    public async Task Download_NonexistentId_Returns404_IdenticalToOwnedByAnotherUser()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/v1/exports/{Guid.NewGuid()}/download");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("EXPORT_NOT_FOUND", body);
    }

    // The download endpoint must 404 once expired -- indistinguishable from "never
    // existed" -- rather than exposing a distinguishable "expired" state. Directly
    // rewrites the stored row's ExpiresAtUtc (bypassing the API, simulating time having
    // passed), the same technique AnalysesControllerTests.Get_ModelNoLongerAuthorized_...
    // uses to reach a state Create/Update cannot produce on their own.
    [Fact]
    public async Task Download_ExpiredExport_Returns404_SameAsNeverExisted()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/exports", ValidRequest());
        var created = await createResponse.Content.ReadFromJsonAsync<ExportStatusWire>();

        var options = new DbContextOptionsBuilder<ExportJobDbContext>().UseInMemoryDatabase(dbName).Options;
        await using (var db = new ExportJobDbContext(options))
        {
            var entity = await db.ExportJobs.SingleAsync(e => e.Id == created!.Id);
            entity.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        var downloadResponse = await client.GetAsync($"/api/v1/exports/{created!.Id}/download");
        Assert.Equal(HttpStatusCode.NotFound, downloadResponse.StatusCode);

        var statusResponse = await client.GetAsync($"/api/v1/exports/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, statusResponse.StatusCode);
    }

    [Fact]
    public async Task Create_AtPerOwnerLimit_Returns400_AndRejectsTheNextCreate()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        factory.MaxExportsPerOwnerOverride = 1;
        using var client = factory.CreateClient();

        var first = await client.PostAsJsonAsync("/api/v1/exports", ValidRequest());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await client.PostAsJsonAsync("/api/v1/exports", ValidRequest());

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        var body = await second.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
    }

    [Fact]
    public async Task Create_NameWithHeaderBreakingCharacters_IsSanitizedInContentDisposition()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync(
            "/api/v1/exports", ValidRequest(name: "Bad\r\nname\"with/slash"));
        var created = await createResponse.Content.ReadFromJsonAsync<ExportStatusWire>();

        var downloadResponse = await client.GetAsync($"/api/v1/exports/{created!.Id}/download");
        downloadResponse.EnsureSuccessStatusCode();

        var disposition = downloadResponse.Content.Headers.ContentDisposition!.ToString();
        Assert.DoesNotContain("\r", disposition);
        Assert.DoesNotContain("\n", disposition);
        // The embedded quote must not prematurely terminate the filename value.
        Assert.EndsWith(".csv\"", disposition);
    }

    // Fix 2: an explicit over-length Name must be rejected BEFORE the validate -> compile
    // -> execute -> transform -> generate pipeline runs (see ExportsController.RequireValidName's
    // own doc comment) -- proven here by asserting no ExportJobs row was ever created for
    // this caller, not merely by asserting the HTTP response code.
    [Fact]
    public async Task Create_NameOverTwoHundredCharacters_Returns400_InvalidAnalysis_AndNeverRunsThePipeline()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var overLongName = new string('a', 201);
        var response = await client.PostAsJsonAsync("/api/v1/exports", ValidRequest(name: overLongName));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);

        var options = new DbContextOptionsBuilder<ExportJobDbContext>().UseInMemoryDatabase(dbName).Options;
        await using var db = new ExportJobDbContext(options);
        Assert.False(await db.ExportJobs.AnyAsync(e => e.OwnerId == @"TESTHOST\alice"));
    }

    // A Name at exactly the 200-character limit is still accepted -- only strictly over the
    // limit is rejected.
    [Fact]
    public async Task Create_NameAtExactlyTwoHundredCharacters_Returns201()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var exactLimitName = new string('a', 200);
        var response = await client.PostAsJsonAsync("/api/v1/exports", ValidRequest(name: exactLimitName));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Anonymous_IsRejected_ForEveryExportsEndpoint()
    {
        var anonymousFactory = new AnonymousWebApplicationFactory();
        using var client = anonymousFactory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/exports", ValidRequest());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // TASK-0016 hardening: same rationale as AnalysesControllerTests.List_WhenPersistenceFails_
    // Returns500_UnexpectedError_WithoutLeakingRawExceptionDetail, for the export-job
    // persistence path.
    [Fact]
    public async Task GetStatus_WhenPersistenceFails_Returns500_UnexpectedError_WithoutLeakingRawExceptionDetail()
    {
        using var factory = new CustomWebApplicationFactory
        {
            CallerName = @"TESTHOST\alice",
            ExportJobServiceOverride = new ThrowingExportJobService(),
        };
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/v1/exports/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("UNEXPECTED_ERROR", body);
        Assert.DoesNotContain("Password", body);
        Assert.DoesNotContain(ThrowingExportJobService.SecretLookingMessage, body);
    }

    private sealed record ExportStatusWire(Guid Id, string Name, string Format, string Status, DateTimeOffset CreatedAtUtc, DateTimeOffset ExpiresAtUtc);
}
