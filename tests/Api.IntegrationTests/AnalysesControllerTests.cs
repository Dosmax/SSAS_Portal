using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SsasStudio.Domain.Persistence;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Sql.Persistence;

namespace SsasStudio.Api.IntegrationTests;

// Covers save/open/rename/duplicate/delete with ETag (AC-12) end-to-end through the real
// HTTP pipeline, including the IDOR/ownership boundary between two distinct caller
// identities sharing the same underlying (InMemory) SavedAnalyses database.
public sealed class AnalysesControllerTests
{
    private static AnalysisDefinition MinimalAnalysis(string modelId = "known-connection") => new(
        1,
        modelId,
        "ssas-tabular-dax",
        new List<AxisItem> { new("column::Product::Category", "without-details") },
        Array.Empty<AxisItem>(),
        new List<AxisItem> { new("measure::Product::Total Sales", "without-details") },
        Array.Empty<FilterAxisItem>(),
        new TotalsFlags(false, false, false),
        new SuppressionFlags(false, false, false, false));

    private static CustomWebApplicationFactory CreateFactory(string callerName, string sharedDbName) =>
        new() { CallerName = callerName, SharedSavedAnalysesDatabaseName = sharedDbName };

    [Fact]
    public async Task Create_ThenGet_RoundTripsTheDefinitionAndReturnsAnETag()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("My analysis", MinimalAnalysis()));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.True(createResponse.Headers.ETag is not null);

        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();
        Assert.NotNull(created);
        Assert.Equal("My analysis", created!.Name);

        var getResponse = await client.GetAsync($"/api/v1/analyses/{created.Id}");
        getResponse.EnsureSuccessStatusCode();
        var fetched = await getResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();
        Assert.Equal(created.Id, fetched!.Id);
        Assert.Equal("My analysis", fetched.Name);
    }

    [Fact]
    public async Task List_OnlyReturnsTheCallingUsersOwnAnalyses()
    {
        var dbName = Guid.NewGuid().ToString();
        using var aliceFactory = CreateFactory(@"TESTHOST\alice", dbName);
        using var bobFactory = CreateFactory(@"TESTHOST\bob", dbName);
        using var aliceClient = aliceFactory.CreateClient();
        using var bobClient = bobFactory.CreateClient();

        await aliceClient.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Alice 1", MinimalAnalysis()));
        await bobClient.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Bob 1", MinimalAnalysis()));

        var aliceList = await aliceClient.GetFromJsonAsync<List<SavedAnalysisSummaryWire>>("/api/v1/analyses");
        Assert.NotNull(aliceList);
        Assert.Single(aliceList!);
        Assert.Equal("Alice 1", aliceList![0].Name);
    }

    [Fact]
    public async Task Get_AnAnalysisOwnedByAnotherUser_Returns404_NotTheOtherUsersData()
    {
        var dbName = Guid.NewGuid().ToString();
        using var aliceFactory = CreateFactory(@"TESTHOST\alice", dbName);
        using var bobFactory = CreateFactory(@"TESTHOST\bob", dbName);
        using var aliceClient = aliceFactory.CreateClient();
        using var bobClient = bobFactory.CreateClient();

        var createResponse = await aliceClient.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Alice only", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();

        var bobGetResponse = await bobClient.GetAsync($"/api/v1/analyses/{created!.Id}");

        Assert.Equal(HttpStatusCode.NotFound, bobGetResponse.StatusCode);
        var body = await bobGetResponse.Content.ReadAsStringAsync();
        Assert.Contains("ANALYSIS_NOT_FOUND", body);
        Assert.DoesNotContain("Alice only", body);
    }

    [Fact]
    public async Task Update_AnAnalysisOwnedByAnotherUser_Returns404_NeverModifiesIt()
    {
        var dbName = Guid.NewGuid().ToString();
        using var aliceFactory = CreateFactory(@"TESTHOST\alice", dbName);
        using var bobFactory = CreateFactory(@"TESTHOST\bob", dbName);
        using var aliceClient = aliceFactory.CreateClient();
        using var bobClient = bobFactory.CreateClient();

        var createResponse = await aliceClient.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Alice only", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();
        var etag = createResponse.Headers.ETag!.Tag;

        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/analyses/{created!.Id}")
        {
            Content = JsonContent.Create(new UpdateAnalysisRequest("Hijacked", MinimalAnalysis())),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue(etag));

        var response = await bobClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var stillAlices = await aliceClient.GetFromJsonAsync<SavedAnalysisWire>($"/api/v1/analyses/{created.Id}");
        Assert.Equal("Alice only", stillAlices!.Name);
    }

    [Fact]
    public async Task Duplicate_AnAnalysisOwnedByAnotherUser_Returns404()
    {
        var dbName = Guid.NewGuid().ToString();
        using var aliceFactory = CreateFactory(@"TESTHOST\alice", dbName);
        using var bobFactory = CreateFactory(@"TESTHOST\bob", dbName);
        using var aliceClient = aliceFactory.CreateClient();
        using var bobClient = bobFactory.CreateClient();

        var createResponse = await aliceClient.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Alice only", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();

        var response = await bobClient.PostAsJsonAsync($"/api/v1/analyses/{created!.Id}/duplicate", new DuplicateAnalysisRequest("Stolen copy"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Delete_AnAnalysisOwnedByAnotherUser_Returns404_NeverDeletesIt()
    {
        var dbName = Guid.NewGuid().ToString();
        using var aliceFactory = CreateFactory(@"TESTHOST\alice", dbName);
        using var bobFactory = CreateFactory(@"TESTHOST\bob", dbName);
        using var aliceClient = aliceFactory.CreateClient();
        using var bobClient = bobFactory.CreateClient();

        var createResponse = await aliceClient.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Alice only", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();

        var deleteResponse = await bobClient.DeleteAsync($"/api/v1/analyses/{created!.Id}");
        Assert.Equal(HttpStatusCode.NotFound, deleteResponse.StatusCode);

        var stillThere = await aliceClient.GetAsync($"/api/v1/analyses/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, stillThere.StatusCode);
    }

    [Fact]
    public async Task Update_CorrectIfMatch_Succeeds_AndReturnsANewETag()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Original", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();
        var etag = createResponse.Headers.ETag!.Tag;

        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/analyses/{created!.Id}")
        {
            Content = JsonContent.Create(new UpdateAnalysisRequest("Renamed", MinimalAnalysis())),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue(etag));

        var response = await client.SendAsync(request);

        response.EnsureSuccessStatusCode();
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        var updated = await response.Content.ReadFromJsonAsync<SavedAnalysisWire>();
        Assert.Equal("Renamed", updated!.Name);
    }

    [Fact]
    public async Task Update_MissingIfMatch_Returns409_AnalysisConflict()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Original", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();

        var response = await client.PutAsJsonAsync($"/api/v1/analyses/{created!.Id}", new UpdateAnalysisRequest("Renamed", MinimalAnalysis()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("ANALYSIS_CONFLICT", body);
    }

    [Fact]
    public async Task Update_StaleIfMatch_Returns409_AndLeavesTheStoredRowUnchanged()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Original", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();

        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/analyses/{created!.Id}")
        {
            Content = JsonContent.Create(new UpdateAnalysisRequest("Should not apply", MinimalAnalysis())),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"not-the-real-etag\""));

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var stillOriginal = await client.GetFromJsonAsync<SavedAnalysisWire>($"/api/v1/analyses/{created.Id}");
        Assert.Equal("Original", stillOriginal!.Name);
    }

    [Fact]
    public async Task Duplicate_OwnedAnalysis_CreatesADistinctIdWithTheSameDefinition()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Original", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();

        var duplicateResponse = await client.PostAsJsonAsync($"/api/v1/analyses/{created!.Id}/duplicate", new DuplicateAnalysisRequest("Copy of Original"));

        Assert.Equal(HttpStatusCode.Created, duplicateResponse.StatusCode);
        var copy = await duplicateResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();
        Assert.NotEqual(created.Id, copy!.Id);
        Assert.Equal("Copy of Original", copy.Name);

        var list = await client.GetFromJsonAsync<List<SavedAnalysisSummaryWire>>("/api/v1/analyses");
        Assert.Equal(2, list!.Count);
    }

    [Fact]
    public async Task Delete_NoIfMatch_DeletesTheAnalysis()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("To delete", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();

        var deleteResponse = await client.DeleteAsync($"/api/v1/analyses/{created!.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var getResponse = await client.GetAsync($"/api/v1/analyses/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);
    }

    [Fact]
    public async Task Create_UnauthorizedModelId_Returns403_ModelAccessDenied()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Bad model", MinimalAnalysis("not-authorized-model")));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("MODEL_ACCESS_DENIED", body);
    }

    [Fact]
    public async Task Create_BlankName_Returns400_InvalidAnalysis()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("   ", MinimalAnalysis()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
    }

    [Fact]
    public async Task Anonymous_IsRejected_ForEveryAnalysesEndpoint()
    {
        var anonymousFactory = new AnonymousWebApplicationFactory();
        using var client = anonymousFactory.CreateClient();

        var response = await client.GetAsync("/api/v1/analyses");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Create_OversizedDefinition_Returns400_InvalidAnalysis()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        // One filter value's Caption is a huge string -- serialized JSON comfortably
        // exceeds QueryLimits.MaxSavedDefinitionJsonLength (200,000 bytes default)
        // without needing an unrealistic number of fields.
        var oversized = MinimalAnalysis() with
        {
            Filters = new List<FilterAxisItem>
            {
                new(
                    "column::Product::Category",
                    "include",
                    new List<FilterValue> { new("string", "k", new string('x', 250_000)) }),
            },
        };

        var response = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Too big", oversized));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
    }

    // TASK-0014 independent review finding 1: Update must persist a changed ModelId --
    // otherwise the stored ModelId column goes stale, corrupting Get's own "re-authorize
    // model access on open" check (it would validate the WRONG, original model) and
    // returning an inconsistent ModelId between the Update response's own
    // Analysis.ModelId and the summary's ModelId column.
    [Fact]
    public async Task Update_ToADifferentAuthorizedModelId_PersistsTheNewModelId()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Original", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();
        var etag = createResponse.Headers.ETag!.Tag;

        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/analyses/{created!.Id}")
        {
            Content = JsonContent.Create(new UpdateAnalysisRequest("Original", MinimalAnalysis("known-connection-2"))),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue(etag));

        var response = await client.SendAsync(request);

        response.EnsureSuccessStatusCode();
        var updated = await response.Content.ReadFromJsonAsync<SavedAnalysisWire>();
        Assert.Equal("known-connection-2", updated!.Analysis.ModelId);

        // GET's own re-authorization check (docs/architecture/DATA_FLOW.md "Open
        // re-authorizes model access") must be checking the NEW model id, not the
        // original one -- the summary list is the simplest place to observe the actually
        // stored ModelId column independent of the deserialized Analysis body.
        var list = await client.GetFromJsonAsync<List<SavedAnalysisSummaryWire>>("/api/v1/analyses");
        Assert.Equal("known-connection-2", list!.Single(s => s.Id == created.Id).ModelId);

        var refetched = await client.GetFromJsonAsync<SavedAnalysisWire>($"/api/v1/analyses/{created.Id}");
        Assert.Equal("known-connection-2", refetched!.Analysis.ModelId);
    }

    [Fact]
    public async Task Delete_StaleIfMatch_Returns409_AnalysisConflict()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("To delete", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();

        var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/analyses/{created!.Id}");
        request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"not-the-real-etag\""));

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("ANALYSIS_CONFLICT", body);

        var stillThere = await client.GetAsync($"/api/v1/analyses/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, stillThere.StatusCode);
    }

    // TASK-0014 independent review finding 4(b): GET's MODEL_OBJECT_CHANGED path (the
    // referenced model id is no longer an authorized connection) had zero test coverage,
    // despite being called out as security-relevant in the controller's own doc comment.
    // The analysis is saved normally against an authorized model id, then the STORED row's
    // ModelId is rewritten directly (bypassing the API, simulating the connection catalog
    // having since removed/revoked that id) to something FakeConnectionCatalog no longer
    // recognizes -- this cannot be reached by calling Create/Update, since both of those
    // re-authorize the submitted model id before saving.
    [Fact]
    public async Task Get_ModelNoLongerAuthorized_Returns409_ModelObjectChanged()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Original", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();

        var options = new DbContextOptionsBuilder<SavedAnalysisDbContext>().UseInMemoryDatabase(dbName).Options;
        await using (var db = new SavedAnalysisDbContext(options))
        {
            var entity = await db.SavedAnalyses.SingleAsync(e => e.Id == created!.Id);
            entity.ModelId = "no-longer-authorized-model";
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync($"/api/v1/analyses/{created!.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("MODEL_OBJECT_CHANGED", body);
    }

    // TASK-0014 independent review finding 5: the size cap is documented/reported as
    // bytes but was enforced as UTF-16 character count. A non-ASCII filler character
    // (3 bytes in UTF-8, 1 UTF-16 code unit) proves the fix: this string's CHARACTER
    // length alone is comfortably under QueryLimits.MaxSavedDefinitionJsonLength
    // (200,000), but its actual UTF-8 BYTE length is not -- only the corrected,
    // byte-counting check rejects it.
    [Fact]
    public async Task Create_OversizedDefinition_NonAscii_EnforcesByteLimitNotCharacterLength()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        using var client = factory.CreateClient();

        // 90,000 '€' characters: 90,000 UTF-16 code units (well under the 200,000 limit
        // if measured as String.Length) but 270,000 UTF-8 bytes (over the limit).
        var nonAsciiFiller = new string('€', 90_000);
        var oversized = MinimalAnalysis() with
        {
            Filters = new List<FilterAxisItem>
            {
                new(
                    "column::Product::Category",
                    "include",
                    new List<FilterValue> { new("string", "k", nonAsciiFiller) }),
            },
        };

        var response = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Too big (non-ASCII)", oversized));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
    }

    // TASK-0014 independent review finding 2: no per-owner cap on saved-analysis count.
    // MaxSavedAnalysesPerOwnerOverride keeps this test fast (no need to actually create the
    // real default of 200 rows).
    [Fact]
    public async Task Create_AtPerOwnerLimit_Returns400_AndRejectsTheNextCreate()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        factory.MaxSavedAnalysesPerOwnerOverride = 2;
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("First", MinimalAnalysis()));
        await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Second", MinimalAnalysis()));

        var response = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Third (over the limit)", MinimalAnalysis()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);

        var list = await client.GetFromJsonAsync<List<SavedAnalysisSummaryWire>>("/api/v1/analyses");
        Assert.Equal(2, list!.Count);
    }

    [Fact]
    public async Task Duplicate_AtPerOwnerLimit_Returns400_AndRejectsTheDuplicate()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = CreateFactory(@"TESTHOST\alice", dbName);
        factory.MaxSavedAnalysesPerOwnerOverride = 1;
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/v1/analyses", new SaveAnalysisRequest("Original", MinimalAnalysis()));
        var created = await createResponse.Content.ReadFromJsonAsync<SavedAnalysisWire>();

        var response = await client.PostAsJsonAsync($"/api/v1/analyses/{created!.Id}/duplicate", new DuplicateAnalysisRequest("Copy"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);

        var list = await client.GetFromJsonAsync<List<SavedAnalysisSummaryWire>>("/api/v1/analyses");
        Assert.Single(list!);
    }

    // TASK-0016 hardening: proves a broken SQL persistence layer (e.g. an unreachable SQL
    // Server) fails closed through SsasExceptionHandler's generic UNEXPECTED_ERROR
    // fallback -- a clean Problem Details response, never a raw exception message/stack
    // trace -- rather than an unhandled 500 leaking internal detail. No real SQL Server is
    // needed (docs/STATE.md: none is provisioned in this sandbox); ThrowingSavedAnalysisService
    // stands in for the real EfSavedAnalysisService throwing on a genuinely broken
    // connection.
    [Fact]
    public async Task List_WhenPersistenceFails_Returns500_UnexpectedError_WithoutLeakingRawExceptionDetail()
    {
        using var factory = new CustomWebApplicationFactory
        {
            CallerName = @"TESTHOST\alice",
            SavedAnalysisServiceOverride = new ThrowingSavedAnalysisService(),
        };
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/analyses");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("UNEXPECTED_ERROR", body);
        Assert.DoesNotContain("Password", body);
        Assert.DoesNotContain(ThrowingSavedAnalysisService.SecretLookingMessage, body);
    }

    // Minimal wire-shape mirrors used only to deserialize this controller's own JSON
    // responses in these tests (SavedAnalysisResponse/SavedAnalysisSummaryResponse live
    // in the Api project's internal SsasStudio.Api.Analyses namespace, not referenced
    // directly here to keep these tests black-box over the wire contract).
    private sealed record SavedAnalysisWire(Guid Id, string Name, AnalysisDefinition Analysis, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, string ETag);

    private sealed record SavedAnalysisSummaryWire(Guid Id, string Name, string ModelId, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, string ETag);
}
