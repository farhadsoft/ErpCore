using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The company's VAT status history (GH #89). Rows are only appended; row-level security keeps them to the current company. Recording
/// takes the lock posting holds shared, exclusive, and locks no document while it holds it.
/// </summary>
internal sealed class VatStatusService(
    SalesDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IIdempotencyRecorder idempotency) : IVatStatusService
{
    public async Task<VatStatusToday?> GetTodayAsync(CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return null;
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        var rows = await db.VatStatuses.AsNoTracking().ToListAsync(cancellationToken);
        var deciding = VatStatusHistory.Deciding(rows, today);
        return new VatStatusToday(
            today,
            deciding?.IsVatPayer ?? true,
            deciding?.EffectiveFrom,
            VatStatusHistory.NextChange(rows, today));
    }

    public async Task<IReadOnlyList<VatStatusEntry>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await db.VatStatuses.AsNoTracking().ToListAsync(cancellationToken);
        var dates = new HashSet<DateOnly>();
        return [.. VatStatusHistory.NewestFirst(rows).Select(row => Entry(row, replaced: !dates.Add(row.EffectiveFrom)))];
    }

    public async Task<Result<VatStatusEntry>> RecordAsync(DateOnly effectiveFrom, bool isVatPayer, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<VatStatusEntry>(new Error("sales.tenant_required", "A VAT status is recorded inside a company."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({VatStatusLock.Key(tenantId)}))",
            cancellationToken);

        // The time is read under the lock: of two records for one date the one committed later is also the later one.
        var row = VatStatus.Create(tenantId, effectiveFrom, isVatPayer, clock.UtcNow, tenant.UserId);
        db.VatStatuses.Add(row);
        var entry = Entry(row, replaced: false);
        await idempotency.RecordAsync(db, entry);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(entry);
    }

    private static VatStatusEntry Entry(VatStatus row, bool replaced) =>
        new(row.Id.Value, row.EffectiveFrom, row.IsVatPayer, row.RecordedAt, row.RecordedBy, replaced);
}
