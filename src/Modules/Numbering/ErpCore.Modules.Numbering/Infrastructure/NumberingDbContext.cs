using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Numbering.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Numbering.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>numbering</c>.</summary>
internal sealed class NumberingDbContext(DbContextOptions<NumberingDbContext> options) : ModuleDbContext(options, "numbering")
{
    public DbSet<NumberSeries> NumberSeries => Set<NumberSeries>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NumberSeries>(entity =>
        {
            entity.ToTable("number_series");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Code).HasMaxLength(32);
            entity.Property(e => e.Prefix).HasMaxLength(16);
            entity.HasIndex(e => new { e.TenantId, e.Code, e.Year }).IsUnique();
        });
    }
}
