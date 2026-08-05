using System.Net;
using System.Net.Http.Headers;

namespace SsasStudio.Api.IntegrationTests;

// TASK-0016 hardening: CorrelationIdMiddleware must not echo back (or let flow into the
// ~10 ILogger structured log calls across the SSAS infrastructure layer) an arbitrary
// client-supplied X-Correlation-Id value. These tests prove a malformed/oversized value
// is rejected and replaced with a fresh server-generated one, rather than accepted
// verbatim -- using GET /api/v1/connections as a plain, cheap authenticated endpoint;
// the behavior under test lives entirely in the middleware, not the controller.
public sealed class CorrelationIdMiddlewareTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public CorrelationIdMiddlewareTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ValidCorrelationId_IsEchoedBackVerbatim()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-Id", "valid-correlation-id-123");

        var response = await client.GetAsync("/api/v1/connections");

        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.TryGetValues("X-Correlation-Id", out var values));
        Assert.Equal("valid-correlation-id-123", Assert.Single(values!));
    }

    [Fact]
    public async Task OversizedCorrelationId_IsIgnored_ServerGeneratesFreshOne()
    {
        using var client = _factory.CreateClient();
        var oversized = new string('a', 500);
        client.DefaultRequestHeaders.Add("X-Correlation-Id", oversized);

        var response = await client.GetAsync("/api/v1/connections");

        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.TryGetValues("X-Correlation-Id", out var values));
        var echoed = Assert.Single(values!);
        Assert.NotEqual(oversized, echoed);
        Assert.True(echoed.Length <= 64);
    }

    [Fact]
    public async Task CrlfContainingCorrelationId_IsRejected_ServerGeneratesFreshOne()
    {
        using var client = _factory.CreateClient();

        // HttpClient/HttpHeaders normally reject a CR/LF-containing header value outright
        // (client-side format validation), so use TryAddWithoutValidation to simulate a
        // raw/malicious client that isn't constrained by a well-behaved HTTP stack -- the
        // same threat model as any other untrusted request header.
        var maliciousValue = "abc\r\nX-Injected-Header: evil";
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/connections");
        request.Headers.TryAddWithoutValidation("X-Correlation-Id", maliciousValue);

        var response = await client.SendAsync(request);

        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.TryGetValues("X-Correlation-Id", out var values));
        var echoed = Assert.Single(values!);
        Assert.DoesNotContain('\r', echoed);
        Assert.DoesNotContain('\n', echoed);
        Assert.NotEqual(maliciousValue, echoed);
    }
}
