using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace SsasStudio.Api.IntegrationTests;

// Always reports "no result", so downstream [Authorize] + the FallbackPolicy in
// Program.cs must challenge (401). Used by AnonymousWebApplicationFactory to prove the
// authorization configuration itself rejects an unauthenticated caller, without
// depending on a real Negotiate handshake (which TestServer cannot perform; see
// Program.cs remarks next to the "Testing" environment check).
public sealed class TestUnauthenticatedHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public TestUnauthenticatedHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        return Task.FromResult(AuthenticateResult.NoResult());
    }
}
