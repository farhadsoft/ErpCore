using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>sales</c>.</summary>
internal sealed class SalesDbContext(DbContextOptions<SalesDbContext> options)
    : ModuleDbContext(options, "sales"), IIdempotencyDbContext
{
    /// <summary>The invoice's number and printed buyer as a search compares them: stored columns the database fills.</summary>
    public const string SearchNumber = nameof(SearchNumber);

    public const string SearchBuyer = nameof(SearchBuyer);

    public DbSet<SalesOrder> Orders => Set<SalesOrder>();

    public DbSet<SalesOrderLine> OrderLines => Set<SalesOrderLine>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();

    public DbSet<InvoiceDocument> InvoiceDocuments => Set<InvoiceDocument>();

    public DbSet<InvoiceDelivery> InvoiceDeliveries => Set<InvoiceDelivery>();

    public DbSet<OldPriceSale> OldPriceSales => Set<OldPriceSale>();

    public DbSet<OrderTransfer> OrderTransfers => Set<OrderTransfer>();

    public DbSet<VatStatus> VatStatuses => Set<VatStatus>();

    public DbSet<IdempotencyEntry> IdempotencyKeys => Set<IdempotencyEntry>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SalesOrder>(order =>
        {
            // A marked order is a draft: the database refuses an invoiced row that still carries the mark, whoever writes it.
            order.ToTable("orders", table => table.HasCheckConstraint(
                "ck_orders_marked_is_draft",
                "NOT (deletion_marked AND status <> 'draft')"));
            order.HasKey(entity => entity.Id);
            order.Ignore(entity => entity.IsDraft);
            order.Property(entity => entity.Status).HasConversion(
                status => status == SalesOrderStatus.Invoiced ? "invoiced" : "draft",
                text => text == "invoiced" ? SalesOrderStatus.Invoiced : SalesOrderStatus.Draft).HasMaxLength(16);
            order.Property(entity => entity.Comment).HasMaxLength(DocumentComment.MaxLength);
            order.Property(entity => entity.Version).IsConcurrencyToken();
            order.Property(entity => entity.Number).HasMaxLength(32).IsRequired();
            order.HasIndex(entity => entity.CustomerId);
            order.HasIndex(entity => new { entity.TenantId, entity.Number }).IsUnique();
        });

        modelBuilder.Entity<SalesOrderLine>(line =>
        {
            line.ToTable("order_lines");
            line.HasKey(entity => entity.Id);
            line.Property(entity => entity.Quantity).HasPrecision(18, 4);
            line.Property(entity => entity.UnitPrice).HasPrecision(18, 4);
            line.Property(entity => entity.DiscountPercent).HasPrecision(5, 2);
            line.HasOne<SalesOrder>().WithMany().HasForeignKey(entity => entity.OrderId);
            line.HasIndex(entity => new { entity.OrderId, entity.LineNo }).IsUnique();
        });

        modelBuilder.Entity<Invoice>(invoice =>
        {
            // A marked document is a draft: the database refuses a posted row that still carries the mark, whoever writes it, so no
            // code path or operator can post a document someone marked for deletion.
            // Only a credit note has a credit kind, and it is one of the two kinds. Old credit notes keep null (a return).
            invoice.ToTable("invoices", table =>
            {
                table.HasCheckConstraint(
                    "ck_invoices_marked_is_draft",
                    "NOT (deletion_marked AND status <> 'draft')");
                table.HasCheckConstraint(
                    "ck_invoices_non_payer_has_no_vat",
                    "is_vat_payer OR vat_amount = 0");
                table.HasCheckConstraint(
                    "ck_invoices_credit_kind",
                    "credit_kind IS NULL OR (kind = 'credit_note' AND credit_kind IN ('return', 'price'))");
            });
            invoice.HasKey(entity => entity.Id);
            invoice.Ignore(entity => entity.IsDraft);
            // Every document from before the column was issued as a payer's.
            invoice.Property(entity => entity.IsVatPayer).HasDefaultValue(true).ValueGeneratedNever();
            invoice.Property(entity => entity.Kind).HasConversion(
                kind => kind == InvoiceKind.CreditNote ? "credit_note" : "invoice",
                text => text == "credit_note" ? InvoiceKind.CreditNote : InvoiceKind.Invoice).HasMaxLength(16);
            invoice.Property(entity => entity.Status).HasConversion(
                status => status == InvoiceStatus.Posted ? "posted" : "draft",
                text => text == "posted" ? InvoiceStatus.Posted : InvoiceStatus.Draft).HasMaxLength(16);
            invoice.Ignore(entity => entity.IsPriceChange);
            invoice.Property(entity => entity.CreditKind).HasConversion(
                kind => kind == null ? null : kind == CreditKind.Price ? "price" : "return",
                text => text == null ? null : text == "price" ? CreditKind.Price : CreditKind.Return).HasMaxLength(16);
            invoice.Property(entity => entity.Number).HasMaxLength(32);
            invoice.Property(entity => entity.Currency).HasColumnType("character(3)");
            invoice.Property(entity => entity.NetAmount).HasPrecision(18, 2);
            invoice.Property(entity => entity.VatAmount).HasPrecision(18, 2);
            invoice.Property(entity => entity.GrossAmount).HasPrecision(18, 2);
            invoice.Property(entity => entity.CostAmount).HasPrecision(18, 2);
            invoice.Property(entity => entity.ExemptAmount).HasPrecision(18, 2);
            invoice.Property(entity => entity.ExemptionBasis).HasMaxLength(200);
            invoice.Property(entity => entity.Comment).HasMaxLength(DocumentComment.MaxLength);
            invoice.Property(entity => entity.EmployeeName).HasMaxLength(100);
            invoice.Property(entity => entity.BuyerName).HasMaxLength(200);
            invoice.Property(entity => entity.BuyerTaxId).HasMaxLength(20);
            invoice.Property(entity => entity.BuyerEmail).HasMaxLength(254);
            invoice.Property(entity => entity.BuyerAddress).HasColumnType("jsonb");
            invoice.Property(entity => entity.SellerName).HasMaxLength(200);
            invoice.Property(entity => entity.SellerTaxId).HasMaxLength(20);
            invoice.Property(entity => entity.SellerAddress).HasColumnType("jsonb");
            invoice.Property(entity => entity.Version).IsConcurrencyToken();

            // One number per kind and company: a credit note and an invoice may both be 0001, they never collide.
            invoice.HasIndex(entity => new { entity.TenantId, entity.Kind, entity.Number })
                .IsUnique()
                .HasFilter("number IS NOT NULL")
                .HasDatabaseName("ux_invoices_tenant_kind_number");
            invoice.HasIndex(entity => entity.CorrectsInvoiceId);
            invoice.HasIndex(entity => entity.OrderId);
            invoice.HasIndex(entity => new { entity.Kind, entity.Status });

            // One customer's invoices: what their debt is added up from (ERPCO-802).
            invoice.HasIndex(entity => new { entity.TenantId, entity.CustomerId });

            // A report reads one date range: the issue date narrows the tenant's invoices before anything else.
            invoice.HasIndex(entity => new { entity.TenantId, entity.IssueDate })
                .HasDatabaseName("ix_invoices_tenant_issue_date");

            // Stored, so a search does not fold every row again (decision 179).
            invoice.Property<string?>(SearchNumber).HasColumnName("search_number")
                .HasComputedColumnSql(LikePattern.SearchSql("number"), stored: true);
            invoice.Property<string?>(SearchBuyer).HasColumnName("search_buyer")
                .HasComputedColumnSql(LikePattern.SearchSql("buyer_name"), stored: true);

            // Everything a search filters on, so it reads this index alone. Under row-level security only leakproof comparisons
            // reach an index, and LIKE is not one, so a text-search index would never be used (ERPCO-733).
            invoice.HasIndex(entity => new { entity.TenantId, entity.Id })
                .IsDescending(false, true)
                .IncludeProperties(
                    nameof(Invoice.Kind),
                    nameof(Invoice.Status),
                    nameof(Invoice.DeletionMarked),
                    nameof(Invoice.WarehouseId),
                    nameof(Invoice.CustomerId),
                    nameof(Invoice.IssueDate),
                    nameof(Invoice.CorrectsInvoiceId),
                    SearchNumber,
                    SearchBuyer)
                .HasDatabaseName("ix_invoices_search");
        });

        modelBuilder.Entity<OrderTransfer>(transfer =>
        {
            transfer.ToTable("order_transfers");
            transfer.HasKey(entity => entity.Id);
            transfer.HasOne<SalesOrder>().WithMany().HasForeignKey(entity => entity.OrderId).OnDelete(DeleteBehavior.Restrict);
            transfer.HasIndex(entity => entity.OrderId);
            transfer.HasIndex(entity => new { entity.TenantId, entity.DocumentId })
                .IsUnique()
                .HasDatabaseName("ux_order_transfers_tenant_document");
        });

        modelBuilder.Entity<InvoiceDocument>(document =>
        {
            document.ToTable("invoice_documents");
            document.HasKey(entity => entity.Id);
            document.Property(entity => entity.Path).HasMaxLength(300).IsRequired();
            document.Property(entity => entity.Sha256).HasColumnType("character(64)").IsRequired();
            document.Property(entity => entity.RendererVersion).HasMaxLength(16).IsRequired();
            document.HasIndex(entity => entity.InvoiceId).IsUnique();
        });

        modelBuilder.Entity<InvoiceDelivery>(delivery =>
        {
            delivery.ToTable("invoice_deliveries");

            // No delete: a delivery is evidence of what left the company, and the caps count it.
            delivery.HasKey(entity => entity.Id);
            delivery.Property(entity => entity.Recipient).HasMaxLength(254).IsRequired();
            delivery.Property(entity => entity.Status).HasMaxLength(16).IsRequired();
            delivery.Property(entity => entity.ProviderMessageId).HasMaxLength(200);
            delivery.HasIndex(entity => new { entity.TenantId, entity.SentAt });
        });

        modelBuilder.Entity<InvoiceLine>(line =>
        {
            // A price-change line names a new unit price that is not negative; every other line leaves it null.
            line.ToTable("invoice_lines", table => table.HasCheckConstraint(
                "ck_invoice_lines_new_unit_price",
                "new_unit_price IS NULL OR new_unit_price >= 0"));
            line.HasKey(entity => entity.Id);
            line.Property(entity => entity.ProductName).HasMaxLength(200).IsRequired();
            line.Property(entity => entity.CharacteristicText).HasMaxLength(100);
            line.Property(entity => entity.ProductKind).HasMaxLength(16).IsRequired();
            line.Property(entity => entity.UnitCode).HasMaxLength(16).IsRequired();
            line.Property(entity => entity.VatRateCode).HasMaxLength(8).IsRequired();
            line.Property(entity => entity.VatCategory).HasConversion<string>().HasMaxLength(16).IsRequired();
            line.Property(entity => entity.Quantity).HasPrecision(18, 4);
            line.Property(entity => entity.UnitPrice).HasPrecision(18, 4);
            line.Property(entity => entity.DiscountPercent).HasPrecision(5, 2);
            line.Property(entity => entity.VatPercent).HasPrecision(5, 2);
            line.Property(entity => entity.NetAmount).HasPrecision(18, 2);
            line.Property(entity => entity.VatAmount).HasPrecision(18, 2);
            line.Property(entity => entity.GrossAmount).HasPrecision(18, 2);
            line.Property(entity => entity.UnitCost).HasPrecision(18, 4);
            line.Property(entity => entity.NewUnitPrice).HasPrecision(18, 4);
            line.HasOne<Invoice>().WithMany().HasForeignKey(entity => entity.InvoiceId);
            line.HasIndex(entity => new { entity.InvoiceId, entity.LineNo }).IsUnique();
        });

        modelBuilder.Entity<OldPriceSale>(sale =>
        {
            sale.ToTable("old_price_sales");
            sale.HasKey(entity => entity.Id);
            sale.Property(entity => entity.Quantity).HasPrecision(18, 4);
            sale.Property(entity => entity.UnitPrice).HasPrecision(18, 4);
            sale.Property(entity => entity.DiscountPercent).HasPrecision(5, 2);
            sale.Property(entity => entity.LowestPrice).HasPrecision(18, 4);
            sale.Property(entity => entity.Deposit).HasPrecision(18, 2);
            sale.HasOne<SalesOrder>().WithMany().HasForeignKey(entity => entity.OrderId).OnDelete(DeleteBehavior.Restrict);
            sale.HasOne<Invoice>().WithMany().HasForeignKey(entity => entity.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            sale.HasIndex(entity => new { entity.TenantId, entity.SoldOn });
            sale.HasIndex(entity => new { entity.InvoiceId, entity.LineNo }).IsUnique();
        });

        modelBuilder.Entity<VatStatus>(status =>
        {
            // Append-only history. No unique key on the date: a correction is a new row, the latest recorded wins.
            status.ToTable("vat_statuses");
            status.HasKey(entity => entity.Id);
            status.HasIndex(entity => new { entity.TenantId, entity.EffectiveFrom });
        });

        modelBuilder.MapIdempotencyKeys("idempotency_keys");
    }
}

internal sealed class SalesDesignTimeFactory : ModuleDesignTimeFactory<SalesDbContext>;
