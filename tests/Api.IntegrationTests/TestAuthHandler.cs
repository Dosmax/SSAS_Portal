using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace SsasStudio.Api.IntegrationTests;

// Configurable per-factory-instance username (see CustomWebApplicationFactory.CallerName)
// so tests can exercise two distinct caller identities against the same host, e.g. an
// IDOR/ownership cross-user check for AnalysesController (TASK-0014).
public sealed class TestAuthSchemeOptions : AuthenticationSchemeOptions
{
    public string UserName { get; set; } = @"TESTHOST\test-user";
}

// Stands in for Negotiate in tests. It always authenticates as a fixed non-Windows
// ClaimsIdentity, which deliberately means HttpCallerIdentityAccessor falls back to
// EffectiveIdentitySource.ProcessIdentityFallback in these tests -- these tests verify
// API plumbing (routing/authorization/error contract), not the real delegation path.
public sealed class TestAuthHandler : AuthenticationHandler<TestAuthSchemeOptions>
{
    public const string SchemeName = "Test";

    public TestAuthHandler(
        IOptionsMonitor<TestAuthSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    // Optional per-REQUEST identity override, distinct from the per-FACTORY-instance
    // Options.UserName above: some scenarios (e.g. QueriesControllerTests' concurrency-
    // limit isolation test) need two genuinely different caller identities to share the
    // SAME running host/DI container -- so a singleton like IQueryConcurrencyLimiter is
    // actually exercised across both identities within one process, rather than each
    // identity getting its own isolated host (as two separate CustomWebApplicationFactory
    // instances would). Never read outside "Testing" (TestAuthHandler itself is only
    // registered there).
    public const string TestUserHeaderName = "X-Test-User";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var userName = Request.Headers.TryGetValue(TestUserHeaderName, out var headerValue) && !string.IsNullOrEmpty(headerValue)
            ? headerValue.ToString()
            : Options.UserName;
        var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, userName) }, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
