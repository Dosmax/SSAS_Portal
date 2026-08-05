namespace SsasStudio.Infrastructure.Sql.Persistence;

/// <summary>Configuration bound from appsettings section "SqlPersistence"
/// (docs/project/TECH_STACK.md "Persistence | SQL Server"). Never logged: a connection
/// string is a secret per docs/architecture/SECURITY.md "Secrets and telemetry".</summary>
public sealed class SqlPersistenceOptions
{
    public const string SectionName = "SqlPersistence";

    public string ConnectionString { get; set; } = string.Empty;
}
