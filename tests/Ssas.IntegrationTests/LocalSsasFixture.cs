using SsasStudio.Domain.Identity;

namespace SsasStudio.Ssas.IntegrationTests;

// Non-secret local test target: matches src/Api/appsettings.Development.json exactly.
// This is the same "localhost / Adventure Works Internet Sales" catalog referenced in
// TASK-0001. These tests only prove single-identity (process identity) connectivity;
// they are not a substitute for the two-identity RLS/OLS proof.
internal static class LocalSsasFixture
{
    public const string ConnectionId = "adventure-works-internet-sales";
    public const string Server = "localhost";
    public const string Catalog = "Adventure Works Internet Sales";

    public static EngineContext BuildContext(string correlationId) =>
        new(
            ConnectionId,
            Server,
            Catalog,
            new FakeCallerIdentityAccessor().Resolve(),
            correlationId);
}
