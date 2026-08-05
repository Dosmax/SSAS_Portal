-- Hand-written, idempotent schema script for a real SQL Server target
-- (docs/project/TECH_STACK.md "Persistence | SQL Server").
--
-- Not an EF Core migration: Microsoft.EntityFrameworkCore.Design 10.0.0 (needed only to
-- author `dotnet ef migrations add ...`) currently pulls a transitive
-- System.Security.Cryptography.Xml 9.0.0 with several published High-severity advisories
-- (confirmed via `dotnet list package --vulnerable --include-transitive` during
-- TASK-0014; the runtime SqlServer/InMemory providers this app actually ships/tests with
-- have zero vulnerable transitive packages). A DBA/ops owner should run this script
-- against the target database until that upstream vulnerability is resolved or a
-- properly reviewed migration-authoring path is established -- see
-- docs/tasks/TASK-0014-save-open-rename-duplicate-delete-with-etag.md "Design decisions".
--
-- Must stay in sync by hand with SsasStudio.Infrastructure.Sql.Persistence.
-- SavedAnalysisEntity / SavedAnalysisDbContext.OnModelCreating.

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'SavedAnalyses')
BEGIN
    CREATE TABLE dbo.SavedAnalyses
    (
        Id               UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        OwnerId          NVARCHAR(256)    NOT NULL,
        Name             NVARCHAR(200)    NOT NULL,
        ModelId          NVARCHAR(200)    NOT NULL,
        SchemaVersion    INT              NOT NULL,
        DefinitionJson   NVARCHAR(MAX)    NOT NULL,
        CreatedAtUtc     DATETIMEOFFSET   NOT NULL,
        UpdatedAtUtc     DATETIMEOFFSET   NOT NULL,
        ConcurrencyToken UNIQUEIDENTIFIER NOT NULL
    );

    CREATE INDEX IX_SavedAnalyses_OwnerId ON dbo.SavedAnalyses (OwnerId);
END
GO
