using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>inventory</c>.</summary>
internal sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options)
    : ModuleDbContext(options, "inventory"), IIdempotencyDbContext
{
    public DbSet<IdempotencyEntry> IdempotencyKeys => Set<IdempotencyEntry>();

    public DbSet<Warehouse> Warehouses => Set<Warehouse>();

    public DbSet<StockMovement> Movements => Set<StockMovement>();

    public DbSet<StockBalance> Balances => Set<StockBalance>();

    public DbSet<InventorySettings> Settings => Set<InventorySettings>();

    public DbSet<StockDocument> Documents => Set<StockDocument>();

    /// <summary>The lines of the receipts and transfers that are saved and not posted.</summary>
    public DbSet<StockDocumentDraftLine> DraftLines => Set<StockDocumentDraftLine>();

    public DbSet<StockTransferReceipt> TransferReceipts => Set<StockTransferReceipt>();

    public DbSet<StockTransferReceiptLine> TransferReceiptLines => Set<StockTransferReceiptLine>();

    public DbSet<StockCount> Counts => Set<StockCount>();

    public DbSet<StockCountLine> CountLines => Set<StockCountLine>();

    public DbSet<StockState> States => Set<StockState>();

    public DbSet<StockBalancePart> BalanceParts => Set<StockBalancePart>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Warehouse>(warehouse =>
        {
            warehouse.ToTable("warehouses", table => table.HasCheckConstraint(
                "ck_warehouses_kind", $"kind IN ('{string.Join("', '", WarehouseKinds.All)}')"));
            warehouse.HasKey(entity => entity.Id);
            warehouse.Property(entity => entity.Code).HasMaxLength(32).IsRequired();
            warehouse.Property(entity => entity.Name).HasMaxLength(200).IsRequired();
            warehouse.Property(entity => entity.Kind).HasMaxLength(16).HasDefaultValue(WarehouseKinds.Warehouse).IsRequired();
            warehouse.Property(entity => entity.Version).IsConcurrencyToken();
            warehouse.HasIndex(entity => new { entity.TenantId, entity.Code })
                .IsUnique()
                .HasDatabaseName("ux_warehouses_tenant_code");
        });

        modelBuilder.Entity<StockMovement>(movement =>
        {
            movement.ToTable("stock_movements");
            movement.HasKey(entity => entity.Id);
            movement.Property(entity => entity.Kind).HasMaxLength(24).IsRequired();
            movement.Property(entity => entity.Quantity).HasPrecision(18, 4);
            movement.Property(entity => entity.UnitCost).HasPrecision(18, 4);
            movement.Property(entity => entity.TotalCost).HasPrecision(18, 2);
            movement.Property(entity => entity.SourceKey).HasMaxLength(100);
            // The idempotency hook of 4.4: the same source key cannot be posted twice.
            movement.HasIndex(entity => new { entity.TenantId, entity.SourceKey, entity.LineNo, entity.WarehouseId })
                .IsUnique()
                .HasFilter("source_key IS NOT NULL")
                .HasDatabaseName("ux_stock_movements_source_line");

            // The movement list filters by one of these, and the stock report reads a date range.
            movement.HasIndex(entity => new { entity.TenantId, entity.ProductId, entity.Id })
                .HasDatabaseName("ix_stock_movements_tenant_product_id");
            movement.HasIndex(entity => new { entity.TenantId, entity.WarehouseId, entity.Id })
                .HasDatabaseName("ix_stock_movements_tenant_warehouse_id");
            movement.HasIndex(entity => new { entity.TenantId, entity.OccurredAt })
                .HasDatabaseName("ix_stock_movements_tenant_occurred_at");

            // The stock report on a past date takes the movements dated after it off the balances.
            movement.HasIndex(entity => new { entity.TenantId, entity.MovementDate })
                .HasDatabaseName("ix_stock_movements_tenant_movement_date");

            // A document's own movements: its page, the journal's line counts and what is left of a transfer.
            movement.HasIndex(entity => new { entity.TenantId, entity.DocumentId })
                .HasDatabaseName("ix_stock_movements_tenant_document_id");

            // The last cost of a product in a warehouse: its newest incoming movement. A receipt cancel asks it while it holds the
            // supplier's lock, so without this every cancel of that supplier waits for a read of all the products' movements (ERPCO-982).
            movement.HasIndex(entity => new { entity.TenantId, entity.WarehouseId, entity.ProductId, entity.OccurredAt, entity.LineNo })
                .IsDescending(false, false, false, true, true)
                .HasFilter("quantity > 0")
                .HasDatabaseName("ix_stock_movements_tenant_warehouse_product_incoming");
        });

        modelBuilder.Entity<StockBalance>(balance =>
        {
            balance.ToTable("stock_balances");
            balance.HasKey(entity => entity.Id);
            balance.Property(entity => entity.Quantity).HasPrecision(18, 4);
            balance.Property(entity => entity.TotalCost).HasPrecision(18, 2);
            balance.Property(entity => entity.LastUnitCost).HasPrecision(18, 4);
            balance.HasIndex(entity => new { entity.TenantId, entity.WarehouseId, entity.ProductId })
                .IsUnique()
                .HasDatabaseName("ux_stock_balances_tenant_warehouse_product");
        });

        modelBuilder.Entity<InventorySettings>(settings =>
        {
            settings.ToTable("settings");
            settings.HasKey(entity => entity.Id);
            settings.Property(entity => entity.AllowNegativeStock).HasDefaultValue(false);
            settings.Property(entity => entity.RequireTransferReceipt).HasDefaultValue(false);
            settings.Property(entity => entity.UseStates).HasDefaultValue(false);
            settings.Property(entity => entity.UseCharacteristics).HasDefaultValue(false);
            settings.HasIndex(entity => entity.TenantId)
                .IsUnique()
                .HasDatabaseName("ux_settings_tenant");
        });

        modelBuilder.Entity<StockDocument>(document =>
        {
            document.ToTable("stock_documents", table =>
            {
                table.HasCheckConstraint("ck_stock_documents_kind", "kind IN ('receipt', 'issue', 'transfer', 'opening', 'legacy')");
                table.HasCheckConstraint(
                    "ck_stock_documents_cancel",
                    "(cancelled_at IS NULL AND cancelled_by IS NULL AND reversal_document_id IS NULL) OR (kind IN ('opening', 'receipt') AND cancelled_at IS NOT NULL AND cancelled_by IS NOT NULL AND reversal_document_id IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_stock_documents_cancel_reason",
                    "cancel_reason IS NULL OR (kind = 'receipt' AND cancelled_at IS NOT NULL AND char_length(cancel_reason) BETWEEN 1 AND 500)");
                table.HasCheckConstraint(
                    "ck_stock_documents_supplier",
                    "(kind = 'receipt' OR (supplier_id IS NULL AND supplier_document_number IS NULL)) AND (supplier_id IS NULL) = (supplier_name IS NULL)");
                table.HasCheckConstraint("ck_stock_documents_status", "status IN ('draft', 'posted')");
                table.HasCheckConstraint("ck_stock_documents_draft_number", "status <> 'draft' OR number IS NULL");
                table.HasCheckConstraint(
                    "ck_stock_documents_transit",
                    "transit_state IS NULL OR (kind = 'transfer' AND transit_state IN ('open', 'closed'))");
                table.HasCheckConstraint(
                    "ck_stock_documents_source",
                    "(source_kind IS NULL) = (source_id IS NULL) AND (source_kind IS NULL OR kind = 'transfer')");
            });
            document.HasKey(entity => entity.Id);

            // A draft is in no books: every read of the documents sees the posted ones only. The drafts' own code asks with
            // IgnoreQueryFilters, so a new report cannot take a draft for a document by forgetting a condition.
            document.HasQueryFilter(entity => entity.Status == StockDocumentStatus.Posted);
            document.Property(entity => entity.Version).HasDefaultValue(1);
            document.Property(entity => entity.Kind).HasMaxLength(16).IsRequired();
            document.Property(entity => entity.Status).HasConversion(
                status => status == StockDocumentStatus.Posted ? "posted" : "draft",
                text => text == "posted" ? StockDocumentStatus.Posted : StockDocumentStatus.Draft).HasMaxLength(16);
            document.Property(entity => entity.Number).HasMaxLength(40);
            document.Property(entity => entity.Comment).HasMaxLength(StockLimits.CommentLength);
            document.Property(entity => entity.SupplierName).HasMaxLength(StockLimits.SupplierNameLength);
            document.Property(entity => entity.SupplierDocumentNumber).HasMaxLength(StockLimits.SupplierDocumentNumberLength);
            document.Property(entity => entity.EmployeeName).HasMaxLength(100);
            document.Property(entity => entity.CancelledEmployeeName).HasMaxLength(100);
            document.Property(entity => entity.CancelReason).HasMaxLength(500);
            document.Property(entity => entity.TransitState).HasMaxLength(8);
            document.Property(entity => entity.SourceKind).HasMaxLength(32);
            document.HasIndex(entity => new { entity.TenantId, entity.TransitState, entity.Id })
                .HasFilter("transit_state IS NOT NULL")
                .HasDatabaseName("ix_stock_documents_tenant_transit");
            document.HasIndex(entity => new { entity.TenantId, entity.Kind, entity.Number })
                .IsUnique()
                .HasFilter("number IS NOT NULL")
                .HasDatabaseName("ux_stock_documents_tenant_kind_number");
            document.HasIndex(entity => new { entity.TenantId, entity.Kind, entity.DocumentDate, entity.Id })
                .HasDatabaseName("ix_stock_documents_tenant_kind_date");
            document.HasIndex(entity => new { entity.TenantId, entity.SupplierId })
                .HasFilter("supplier_id IS NOT NULL")
                .HasDatabaseName("ix_stock_documents_tenant_supplier");
        });

        modelBuilder.Entity<StockDocumentDraftLine>(line =>
        {
            line.ToTable("stock_document_draft_lines", table => table.HasCheckConstraint(
                "ck_stock_document_draft_lines_amounts",
                "(quantity IS NULL OR quantity >= 0) AND (unit_cost IS NULL OR unit_cost >= 0)"));
            line.HasKey(entity => entity.Id);
            line.Property(entity => entity.Quantity).HasPrecision(18, 4);
            line.Property(entity => entity.UnitCost).HasPrecision(18, 4);
            line.Property(entity => entity.Characteristic).HasMaxLength(StockLimits.CharacteristicLength);
            line.HasOne<StockDocument>().WithMany().HasForeignKey(entity => entity.DocumentId).OnDelete(DeleteBehavior.Restrict);
            line.HasIndex(entity => entity.DocumentId).HasDatabaseName("ix_stock_document_draft_lines_document");
            line.HasIndex(entity => new { entity.TenantId, entity.ProductId })
                .HasDatabaseName("ix_stock_document_draft_lines_tenant_product");
        });

        modelBuilder.Entity<StockTransferReceipt>(receipt =>
        {
            receipt.ToTable("stock_transfer_receipts", table => table.HasCheckConstraint(
                "ck_stock_transfer_receipts_kind", "kind IN ('received', 'returned', 'written_off')"));
            receipt.HasKey(entity => entity.Id);
            receipt.Property(entity => entity.Kind).HasMaxLength(16).IsRequired();
            receipt.Property(entity => entity.Note).HasMaxLength(TransferReceiving.NoteLength);
            receipt.Property(entity => entity.EmployeeName).HasMaxLength(100).IsRequired();
            receipt.HasOne<StockDocument>().WithMany().HasForeignKey(entity => entity.DocumentId).OnDelete(DeleteBehavior.Restrict);
            receipt.HasIndex(entity => entity.DocumentId).HasDatabaseName("ix_stock_transfer_receipts_document");
        });

        modelBuilder.Entity<StockTransferReceiptLine>(line =>
        {
            line.ToTable("stock_transfer_receipt_lines", table =>
            {
                table.HasCheckConstraint(
                    "ck_stock_transfer_receipt_lines_outcome",
                    "outcome IN ('good', 'damaged_in', 'damaged_back', 'short', 'extra', 'back_marked', 'back_unmarked', 'lost_open', 'lost_going_back')");
                table.HasCheckConstraint(
                    "ck_stock_transfer_receipt_lines_reason",
                    "reason IS NULL OR reason IN ('short', 'damaged', 'wrong_goods', 'extra')");
                table.HasCheckConstraint(
                    "ck_stock_transfer_receipt_lines_amounts",
                    "quantity > 0 AND (sent_movement_id IS NOT NULL OR outcome = 'extra')");
            });
            line.HasKey(entity => entity.Id);
            line.Property(entity => entity.Outcome).HasMaxLength(16).IsRequired();
            line.Property(entity => entity.Quantity).HasPrecision(18, 4);
            line.Property(entity => entity.Cost).HasPrecision(18, 2);
            line.Property(entity => entity.Reason).HasMaxLength(16);
            line.Property(entity => entity.Note).HasMaxLength(TransferReceiving.NoteLength);
            line.HasOne<StockTransferReceipt>().WithMany().HasForeignKey(entity => entity.ReceiptId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<StockMovement>().WithMany().HasForeignKey(entity => entity.SentMovementId).OnDelete(DeleteBehavior.Restrict);
            line.HasIndex(entity => entity.ReceiptId)
                .HasDatabaseName("ix_stock_transfer_receipt_lines_receipt");
            line.HasIndex(entity => entity.SentMovementId)
                .HasDatabaseName("ix_stock_transfer_receipt_lines_sent");
        });

        modelBuilder.Entity<StockCount>(count =>
        {
            count.ToTable("stock_counts");
            count.HasKey(entity => entity.Id);
            count.Property(entity => entity.Status).HasConversion(
                status => status == StockCountStatus.Posted ? "posted" : "draft",
                text => text == "posted" ? StockCountStatus.Posted : StockCountStatus.Draft).HasMaxLength(16);
            count.Property(entity => entity.Number).HasMaxLength(40);
            count.Property(entity => entity.EmployeeName).HasMaxLength(100);
            count.HasIndex(entity => new { entity.TenantId, entity.Number })
                .IsUnique()
                .HasFilter("number IS NOT NULL")
                .HasDatabaseName("ux_stock_counts_tenant_number");
            count.HasOne<Warehouse>().WithMany().HasForeignKey(entity => entity.WarehouseId);
            count.HasIndex(entity => new { entity.TenantId, entity.WarehouseId })
                .HasDatabaseName("ix_stock_counts_tenant_warehouse");
        });

        modelBuilder.Entity<StockCountLine>(line =>
        {
            line.ToTable("stock_count_lines");
            line.HasKey(entity => entity.Id);
            line.Property(entity => entity.CountedQuantity).HasPrecision(18, 4);
            line.Property(entity => entity.ExpectedQuantity).HasPrecision(18, 4);
            line.HasOne<StockCount>().WithMany().HasForeignKey(entity => entity.StockCountId);
            line.HasIndex(entity => entity.StockCountId)
                .HasDatabaseName("ix_stock_count_lines_count");
        });

        modelBuilder.Entity<StockState>(state =>
        {
            // New's id is the company's id (StockStateId.BuiltInNew): whoever writes its row, it stays sellable, active and New.
            state.ToTable("stock_states", table => table.HasCheckConstraint(
                "ck_stock_states_new_fixed",
                "id <> tenant_id OR (can_be_sold AND is_active AND normalized_name = 'NEW')"));
            state.HasKey(entity => entity.Id);
            state.Property(entity => entity.Name).HasMaxLength(StockState.MaxNameLength).IsRequired();
            state.Property(entity => entity.NormalizedName).HasMaxLength(StockState.MaxNameLength).IsRequired();
            state.Property(entity => entity.Version).IsConcurrencyToken();
            state.HasIndex(entity => new { entity.TenantId, entity.NormalizedName })
                .IsUnique()
                .HasDatabaseName("ux_stock_states_tenant_name");
        });

        modelBuilder.Entity<StockBalancePart>(part =>
        {
            part.ToTable("stock_balance_parts");
            part.HasKey(entity => entity.Id);
            part.Property(entity => entity.Quantity).HasPrecision(18, 4);
            // Empty is a characteristic of its own here, so goods without one are held once per state too.
            part.HasIndex(entity => new { entity.TenantId, entity.WarehouseId, entity.ProductId, entity.CharacteristicId, entity.StateId })
                .IsUnique()
                .AreNullsDistinct(false)
                .HasDatabaseName("ux_stock_balance_parts_tenant_warehouse_product_state");
        });
        modelBuilder.MapIdempotencyKeys("idempotency_keys");
    }
}

internal sealed class InventoryDesignTimeFactory : ModuleDesignTimeFactory<InventoryDbContext>;
