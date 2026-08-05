using Microsoft.EntityFrameworkCore;

namespace SsasStudio.Infrastructure.Sql.Persistence;

// Not sealed: tests/Sql.IntegrationTests/EfSavedAnalysisServiceConcurrencyExceptionTests.cs
// deterministically drives EfSavedAnalysisService's DbUpdateConcurrencyException catch
// blocks (TASK-0014 independent review finding 3) via a test-only subclass that overrides
// SaveChangesAsync to inject a genuinely concurrent row deletion between fetch and save --
// the one InMemory-provider-reachable trigger for that exception (see that test file's own
// doc comment for why: the EF Core Sqlite provider was evaluated and rejected as a
// known-vulnerable transitive dependency, and a real multi-threaded race against a single
// DbContext instance was evaluated and rejected as unsafe -- DbContext is not thread-safe).
// No other production behavior changes: nothing else subclasses this type.
public class SavedAnalysisDbContext : DbContext
{
    public SavedAnalysisDbContext(DbContextOptions<SavedAnalysisDbContext> options) : base(options)
    {
    }

    public DbSet<SavedAnalysisEntity> SavedAnalyses => Set<SavedAnalysisEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SavedAnalysisEntity>(entity =>
        {
            entity.ToTable("SavedAnalyses");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OwnerId).IsRequired().HasMaxLength(256);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
            entity.Property(e => e.ModelId).IsRequired().HasMaxLength(200);
            entity.Property(e => e.DefinitionJson).IsRequired();

            // Backs the API's ETag/If-Match optimistic concurrency (AC-12). On a real
            // relational provider (SqlServer, production), EF Core includes this column's
            // original value in every UPDATE/DELETE WHERE clause and throws
            // DbUpdateConcurrencyException on a 0-row match -- additional, provider-native
            // protection against the narrow read-then-write race window within one
            // request. VERIFIED FINDING (see tests/Sql.IntegrationTests/
            // SavedAnalysisDbContextConcurrencyTests.cs): the InMemory provider this
            // repository's automated tests actually run against does NOT enforce this --
            // SaveChangesAsync succeeds for a stale writer instead of throwing. Because of
            // that, EfSavedAnalysisService's own explicit If-Match string comparison
            // (done before any mutation) is the PRIMARY, load-bearing correctness
            // mechanism proven by this test suite, not a redundant belt-and-braces layer
            // on top of a native check that is not actually exercised here.
            entity.Property(e => e.ConcurrencyToken).IsConcurrencyToken();

            // Every list/get/update/duplicate/delete query filters by OwnerId (IDOR
            // protection, docs/architecture/SECURITY.md); index it and the common
            // (OwnerId, Id) combination.
            entity.HasIndex(e => e.OwnerId);
        });
    }
}
