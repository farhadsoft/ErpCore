using ErpCore.Modules.Payments.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The one place that adds up what the old advances of customers still hold (decision 227), and the lock of everything that changes one
/// customer's. Typed less used on invoices and less given back as money; an undo row is negative, so an undone pair adds up to nothing.
/// </summary>
internal static class OpeningAdvanceMoney
{
    /// <summary>
    /// The lock of a customer's old advances. After the closing date, before an invoice's: a typing, an undo, a use and a give-back of the
    /// same customer wait for each other, so what is held is true until the transaction ends.
    /// </summary>
    public static async Task LockAsync(PaymentsDbContext db, TenantId tenantId, Guid customerId, CancellationToken cancellationToken)
    {
        var key = $"opening_advance:{tenantId.Value}:{customerId}";
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({key}))", cancellationToken);
    }

    /// <summary>
    /// The advances nobody took back, of one customer or of all, oldest document first, each with what is left of it: now, or at the end of
    /// <paramref name="day"/>. An undo has its advance's own date, so a taken-back one was never held.
    /// </summary>
    public static async Task<IReadOnlyList<HeldAdvance>> ListAsync(
        PaymentsDbContext db, Guid? customerId, DateOnly? day, CancellationToken cancellationToken)
    {
        var advances = await db.StandingOpeningAdvances()
            .Where(row => (customerId == null || row.CustomerId == customerId) && (day == null || row.EntryDate <= day))
            .OrderBy(row => row.DocumentDate)
            .ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        if (advances.Count == 0)
        {
            return [];
        }

        var used = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.OpeningAdvanceId != null
                && (customerId == null || row.CustomerId == customerId)
                && (day == null || row.Date <= day))
            .GroupBy(row => row.OpeningAdvanceId!.Value)
            .Select(group => new { Advance = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToDictionaryAsync(row => row.Advance, row => row.Amount, cancellationToken);
        var givenBack = await db.OrderAdvances.AsNoTracking()
            .Where(row => row.OpeningAdvanceId != null
                && (customerId == null || row.CustomerId == customerId)
                && (day == null || row.Date <= day))
            .GroupBy(row => row.OpeningAdvanceId!.Value)
            .Select(group => new { Advance = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToDictionaryAsync(row => row.Advance, row => row.Amount, cancellationToken);
        return
        [
            .. advances.Select(row => new HeldAdvance(
                row, row.Amount - used.GetValueOrDefault(row.Id) - givenBack.GetValueOrDefault(row.Id))),
        ];
    }

    /// <summary>The uses of old advances that are not taken back.</summary>
    public static IQueryable<AdvanceApplication> StandingUses(PaymentsDbContext db) =>
        db.AdvanceApplications.AsNoTracking()
            .Where(row => row.OpeningAdvanceId != null
                && row.ReversesId == null
                && !db.AdvanceApplications.Any(back => back.ReversesId == row.Id));

    /// <summary>The money given back from old advances that is not undone.</summary>
    public static IQueryable<OrderAdvance> StandingGiveBacks(PaymentsDbContext db) =>
        db.OrderAdvances.AsNoTracking()
            .Where(row => row.OpeningAdvanceId != null
                && row.ReversesId == null
                && !db.OrderAdvances.Any(back => back.ReversesId == row.Id));

    /// <summary>
    /// The day a new row of <paramref name="advance"/> is dated: <paramref name="today"/>, but never before <paramref name="earliest"/> or
    /// the advance's latest use, give-back or undo of one. A report of a day in between would else show less than nothing held.
    /// </summary>
    public static async Task<DateOnly> NextDateAsync(
        PaymentsDbContext db,
        CustomerOpeningAdvanceId advance,
        DateOnly today,
        DateOnly earliest,
        CancellationToken cancellationToken)
    {
        var use = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.OpeningAdvanceId == advance)
            .MaxAsync(row => (DateOnly?)row.Date, cancellationToken);
        var giveBack = await db.OrderAdvances.AsNoTracking()
            .Where(row => row.OpeningAdvanceId == advance)
            .MaxAsync(row => (DateOnly?)row.Date, cancellationToken);
        return new[] { today, earliest, use ?? today, giveBack ?? today }.Max();
    }

    /// <summary>The numbers of the invoices of <paramref name="uses"/>.</summary>
    public static async Task<IReadOnlyDictionary<Guid, string>> NumbersAsync(
        ISalesInvoiceQuery invoices, IEnumerable<AdvanceApplication> uses, CancellationToken cancellationToken)
    {
        Guid[] ids = [.. uses.Select(use => use.InvoiceId).Distinct()];
        return ids.Length == 0
            ? new Dictionary<Guid, string>()
            : (await invoices.GetManyAsync(ids, cancellationToken)).ToDictionary(invoice => invoice.InvoiceId, invoice => invoice.Number);
    }
}

/// <summary>One old advance and what is left of it: neither used on an invoice nor given back.</summary>
internal sealed record HeldAdvance(CustomerOpeningAdvance Advance, decimal Left);
