using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>payments</c>.</summary>
internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options)
    : ModuleDbContext(options, "payments"), IIdempotencyDbContext
{
    private const string OriginalRow = " IS NULL AND amount > 0 AND reason IS NULL";

    // The control characters are written out because the answer of [[:cntrl:]] for U+0080 to U+009F depends on the database's locale.
    private const string UndoRow =
        @" IS NOT NULL AND amount < 0 AND reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 1 AND 500 AND reason !~ '[\x01-\x1f\x7f-\x9f]'";

    /// <summary>A payment row is negative exactly when it takes another one back, and then it says why on one line.</summary>
    internal const string ReversalCheck = "(reverses_payment_id" + OriginalRow + ") OR (reverses_payment_id" + UndoRow + ")";

    /// <summary>The same rule for a refund row.</summary>
    internal const string RefundReversalCheck = "(reverses_refund_id" + OriginalRow + ") OR (reverses_refund_id" + UndoRow + ")";

    public DbSet<IdempotencyEntry> IdempotencyKeys => Set<IdempotencyEntry>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<Refund> Refunds => Set<Refund>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Payment>(payment =>
        {
            payment.ToTable("payments", table => table.HasCheckConstraint("ck_payments_reversal", ReversalCheck));
            payment.HasKey(entity => entity.Id);
            payment.Property(entity => entity.Method).HasMaxLength(8).IsRequired();
            payment.Property(entity => entity.Amount).HasPrecision(18, 2);
            payment.Property(entity => entity.Currency).HasColumnType("character(3)");
            payment.Property(entity => entity.CreatedAt).IsRequired();
            payment.HasIndex(entity => new { entity.TenantId, entity.InvoiceId })
                .HasDatabaseName("ix_payments_tenant_invoice");
            payment.Property(entity => entity.Reason).HasMaxLength(500);
            payment.HasIndex(entity => new { entity.TenantId, entity.Id, entity.InvoiceId, entity.Currency, entity.Method, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_payments_link");
            payment.HasIndex(entity => new { entity.TenantId, entity.ReversesPaymentId })
                .IsUnique()
                .HasDatabaseName("ux_payments_one_reversal");
        });
        modelBuilder.Entity<Refund>(refund =>
        {
            refund.ToTable("refunds", table =>
            {
                table.HasCheckConstraint("ck_refunds_reversal", RefundReversalCheck);
                table.HasCheckConstraint("ck_refunds_method", "method IN ('cash', 'card', 'bank')");
            });
            refund.HasKey(entity => entity.Id);
            refund.Property(entity => entity.Method).HasMaxLength(8).IsRequired();
            refund.Property(entity => entity.Amount).HasPrecision(18, 2);
            refund.Property(entity => entity.Currency).HasColumnType("character(3)");
            refund.Property(entity => entity.CreatedAt).IsRequired();
            refund.HasIndex(entity => new { entity.TenantId, entity.InvoiceId })
                .HasDatabaseName("ix_refunds_tenant_invoice");
            refund.HasIndex(entity => new { entity.TenantId, entity.RefundDate })
                .HasDatabaseName("ix_refunds_tenant_date");
            refund.HasIndex(entity => new { entity.TenantId, entity.Id })
                .IsUnique()
                .HasDatabaseName("ux_refunds_tenant_id");
            refund.Property(entity => entity.Reason).HasMaxLength(500);
            refund.HasIndex(entity => new { entity.TenantId, entity.Id, entity.InvoiceId, entity.Currency, entity.Method, entity.Amount })
                .IsUnique()
                .HasDatabaseName("ux_refunds_link");
            refund.HasIndex(entity => new { entity.TenantId, entity.ReversesRefundId })
                .IsUnique()
                .HasDatabaseName("ux_refunds_one_reversal");
        });
        modelBuilder.MapIdempotencyKeys("idempotency_keys");
    }
}

/// <summary>The context the migration command builds at design time, without a running host.</summary>
internal sealed class PaymentsDesignTimeFactory : ModuleDesignTimeFactory<PaymentsDbContext>;
