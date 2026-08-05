using Microsoft.Extensions.Logging.Abstractions;
using SsasStudio.Infrastructure.Ssas.Diagnostics;

namespace SsasStudio.Ssas.IntegrationTests;

// Requires a reachable local SSAS instance hosting "Adventure Works Internet Sales".
// Proves the fixed, whitelisted reference DAX statement executes end-to-end. No part of
// this test (or the production code path it exercises) accepts DAX text from a caller.
[Trait("Category", "RequiresSsas")]
public sealed class AdomdReferenceQueryProofTests
{
    [Fact]
    public async Task ExecuteReferenceQueryAsync_ReturnsRowsForKnownConnection()
    {
        var service = new AdomdReferenceQueryService(
            new FakeCallerIdentityAccessor(),
            NullLogger<AdomdReferenceQueryService>.Instance);

        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        var result = await service.ExecuteReferenceQueryAsync(context, CancellationToken.None);

        Assert.NotEmpty(result.ColumnNames);
        Assert.NotEmpty(result.Rows);
        Assert.All(result.Rows, row => Assert.Equal(result.ColumnNames.Count, row.Count));
    }

    [Fact]
    public async Task ExecuteReferenceQueryAsync_UnknownConnectionId_NeverRunsArbitraryDax()
    {
        var service = new AdomdReferenceQueryService(
            new FakeCallerIdentityAccessor(),
            NullLogger<AdomdReferenceQueryService>.Instance);

        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n")) with { ConnectionId = "not-a-real-connection" };

        var exception = await Assert.ThrowsAsync<SsasStudio.Domain.Diagnostics.SsasOperationException>(
            () => service.ExecuteReferenceQueryAsync(context, CancellationToken.None));

        Assert.Equal(SsasStudio.Domain.Diagnostics.SsasErrorCode.QuerySyntax, exception.ErrorCode);
    }
}
