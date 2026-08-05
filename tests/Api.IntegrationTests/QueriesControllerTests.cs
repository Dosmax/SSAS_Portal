using System.Net;
using System.Net.Http.Json;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Query;

namespace SsasStudio.Api.IntegrationTests;

public sealed class QueriesControllerTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public QueriesControllerTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static QueryRequest ValidRequest(int stateRevision = 1) => new(
        stateRevision,
        new AnalysisDefinition(
            1,
            FakeConnectionCatalog.Known.Id,
            "ssas-tabular-dax",
            new List<AxisItem> { new("column::Product::Category", "without-details") },
            Array.Empty<AxisItem>(),
            new List<AxisItem> { new("measure::Product::Total Sales", "without-details") },
            Array.Empty<FilterAxisItem>(),
            new TotalsFlags(false, false, false),
            new SuppressionFlags(true, true, false, false)),
        "interactive",
        "en-CA");

    [Fact]
    public async Task RunQuery_ValidAnalysis_Returns200_EchoesStateRevisionAndCorrelationId()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-Id", "test-correlation-1");

        var response = await client.PostAsJsonAsync("/api/v1/queries", ValidRequest(stateRevision: 42));

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<QueryResult>();

        Assert.NotNull(result);
        Assert.Equal(42, result!.StateRevision);
        Assert.Equal("test-correlation-1", result.CorrelationId);
        Assert.Equal(FakeConnectionCatalog.Known.Id, result.ModelId);
        Assert.Single(result.Measures);
        Assert.NotEmpty(result.RowAxis);
    }

    [Fact]
    public async Task RunQuery_UnknownObjectId_Returns400_InvalidAnalysis()
    {
        using var client = _factory.CreateClient();
        var request = ValidRequest() with
        {
            Analysis = ValidRequest().Analysis with
            {
                Rows = new List<AxisItem> { new("column::Product::DoesNotExist", "without-details") }
            }
        };

        var response = await client.PostAsJsonAsync("/api/v1/queries", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
        Assert.Contains("UnknownObject", body);
    }

    [Fact]
    public async Task RunQuery_HiddenColumn_IsNeverAuthorized_Returns400()
    {
        using var client = _factory.CreateClient();
        var request = ValidRequest() with
        {
            Analysis = ValidRequest().Analysis with
            {
                Rows = new List<AxisItem> { new("column::Product::Hidden Column", "without-details") }
            }
        };

        var response = await client.PostAsJsonAsync("/api/v1/queries", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ANALYSIS", body);
    }

    [Fact]
    public async Task RunQuery_NoMeasures_Returns400_InvalidAnalysis()
    {
        using var client = _factory.CreateClient();
        var request = ValidRequest() with
        {
            Analysis = ValidRequest().Analysis with { Measures = Array.Empty<AxisItem>() }
        };

        var response = await client.PostAsJsonAsync("/api/v1/queries", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("NoMeasures", body);
    }

    [Fact]
    public async Task RunQuery_UnauthorizedModelId_Returns403_ModelAccessDenied_NoNameLeak()
    {
        using var client = _factory.CreateClient();
        var request = ValidRequest() with
        {
            Analysis = ValidRequest().Analysis with { ModelId = "not-authorized-model" }
        };

        var response = await client.PostAsJsonAsync("/api/v1/queries", request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("MODEL_ACCESS_DENIED", body);
        Assert.DoesNotContain("not-authorized-model", body);
    }

    [Fact]
    public async Task CancelQuery_AnyCorrelationId_Returns202_EvenWhenNothingIsRunning()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsync("/api/v1/queries/not-a-real-correlation-id/cancel", content: null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task RunQuery_Anonymous_IsRejected()
    {
        var anonymousFactory = new AnonymousWebApplicationFactory();
        using var client = anonymousFactory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/queries", ValidRequest());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // --- TASK-0016 hardening: availability controls ---
    // The tests below use SlowSsasQueryExecutor (blocks a genuinely in-flight request
    // until Release() or cancellation) and ThrowingSsasQueryExecutor (stands in for an
    // already-classified ADOMD failure) instead of the always-instantly-successful
    // FakeSsasQueryExecutor other tests in this file use, so they prove real time-
    // dependent/failure-path behavior -- not just that an endpoint returns a plausible
    // status code for a request that never actually ran long enough to exercise it.

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("Timed out waiting for the expected condition.");
            }

            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task RunQuery_ExceedsConfiguredTimeout_Returns504_QueryTimeout()
    {
        var executor = new SlowSsasQueryExecutor();
        using var factory = new CustomWebApplicationFactory
        {
            SsasQueryExecutorOverride = executor,
            QueryTimeoutSecondsOverride = 1,
        };
        using var client = factory.CreateClient();

        // QueriesController.RunQuery's own CancelAfter(QueryLimits.QueryTimeoutSeconds)
        // must fire against a genuinely never-completing executor call -- proving the
        // production timeout wiring actually works end to end, not just that the code
        // exists.
        var response = await client.PostAsJsonAsync("/api/v1/queries", ValidRequest());

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("QUERY_TIMEOUT", body);
    }

    [Fact]
    public async Task CancelQuery_GenuinelyInFlightQuery_ActuallyCancelsIt_Returns400_QueryCancelled()
    {
        var executor = new SlowSsasQueryExecutor();
        using var factory = new CustomWebApplicationFactory { SsasQueryExecutorOverride = executor };
        using var client = factory.CreateClient();
        var correlationId = "cancel-in-flight-" + Guid.NewGuid().ToString("n");
        client.DefaultRequestHeaders.Add("X-Correlation-Id", correlationId);

        var runTask = client.PostAsJsonAsync("/api/v1/queries", ValidRequest());

        // Only cancel once the fake executor has genuinely started (i.e. a query is really
        // in flight, distinguishing this from CancelQuery_AnyCorrelationId_Returns202_
        // EvenWhenNothingIsRunning above, which proves the opposite case).
        await WaitUntilAsync(() => executor.StartedCount >= 1);

        var cancelResponse = await client.PostAsync($"/api/v1/queries/{correlationId}/cancel", content: null);
        Assert.Equal(HttpStatusCode.Accepted, cancelResponse.StatusCode);

        var runResponse = await runTask;
        Assert.Equal(HttpStatusCode.BadRequest, runResponse.StatusCode);
        var body = await runResponse.Content.ReadAsStringAsync();
        Assert.Contains("QUERY_CANCELLED", body);
    }

    [Fact]
    public async Task CancelQuery_DifferentOwnersCorrelationId_DoesNotCancelIt_OnlyOwnersOwnCancelDoes()
    {
        var executor = new SlowSsasQueryExecutor();
        using var factory = new CustomWebApplicationFactory { SsasQueryExecutorOverride = executor };

        // Two genuinely distinct caller identities against the SAME shared singleton
        // registry (see TestAuthHandler's own doc comment) -- required to prove
        // TryCancel is scoped per-owner, not merely keyed on the (attacker-guessable,
        // non-secret) correlation ID string alone.
        using var aliceClient = factory.CreateClient();
        aliceClient.DefaultRequestHeaders.Add(TestAuthHandler.TestUserHeaderName, @"TESTHOST\alice-cancel-ownership");
        using var bobClient = factory.CreateClient();
        bobClient.DefaultRequestHeaders.Add(TestAuthHandler.TestUserHeaderName, @"TESTHOST\bob-cancel-ownership");

        var correlationId = "cancel-ownership-" + Guid.NewGuid().ToString("n");
        aliceClient.DefaultRequestHeaders.Add("X-Correlation-Id", correlationId);

        var runTask = aliceClient.PostAsJsonAsync("/api/v1/queries", ValidRequest());
        await WaitUntilAsync(() => executor.StartedCount >= 1);

        // Bob learns/guesses Alice's correlation ID (correlation IDs are non-secret per
        // docs/testing/SECURITY_TESTS.md) and tries to cancel it. The response contract
        // must not change (still 202, never reveals whether a matching ID existed), but
        // Alice's genuinely in-flight query must NOT actually be cancelled.
        var bobCancelResponse = await bobClient.PostAsync($"/api/v1/queries/{correlationId}/cancel", content: null);
        Assert.Equal(HttpStatusCode.Accepted, bobCancelResponse.StatusCode);

        // Give a wrongly-scoped cancellation a moment to take effect if the ownership
        // check were broken, then prove Alice's request is still genuinely running.
        await Task.Delay(200);
        Assert.False(runTask.IsCompleted);
        Assert.Equal(1, executor.StartedCount);

        // Alice's own cancel against her own correlation ID must actually cancel it.
        var aliceCancelResponse = await aliceClient.PostAsync($"/api/v1/queries/{correlationId}/cancel", content: null);
        Assert.Equal(HttpStatusCode.Accepted, aliceCancelResponse.StatusCode);

        var runResponse = await runTask;
        Assert.Equal(HttpStatusCode.BadRequest, runResponse.StatusCode);
        var body = await runResponse.Content.ReadAsStringAsync();
        Assert.Contains("QUERY_CANCELLED", body);
    }

    [Fact]
    public async Task RunQuery_ExceedsPerUserConcurrencyLimit_Returns429_ForSameUser_ButDifferentUserIsUnaffected()
    {
        var executor = new SlowSsasQueryExecutor();
        using var factory = new CustomWebApplicationFactory
        {
            SsasQueryExecutorOverride = executor,
            MaxConcurrentInteractiveQueriesPerUserOverride = 1,
        };

        // One shared host (one singleton IQueryConcurrencyLimiter) but two genuinely
        // distinct caller identities via the X-Test-User header override (see
        // TestAuthHandler's own doc comment) -- required to prove the limit is scoped
        // per-owner, not accidentally global across every caller the process serves.
        using var aliceClient = factory.CreateClient();
        aliceClient.DefaultRequestHeaders.Add(TestAuthHandler.TestUserHeaderName, @"TESTHOST\alice-concurrency");
        using var bobClient = factory.CreateClient();
        bobClient.DefaultRequestHeaders.Add(TestAuthHandler.TestUserHeaderName, @"TESTHOST\bob-concurrency");

        var aliceFirstTask = aliceClient.PostAsJsonAsync("/api/v1/queries", ValidRequest());
        await WaitUntilAsync(() => executor.StartedCount >= 1);

        // Alice's own 2nd concurrent interactive query, while her 1st is still in flight,
        // must be rejected BEFORE it ever reaches the (fake) SSAS executor.
        var aliceSecondResponse = await aliceClient.PostAsJsonAsync("/api/v1/queries", ValidRequest());
        Assert.Equal(HttpStatusCode.TooManyRequests, aliceSecondResponse.StatusCode);
        var body = await aliceSecondResponse.Content.ReadAsStringAsync();
        Assert.Contains("QUERY_CONCURRENCY_LIMIT", body);
        Assert.Equal(1, executor.StartedCount);

        // Bob, a different caller identity entirely, must be completely unaffected by
        // Alice already being at her own per-owner cap.
        var bobTask = bobClient.PostAsJsonAsync("/api/v1/queries", ValidRequest());
        await WaitUntilAsync(() => executor.StartedCount >= 2);

        executor.Release();

        var aliceFirstResponse = await aliceFirstTask;
        aliceFirstResponse.EnsureSuccessStatusCode();
        var bobResponse = await bobTask;
        bobResponse.EnsureSuccessStatusCode();

        // The slot must actually be released once the in-flight request completes --
        // otherwise Alice would be permanently locked out after her first query, not just
        // throttled while it is genuinely in flight.
        var aliceThirdResponse = await aliceClient.PostAsJsonAsync("/api/v1/queries", ValidRequest());
        aliceThirdResponse.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task RunQuery_SsasUnavailable_Returns503_SsasUnavailable_WithoutLeakingRawExceptionDetail()
    {
        const string secretLookingDetail = "raw ADOMD detail: Server=sql01.internal;Password=should-never-leak";
        var executor = new ThrowingSsasQueryExecutor(
            new SsasOperationException(SsasErrorCode.ServerUnavailable, "The analysis server is unavailable.", new InvalidOperationException(secretLookingDetail)));
        using var factory = new CustomWebApplicationFactory { SsasQueryExecutorOverride = executor };
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/queries", ValidRequest());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("SSAS_UNAVAILABLE", body);
        Assert.DoesNotContain("Password", body);
        Assert.DoesNotContain(secretLookingDetail, body);
    }
}
