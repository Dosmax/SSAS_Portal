namespace SsasStudio.Infrastructure.Ssas.Connections;

/// <summary>
/// Builds the ADOMD.NET connection string from server-controlled configuration values
/// only (server, catalog, timeout). Windows Integrated Authentication (SSPI); there is no
/// code path that accepts a username/password from configuration or from a request.
/// </summary>
public static class SsasConnectionStringFactory
{
    public const string ApplicationName = "SsasStudio.Api";

    public static string Build(string server, string catalog, int timeoutSeconds)
    {
        if (string.IsNullOrWhiteSpace(server))
        {
            throw new ArgumentException("Server must be configured.", nameof(server));
        }

        if (string.IsNullOrWhiteSpace(catalog))
        {
            throw new ArgumentException("Catalog must be configured.", nameof(catalog));
        }

        return
            $"Data Source={server};" +
            $"Initial Catalog={catalog};" +
            "Integrated Security=SSPI;" +
            $"Application Name={ApplicationName};" +
            $"Connect Timeout={Math.Max(1, timeoutSeconds)};" +
            "Persist Security Info=False;";
    }
}
