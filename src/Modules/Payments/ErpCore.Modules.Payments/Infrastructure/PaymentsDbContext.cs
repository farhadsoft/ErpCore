using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>payments</c>.</summary>
internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options)
    : ModuleDbContext(options, "payments"), IIdempotencyDbContext
{
    public DbSet<IdempotencyEntry> IdempotencyKeys => Set<IdempotencyEntry>();

    public DbSet<Payment> Payments => Set<Payment>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Payment>(payment =>
        {
            payment.ToTable("payments");
            payment.HasKey(entity => entity.Id);
            payment.Property(entity => entity.Method).HasMaxLength(8).IsRequired();
            payment.Property(entity => entity.Amount).HasPrecision(18, 2);
            payment.Property(entity => entity.Currency).HasColumnType("character(3)");
            payment.Property(entity => entity.CreatedAt).IsRequired();
            payment.HasIndex(entity => new { entity.TenantId, entity.InvoiceId })
                .HasDatabaseName("ix_payments_tenant_invoice");
        });
        modelBuilder.MapIdempotencyKeys("idempotency_keys");
    }
}

/// <summary>The context the migration command builds at design time, without a running host.</summary>
internal sealed class PaymentsDesignTimeFactory : ModuleDesignTimeFactory<PaymentsDbContext>;
