using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Audit.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Audit.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>audit</c>: the per-company trail and the trail of global rows, both append-only.</summary>
internal sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : ModuleDbContext(options, "audit")
{
    public DbSet<AuditEntry> Entries => Set<AuditEntry>();

    public DbSet<GlobalAuditEntry> GlobalEntries => Set<GlobalAuditEntry>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditEntry>(entity =>
        {
            entity.ToTable("entries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EntityType).HasMaxLength(200);
            entity.Property(e => e.EntityId).HasMaxLength(400);
            entity.Property(e => e.Action).HasMaxLength(16);
            entity.Property(e => e.Changes).HasColumnType("jsonb");
            entity.Property(e => e.CorrelationId).HasMaxLength(64);
            entity.HasIndex(e => new { e.TenantId, e.EntityType, e.EntityId });
            entity.HasIndex(e => new { e.TenantId, e.OccurredAt });

            // Retention purges by time across every company (audit.purge_before); PostgreSQL 17 has no skip scan over the index above.
            entity.HasIndex(e => e.OccurredAt);
        });

        modelBuilder.Entity<GlobalAuditEntry>(entity =>
        {
            entity.ToTable("global_entries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EntityType).HasMaxLength(200);
            entity.Property(e => e.EntityId).HasMaxLength(400);
            entity.Property(e => e.Action).HasMaxLength(16);
            entity.Property(e => e.Changes).HasColumnType("jsonb");
            entity.Property(e => e.CorrelationId).HasMaxLength(64);
            entity.HasIndex(e => new { e.EntityType, e.EntityId });
            entity.HasIndex(e => e.OccurredAt);
        });
    }
}
