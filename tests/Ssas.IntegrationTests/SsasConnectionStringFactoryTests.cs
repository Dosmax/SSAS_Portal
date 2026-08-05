using SsasStudio.Infrastructure.Ssas.Connections;

namespace SsasStudio.Ssas.IntegrationTests;

public sealed class SsasConnectionStringFactoryTests
{
    [Fact]
    public void Build_UsesIntegratedSecurity_AndNeverEmitsCredentials()
    {
        var connectionString = SsasConnectionStringFactory.Build("localhost", "Adventure Works Internet Sales", 60);

        Assert.Contains("Integrated Security=SSPI", connectionString);
        Assert.DoesNotContain("User ID", connectionString, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Password", connectionString, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Application Name=SsasStudio.Api", connectionString);
    }

    [Theory]
    [InlineData("", "catalog")]
    [InlineData("server", "")]
    public void Build_RejectsMissingServerOrCatalog(string server, string catalog)
    {
        Assert.Throws<ArgumentException>(() => SsasConnectionStringFactory.Build(server, catalog, 60));
    }
}
