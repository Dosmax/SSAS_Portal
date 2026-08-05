using Microsoft.EntityFrameworkCore;

namespace SsasStudio.Infrastructure.Sql.Persistence;

public sealed class ExportJobDbContext : DbContext
{
    public ExportJobDbContext(DbContextOptions<ExportJobDbContext> options) : base(options)
    {
    }

    public DbSet<ExportJobEntity> ExportJobs => Set<ExportJobEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ExportJobEntity>(entity =>
        {
            entity.ToTable("ExportJobs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OwnerId).IsRequired().HasMaxLength(256);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Format).IsRequired().HasMaxLength(10);
            entity.Property(e => e.ModelId).IsRequired().HasMaxLength(200);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Content).IsRequired();

            // Every list/get/download query filters by OwnerId (IDOR protection,
            // docs/architecture/SECURITY.md) AND by "not yet expired"; index both.
            entity.HasIndex(e => e.OwnerId);
            entity.HasIndex(e => e.ExpiresAtUtc);
        });
    }
}
