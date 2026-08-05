using Microsoft.Extensions.Options;
using SsasStudio.Domain.Connections;
using SsasStudio.Infrastructure.Ssas.Configuration;

namespace SsasStudio.Infrastructure.Ssas.Connections;

// Phase 0 catalog: the authorized connection list comes only from local, non-secret
// configuration (appsettings). It intentionally has no per-user/group filtering yet;
// that is tracked as a follow-up, not simulated here.
public sealed class ConfigurationConnectionCatalog : IConnectionCatalog
{
    private readonly List<ConnectionProfile> _profiles;

    public ConfigurationConnectionCatalog(IOptions<SsasConnectionOptions> options)
    {
        _profiles = options.Value.Connections
            .Select(entry => new ConnectionProfile(entry.Id, entry.DisplayName, entry.Server, entry.Catalog, entry.AuthenticationMode))
            .ToList();
    }

    public IReadOnlyList<ConnectionProfile> GetAuthorizedConnections() => _profiles;

    public ConnectionProfile? FindById(string connectionId) =>
        _profiles.FirstOrDefault(p => string.Equals(p.Id, connectionId, StringComparison.OrdinalIgnoreCase));
}
