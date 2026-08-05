using System.Net;

namespace SsasStudio.Api.IntegrationTests;

public sealed class AnonymousWebApplicationFactory : CustomWebApplicationFactory
{
    public AnonymousWebApplicationFactory()
    {
        Authenticated = false;
    }
}

// Proves the real default authorization policy (not the test auth handler) rejects an
// unauthenticated caller, i.e. [Authorize] + the FallbackPolicy in Program.cs is active
// and endpoints are not reachable anonymously.
public sealed class AnonymousAccessTests : IClassFixture<AnonymousWebApplicationFactory>
{
    private readonly AnonymousWebApplicationFactory _factory;

    public AnonymousAccessTests(AnonymousWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetConnections_Anonymous_IsRejected()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/v1/connections");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
