using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Numbering.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Numbering.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>numbering</c>.</summary>
internal sealed class NumberingDbContext(DbContextOptions<NumberingDbContext> options) : ModuleDbContext(options, "numbering")
{
    public DbSet<NumberSeries> NumberSeries => Set<NumberSeries>();

    public DbSet<SeriesFormat> SeriesFormats => Set<SeriesFormat>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NumberSeries>(entity =>
        {
            entity.ToTable("number_series", table => table.HasCheckConstraint(
                "ck_number_series_year",
                "year = 0 OR year BETWEEN 2000 AND 9999"));
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Code).HasMaxLength(32);
            entity.Property(e => e.Prefix).HasMaxLength(16);
            entity.HasIndex(e => new { e.TenantId, e.Code, e.Year }).IsUnique();
        });

        modelBuilder.Entity<SeriesFormat>(entity =>
        {
            entity.ToTable("series_formats", table =>
            {
                table.HasCheckConstraint("ck_series_formats_prefix", "char_length(prefix) <= 16");
                table.HasCheckConstraint("ck_series_formats_digits", "digits BETWEEN 1 AND 9");
                table.HasCheckConstraint("ck_series_formats_year_part", "year_part IN (0, 1)");
                table.HasCheckConstraint("ck_series_formats_start_value", "start_value BETWEEN 1 AND 999999999");
            });
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Code).HasMaxLength(32);
            entity.Property(e => e.Prefix).HasMaxLength(CodeFormatRules.MaxPrefixLength);
            entity.Property(e => e.Digits).HasConversion<short>();
            entity.Property(e => e.YearPart).HasConversion<short>();
            entity.Property(e => e.Version).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.Code }).IsUnique();
        });
    }
}
