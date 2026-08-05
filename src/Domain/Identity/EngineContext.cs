namespace SsasStudio.Domain.Identity;

/// <summary>
/// Carries the connection target and effective identity for a single SSAS operation.
/// Every metadata and data call must be built from the same <see cref="EffectiveIdentity"/>
/// for a given request (see docs/architecture/SECURITY.md, "Primary rule").
/// </summary>
public sealed record EngineContext(
    string ConnectionId,
    string Server,
    string Catalog,
    EffectiveIdentity Identity,
    string CorrelationId);
