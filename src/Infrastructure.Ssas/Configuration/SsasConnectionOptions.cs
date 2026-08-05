namespace SsasStudio.Infrastructure.Ssas.Configuration;

/// <summary>
/// One non-secret connection profile entry, bound from configuration
/// (appsettings / appsettings.Example.json, section "Ssas:Connections").
/// Windows Integrated Authentication only: there is intentionally no username/password
/// field. Do not add secret material here; see docs/architecture/SECURITY.md "Secrets
/// and telemetry".
/// </summary>
public sealed class SsasConnectionOptions
{
    public const string SectionName = "Ssas";

    public List<SsasConnectionEntry> Connections { get; set; } = new();
}

public sealed class SsasConnectionEntry
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Server { get; set; } = string.Empty;
    public string Catalog { get; set; } = string.Empty;

    /// <summary>Informational only; the connection string is always built for Windows
    /// Integrated Authentication regardless of this value in Phase 0.</summary>
    public string AuthenticationMode { get; set; } = "WindowsIntegrated";

    /// <summary>Command/connection timeout in seconds, enforced on every ADOMD call.</summary>
    public int TimeoutSeconds { get; set; } = 60;
}
