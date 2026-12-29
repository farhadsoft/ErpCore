using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>catalog</c>.</summary>
internal sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : ModuleDbContext(options, "catalog")
{
    /// <summary>A product's code, folded as a search reads it. A stored column the database computes.</summary>
    internal const string SearchCode = "SearchCode";

    /// <summary>A product's name, folded as a search reads it. A stored column the database computes.</summary>
    internal const string SearchName = "SearchName";

    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductBarcode> Barcodes => Set<ProductBarcode>();

    public DbSet<ProductCharacteristic> ProductCharacteristics => Set<ProductCharacteristic>();

    public DbSet<PriceList> PriceLists => Set<PriceList>();

    public DbSet<PriceListItem> PriceListItems => Set<PriceListItem>();

    public DbSet<VatRateSetting> VatRateSettings => Set<VatRateSetting>();

    public DbSet<ProductGroup> ProductGroups => Set<ProductGroup>();

    public DbSet<PriceSettingDocument> PriceSettingDocuments => Set<PriceSettingDocument>();

    public DbSet<PriceSettingList> PriceSettingLists => Set<PriceSettingList>();

    public DbSet<PriceSettingLine> PriceSettingLines => Set<PriceSettingLine>();

    public DbSet<PriceSettingCell> PriceSettingCells => Set<PriceSettingCell>();

    public DbSet<PriceSettings> PriceSettings => Set<PriceSettings>();

    public DbSet<ArticleSettings> ArticleSettings => Set<ArticleSettings>();

    public DbSet<ProductCardPrice> ProductCardPrices => Set<ProductCardPrice>();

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
            // A stored column and not an index over the expression: under row-level security the planner uses no index on a function.
            product.Property(entity => entity.ArticleKey).HasComputedColumnSql(LikePattern.SearchSql("article"), stored: true);
            product.HasIndex(entity => new { entity.TenantId, entity.ArticleKey }).HasDatabaseName("ix_products_tenant_article_key");
            product.Property(entity => entity.HasCharacteristics).HasDefaultValue(false);
            // Stored, so a search does not fold every row again (decision 179, ERPCO-794).
            product.Property<string>(SearchCode).HasComputedColumnSql(LikePattern.SearchSql("code"), stored: true);
            product.Property<string>(SearchName).HasComputedColumnSql(LikePattern.SearchSql("name"), stored: true);
            // Everything the search box reads, in the order it answers in, so it reads this index alone. Under row-level security
            // only leakproof comparisons reach an index, and LIKE is not one, so a text-search index would never be used.
            product.HasIndex(entity => new { entity.TenantId, entity.Code, entity.Id })
                .IncludeProperties(
                    nameof(Product.Name),
                    nameof(Product.IsActive),
                    nameof(Product.DeletionMarked),
                    SearchCode,
                    SearchName)
                .HasDatabaseName("ix_products_search");
            product.HasIndex(entity => new { entity.TenantId, entity.Code })
                .IsUnique()
                .HasDatabaseName("ux_products_tenant_code");
            // The target of the price documents' keys, so a line names a product of its own company only.
            product.HasAlternateKey(entity => new { entity.TenantId, entity.Id }).HasName("ak_products_tenant_id_id");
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

        modelBuilder.Entity<ProductCharacteristic>(value =>
        {
            value.ToTable("product_characteristics");
            value.HasKey(entity => entity.Id);
            value.Property(entity => entity.Value).HasMaxLength(ProductCharacteristic.MaxValueLength).IsRequired();
            value.Property(entity => entity.NormalizedValue).HasMaxLength(ProductCharacteristic.MaxValueLength).IsRequired();
            value.Property(entity => entity.Version).IsConcurrencyToken();
            // The key carries tenant_id because a foreign key check ignores row-level security.
            value.HasOne<Product>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.ProductId })
                .HasPrincipalKey(product => new { product.TenantId, product.Id })
                .OnDelete(DeleteBehavior.Restrict);
            value.HasIndex(entity => new { entity.TenantId, entity.ProductId, entity.NormalizedValue })
                .IsUnique()
                .HasDatabaseName("ux_product_characteristics_product_value");
        });

        modelBuilder.Entity<PriceList>(list =>
        {
            list.ToTable("price_lists", table =>
            {
                table.HasCheckConstraint("ck_price_lists_standard_kind", "standard_kind IN ('cost', 'sale', 'wholesale')");
                table.HasCheckConstraint("ck_price_lists_cost_not_default", "NOT (is_default AND standard_kind IS NOT DISTINCT FROM 'cost')");
            });
            list.HasKey(entity => entity.Id);
            list.HasAlternateKey(entity => new { entity.TenantId, entity.Id }).HasName("ak_price_lists_tenant_id_id");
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
            // The row names the document that wrote it; the key carries tenant_id because a foreign key check ignores row-level security.
            item.HasOne<PriceSettingDocument>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.SourceDocumentId })
                .HasPrincipalKey(document => new { document.TenantId, document.Id })
                .HasConstraintName("fk_price_list_items_price_setting_documents_source")
                .OnDelete(DeleteBehavior.Restrict);
            item.HasIndex(entity => new { entity.PriceListId, entity.ProductId, entity.ValidFrom })
                .IsUnique()
                .HasDatabaseName("ux_price_list_items_list_product_date");
        });

        ConfigurePriceSetting(modelBuilder);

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

    /// <summary>
    /// The price-setting document (GH #775). Every key carries tenant_id, so a line, a list or a cell can only name rows of its own
    /// company; the state machine and the freeze of a posted document are triggers in the migration, not model.
    /// </summary>
    private static void ConfigurePriceSetting(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PriceSettingDocument>(document =>
        {
            document.ToTable("price_setting_documents", table =>
            {
                table.HasCheckConstraint("ck_price_setting_documents_status", "status IN ('draft', 'posted', 'unposted')");
                table.HasCheckConstraint("ck_price_setting_documents_number", "(status = 'draft') = (number IS NULL)");
            });
            document.HasKey(entity => entity.Id);
            document.HasAlternateKey(entity => new { entity.TenantId, entity.Id }).HasName("ak_price_setting_documents_tenant_id_id");
            document.Property(entity => entity.Status).HasMaxLength(16).IsRequired();
            document.Property(entity => entity.Number).HasMaxLength(32);
            document.Property(entity => entity.DocumentDate).HasColumnType("date");
            document.Property(entity => entity.Comment).HasMaxLength(PriceSettingDocument.CommentMaxLength).IsRequired();
            document.Property(entity => entity.Version).IsConcurrencyToken();
            document.HasIndex(entity => new { entity.TenantId, entity.Number })
                .IsUnique()
                .HasFilter("number IS NOT NULL")
                .HasDatabaseName("ux_price_setting_documents_tenant_number");
            document.HasIndex(entity => new { entity.TenantId, entity.DocumentDate }).HasDatabaseName("ix_price_setting_documents_tenant_date");
        });

        modelBuilder.Entity<PriceSettingList>(list =>
        {
            list.ToTable("price_setting_lists", table => table.HasCheckConstraint("ck_price_setting_lists_position", "position BETWEEN 1 AND 20"));
            list.HasKey(entity => entity.Id);
            list.HasOne<PriceSettingDocument>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.DocumentId })
                .HasPrincipalKey(document => new { document.TenantId, document.Id })
                .OnDelete(DeleteBehavior.Restrict);
            list.HasOne<PriceList>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.PriceListId })
                .HasPrincipalKey(priceList => new { priceList.TenantId, priceList.Id })
                .OnDelete(DeleteBehavior.Restrict);
            list.HasIndex(entity => new { entity.DocumentId, entity.PriceListId })
                .IsUnique()
                .HasDatabaseName("ux_price_setting_lists_document_list");
        });

        modelBuilder.Entity<PriceSettingLine>(line =>
        {
            line.ToTable("price_setting_lines");
            line.HasKey(entity => entity.Id);
            line.HasAlternateKey(entity => new { entity.TenantId, entity.Id }).HasName("ak_price_setting_lines_tenant_id_id");
            line.HasOne<PriceSettingDocument>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.DocumentId })
                .HasPrincipalKey(document => new { document.TenantId, document.Id })
                .OnDelete(DeleteBehavior.Restrict);
            line.HasOne<Product>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.ProductId })
                .HasPrincipalKey(product => new { product.TenantId, product.Id })
                .OnDelete(DeleteBehavior.Restrict);
            line.HasIndex(entity => new { entity.DocumentId, entity.ProductId })
                .IsUnique()
                .HasDatabaseName("ux_price_setting_lines_document_product");
        });

        modelBuilder.Entity<PriceSettingCell>(cell =>
        {
            cell.ToTable("price_setting_cells", table =>
            {
                table.HasCheckConstraint("ck_price_setting_cells_new_price", "new_unit_price IS NULL OR new_unit_price >= 0");
                table.HasCheckConstraint("ck_price_setting_cells_previous_price", "previous_unit_price IS NULL OR previous_unit_price >= 0");
            });
            cell.HasKey(entity => entity.Id);
            cell.Property(entity => entity.NewUnitPrice).HasPrecision(18, 4);
            cell.Property(entity => entity.PreviousUnitPrice).HasPrecision(18, 4);
            cell.HasOne<PriceSettingLine>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.LineId })
                .HasPrincipalKey(line => new { line.TenantId, line.Id })
                .OnDelete(DeleteBehavior.Restrict);
            cell.HasOne<PriceList>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.PriceListId })
                .HasPrincipalKey(priceList => new { priceList.TenantId, priceList.Id })
                .OnDelete(DeleteBehavior.Restrict);
            cell.HasIndex(entity => new { entity.LineId, entity.PriceListId })
                .IsUnique()
                .HasDatabaseName("ux_price_setting_cells_line_list");
        });

        modelBuilder.Entity<ArticleSettings>(settings =>
        {
            settings.ToTable("article_settings");
            settings.HasKey(entity => entity.Id);
            settings.Property(entity => entity.Version).IsConcurrencyToken();
            settings.HasIndex(entity => entity.TenantId).IsUnique().HasDatabaseName("ux_article_settings_tenant");
        });

        modelBuilder.Entity<PriceSettings>(settings =>
        {
            settings.ToTable("price_settings");
            settings.HasKey(entity => entity.Id);
            settings.Property(entity => entity.Version).IsConcurrencyToken();
            settings.HasIndex(entity => entity.TenantId).IsUnique().HasDatabaseName("ux_price_settings_tenant");
        });

        modelBuilder.Entity<ProductCardPrice>(price =>
        {
            price.ToTable("product_card_prices", table => table.HasCheckConstraint("ck_product_card_prices_price", "unit_price >= 0"));
            price.HasKey(entity => entity.Id);
            price.Property(entity => entity.UnitPrice).HasPrecision(18, 4);
            price.Property(entity => entity.ValidFrom).HasColumnType("date");
            price.HasOne<PriceList>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.PriceListId })
                .HasPrincipalKey(priceList => new { priceList.TenantId, priceList.Id })
                .OnDelete(DeleteBehavior.Restrict);
            price.HasOne<Product>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.ProductId })
                .HasPrincipalKey(product => new { product.TenantId, product.Id })
                .OnDelete(DeleteBehavior.Restrict);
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
