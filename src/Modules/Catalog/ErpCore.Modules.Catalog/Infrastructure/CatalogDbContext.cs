using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>catalog</c>.</summary>
internal sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : ModuleDbContext(options, "catalog")
{
    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductBarcode> Barcodes => Set<ProductBarcode>();

    public DbSet<PriceList> PriceLists => Set<PriceList>();

    public DbSet<PriceListItem> PriceListItems => Set<PriceListItem>();

    public DbSet<VatRateSetting> VatRateSettings => Set<VatRateSetting>();

    public DbSet<ProductGroup> ProductGroups => Set<ProductGroup>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>(product =>
        {
            product.ToTable("products");
            product.HasKey(entity => entity.Id);
            product.Property(entity => entity.Code).HasMaxLength(64).IsRequired();
            product.Property(entity => entity.Name).HasMaxLength(200).IsRequired();
            product.Property(entity => entity.Kind).HasConversion(
                kind => kind == ProductKind.Service ? "service" : "goods",
                text => text == "service" ? ProductKind.Service : ProductKind.Goods).HasMaxLength(16);
            product.Property(entity => entity.UnitCode).HasMaxLength(8).IsRequired();
            product.Property(entity => entity.VatRateCode).HasMaxLength(8).IsRequired();
            product.Property(entity => entity.Version).IsConcurrencyToken();
            product.Property(entity => entity.Article).HasMaxLength(64);
            product.HasIndex(entity => new { entity.TenantId, entity.Code })
                .IsUnique()
                .HasDatabaseName("ux_products_tenant_code");
            // A product may only point at a group of its own company, never at another product; deleting a group that still holds
            // one is refused. The key carries tenant_id because a foreign key check ignores row-level security.
            product.HasOne<ProductGroup>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.GroupId })
                .HasPrincipalKey(entity => new { entity.TenantId, entity.Id })
                .HasConstraintName(ProductGroupKeys.ProductGroupForeignKey)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // The product tree: its own table, so a group is never a product a document can carry.
        modelBuilder.Entity<ProductGroup>(group =>
        {
            group.ToTable("product_groups", table => table.HasCheckConstraint(
                "ck_product_groups_not_own_parent",
                "parent_id IS NULL OR parent_id <> id"));
            group.HasKey(entity => entity.Id);
            group.Property(entity => entity.Name).HasMaxLength(ProductGroup.NameMaxLength).IsRequired();
            group.Property(entity => entity.Version).IsConcurrencyToken();
            // (tenant_id, id) is the target of both tree keys, so a parent and a product's group are always of the same company.
            group.HasAlternateKey(entity => new { entity.TenantId, entity.Id }).HasName("ak_product_groups_tenant_id_id");
            group.HasOne<ProductGroup>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.ParentId })
                .HasPrincipalKey(entity => new { entity.TenantId, entity.Id })
                .HasConstraintName(ProductGroupKeys.ParentForeignKey)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductBarcode>(barcode =>
        {
            barcode.ToTable("product_barcodes");
            barcode.HasKey(entity => entity.Id);
            barcode.Property(entity => entity.Code).HasMaxLength(64).IsRequired();
            barcode.Property(entity => entity.Kind).HasMaxLength(16).IsRequired();
            barcode.HasOne<Product>().WithMany().HasForeignKey(entity => entity.ProductId);
            // A scan must find one product: the same code cannot belong to two.
            barcode.HasIndex(entity => new { entity.TenantId, entity.Code })
                .IsUnique()
                .HasDatabaseName("ux_product_barcodes_tenant_code");
        });

        modelBuilder.Entity<PriceList>(list =>
        {
            list.ToTable("price_lists", table =>
            {
                table.HasCheckConstraint("ck_price_lists_standard_kind", "standard_kind IN ('cost', 'sale', 'wholesale')");
                table.HasCheckConstraint("ck_price_lists_cost_not_default", "NOT (is_default AND standard_kind IS NOT DISTINCT FROM 'cost')");
            });
            list.HasKey(entity => entity.Id);
            list.Property(entity => entity.Name).HasMaxLength(100).IsRequired();
            list.Property(entity => entity.Currency).HasColumnType("character(3)").IsRequired();
            // At most one default list per company; the partial index leaves the other lists alone.
            list.HasIndex(entity => entity.TenantId)
                .IsUnique()
                .HasFilter("is_default")
                .HasDatabaseName("ux_price_lists_tenant_default");
            // At most one list of each standard kind per company; the lists a company added itself have none.
            list.Property(entity => entity.StandardKind).HasMaxLength(16);
            list.HasIndex(entity => new { entity.TenantId, entity.StandardKind })
                .IsUnique()
                .HasFilter("standard_kind IS NOT NULL")
                .HasDatabaseName("ux_price_lists_tenant_standard_kind");
        });

        modelBuilder.Entity<PriceListItem>(item =>
        {
            item.ToTable("price_list_items");
            item.HasKey(entity => entity.Id);
            item.Property(entity => entity.UnitPrice).HasPrecision(18, 4);
            item.Property(entity => entity.ValidFrom).HasColumnType("date");
            item.HasOne<PriceList>().WithMany().HasForeignKey(entity => entity.PriceListId);
            item.HasOne<Product>().WithMany().HasForeignKey(entity => entity.ProductId);
            item.HasIndex(entity => new { entity.PriceListId, entity.ProductId, entity.ValidFrom })
                .IsUnique()
                .HasDatabaseName("ux_price_list_items_list_product_date");
        });

        // A company's choice about one legal VAT rate (ADR-0009). One row per rate code, at most one default per company, and a
        // default is always an offered rate.
        modelBuilder.Entity<VatRateSetting>(setting =>
        {
            setting.ToTable("vat_rate_settings", table => table.HasCheckConstraint(
                "ck_vat_rate_settings_default_enabled",
                "NOT is_default OR is_enabled"));
            setting.HasKey(entity => entity.Id);
            setting.Property(entity => entity.RateCode).HasMaxLength(8).IsRequired();
            setting.HasIndex(entity => new { entity.TenantId, entity.RateCode })
                .IsUnique()
                .HasDatabaseName("ux_vat_rate_settings_tenant_code");
            setting.HasIndex(entity => entity.TenantId)
                .IsUnique()
                .HasFilter("is_default")
                .HasDatabaseName("ux_vat_rate_settings_tenant_default");
        });
    }
}

internal sealed class CatalogDesignTimeFactory : ModuleDesignTimeFactory<CatalogDbContext>;

/// <summary>The names of the product tree's foreign keys, which the writes map to <c>catalog.group_*</c> problems.</summary>
internal static class ProductGroupKeys
{
    public const string ProductGroupForeignKey = "fk_products_product_groups_tenant_id_group_id";

    public const string ParentForeignKey = "fk_product_groups_product_groups_tenant_id_parent_id";

    /// <summary>A write refused because one of the tree's foreign keys does not hold.</summary>
    public static bool Violated(Microsoft.EntityFrameworkCore.DbUpdateException exception, string constraint) =>
        exception.InnerException is Npgsql.PostgresException
        {
            SqlState: Npgsql.PostgresErrorCodes.ForeignKeyViolation,
        } postgres
        && postgres.ConstraintName == constraint;
}
