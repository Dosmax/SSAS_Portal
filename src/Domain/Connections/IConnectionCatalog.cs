namespace SsasStudio.Domain.Connections;

/// <summary>
/// Application-authorized list of connection/model entries a caller may open. Phase 0
/// serves this from local configuration (one non-production entry); a later phase backs
/// it with real per-user/group authorization (docs/architecture/SECURITY.md
/// "Application authorization").
/// </summary>
public interface IConnectionCatalog
{
    IReadOnlyList<ConnectionProfile> GetAuthorizedConnections();

    ConnectionProfile? FindById(string connectionId);
}
