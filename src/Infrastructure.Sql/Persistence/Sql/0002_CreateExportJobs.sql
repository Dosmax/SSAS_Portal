-- Hand-written, idempotent schema script for a real SQL Server target (TASK-0015). Not an
-- EF Core migration, for the same reason as 0001_CreateSavedAnalyses.sql: the design-time
-- Microsoft.EntityFrameworkCore.Design package's vulnerable transitive
-- System.Security.Cryptography.Xml dependency (confirmed during TASK-0014, unchanged as of
-- TASK-0015) -- see that script's own header comment and
-- docs/tasks/TASK-0014-save-open-rename-duplicate-delete-with-etag.md "Design decisions"
-- for the full rationale.
--
-- Must stay in sync by hand with SsasStudio.Infrastructure.Sql.Persistence.
-- ExportJobEntity / ExportJobDbContext.OnModelCreating.

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'ExportJobs')
BEGIN
    CREATE TABLE dbo.ExportJobs
    (
        Id           UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        OwnerId      NVARCHAR(256)    NOT NULL,
        Name         NVARCHAR(200)    NOT NULL,
        Format       NVARCHAR(10)     NOT NULL,
        ModelId      NVARCHAR(200)    NOT NULL,
        Content      VARBINARY(MAX)   NOT NULL,
        ContentType  NVARCHAR(200)    NOT NULL,
        CreatedAtUtc DATETIMEOFFSET   NOT NULL,
        ExpiresAtUtc DATETIMEOFFSET   NOT NULL
    );

    CREATE INDEX IX_ExportJobs_OwnerId ON dbo.ExportJobs (OwnerId);
    CREATE INDEX IX_ExportJobs_ExpiresAtUtc ON dbo.ExportJobs (ExpiresAtUtc);
END
GO
