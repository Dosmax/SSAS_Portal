namespace SsasStudio.Domain.Connections;

/// <summary>
/// An application-authorized connection/model entry. This is the only source of
/// server/catalog values used to open a connection; no request ever supplies a raw
/// server or catalog string. See docs/architecture/API_CONTRACTS.md "GET /connections".
/// </summary>
public sealed record ConnectionProfile(
    string Id,
    string DisplayName,
    string Server,
    string Catalog,
    string AuthenticationMode);
