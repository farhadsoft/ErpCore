using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Metadata.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Metadata.Infrastructure;

/// <summary>
/// Owns the PostgreSQL schema <c>metadata</c>: the versioned overlay of every entity per company. A version row is append-only
/// (<c>entity_overlays</c>); the head row per entity (<c>entity_overlay_heads</c>) only moves its active version.
/// </summary>
internal sealed class MetadataDbContext(DbContextOptions<MetadataDbContext> options) : ModuleDbContext(options, "metadata")
{
    public DbSet<EntityOverlayVersion> OverlayVersions => Set<EntityOverlayVersion>();

    public DbSet<EntityOverlayHead> OverlayHeads => Set<EntityOverlayHead>();

    public DbSet<Record> Records => Set<Record>();

    public DbSet<RememberedImportChoice> ImportChoices => Set<RememberedImportChoice>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EntityOverlayVersion>(entity =>
        {
            entity.ToTable("entity_overlays");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Entity).HasMaxLength(64);
            entity.Property(e => e.Document).HasColumnType("jsonb");
            entity.Property(e => e.Kind).HasMaxLength(16);
            // A version number is written once per tenant and entity: the index is what refuses a second writer of the same number.
            entity.HasIndex(e => new { e.TenantId, e.Entity, e.Version }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.Entity, e.CreatedAt });
        });

        modelBuilder.Entity<EntityOverlayHead>(entity =>
        {
            entity.ToTable("entity_overlay_heads");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Entity).HasMaxLength(64);
            // One head per entity and tenant: a concurrent first write loses here instead of forking the history.
            entity.HasIndex(e => new { e.TenantId, e.Entity }).IsUnique();
        });

        modelBuilder.Entity<Record>(entity =>
        {
            entity.ToTable("records");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Entity).HasMaxLength(64);
            entity.Property(e => e.Data).HasColumnType("jsonb");
            // The optimistic concurrency token: a stale editor's update matches no row and is reported, not silently applied.
            entity.Property(e => e.Version).IsConcurrencyToken();
            // Set by the service from the definition, never stored; the audit asks for it through IJsonPersonalData.
            entity.Ignore(e => e.PersonalFieldNames);
            entity.HasIndex(e => new { e.TenantId, e.Entity, e.Id });
        });

        modelBuilder.Entity<RememberedImportChoice>(entity =>
        {
            entity.ToTable("import_choices");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Kind).HasMaxLength(32);
            entity.Property(e => e.Field).HasMaxLength(100);
            entity.Property(e => e.Text).HasMaxLength(200);
            entity.Property(e => e.Value).HasMaxLength(100);
            // One choice per text: a later one takes the place of the one before it.
            entity.HasIndex(e => new { e.TenantId, e.Kind, e.Field, e.Text }).IsUnique();
        });
    }
}
