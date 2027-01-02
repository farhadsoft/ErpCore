using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Adds up all money of a month, not payments alone: an expense or a transfer left out would be a difference that is none. Cards and
/// the bank are one account in the journal, so they are one check here.
/// </summary>
internal sealed class MonthEndMoneyQuery(PaymentsDbContext db, ITenantProfileQuery profiles, ILedgerBalanceQuery ledger, TillReader tills)
    : IMonthEndMoneyQuery
{
    public async Task<Result<MonthEndMoney>> ReadAsync(CalendarMonth month, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<MonthEndMoney>(PaymentsService.TenantRequired);
        }

        var checks = await ChecksAsync(month, cancellationToken);

        // Money booked while the two sides are read stands on one of them only. A difference that is real is there again.
        if (checks.Any(check => !check.Matches))
        {
            checks = await ChecksAsync(month, cancellationToken);
        }

        return Result.Success(new MonthEndMoney(
            month,
            profile.BaseCurrency.Code,
            checks,
            await BelowZeroAsync(month.Last, cancellationToken),
            await CountsAsync(month, cancellationToken)));
    }

    /// <summary>The tills that held less than nothing at the end of a day, the worst first.</summary>
    private async Task<IReadOnlyList<MonthEndTill>> BelowZeroAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var sums = await db.CashRows()
            .Where(row => row.Date <= day)
            .GroupBy(row => new { row.WarehouseId, row.Kind })
            .Select(group => new { group.Key.WarehouseId, group.Key.Kind, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        var below = sums
            .GroupBy(sum => sum.WarehouseId)
            .Select(till => (Shop: till.Key, Balance: till.Sum(sum => TillMoves.Sign(sum.Kind) * sum.Amount)))
            .Where(till => till.Balance < 0m)
            .OrderBy(till => till.Balance)
            .ToList();
        if (below.Count == 0)
        {
            return [];
        }

        // A shop that was closed since is named too.
        var names = (await tills.ListAsync([.. below.Where(till => till.Shop is not null).Select(till => till.Shop!.Value)], cancellationToken))
            .ToDictionary(shop => shop.Id, shop => shop.Name);
        return [.. below.Select(till => new MonthEndTill(
            till.Shop,
            till.Shop is { } shop ? names.GetValueOrDefault(shop) : null,
            till.Balance))];
    }

    private async Task<MonthEndCounts> CountsAsync(CalendarMonth month, CancellationToken cancellationToken)
    {
        var (first, last) = (month.First, month.Last);
        var counts = db.TillCounts.AsNoTracking().Where(row => row.Date >= first && row.Date <= last);
        var total = await counts.CountAsync(cancellationToken);
        var differing = await counts
            .Where(row => row.Counted != row.Expected)
            .OrderByDescending(row => row.Date)
            .ThenByDescending(row => row.CreatedAt)
            .ToListAsync(cancellationToken);
        var ids = differing.Select(row => row.Id).ToList();
        var reasons = await db.TillCountReasons.AsNoTracking()
            .Where(row => ids.Contains(row.CountId))
            .ToDictionaryAsync(row => row.CountId, row => row.Reason, cancellationToken);
        return new MonthEndCounts(total, [.. differing.Select(row => new MonthEndCount(
            row.Id.Value,
            row.WarehouseId,
            row.WarehouseName,
            row.Date,
            row.Counted,
            row.Expected,
            reasons.GetValueOrDefault(row.Id)))]);
    }

    private async Task<IReadOnlyList<MonthEndMoneyCheck>> ChecksAsync(CalendarMonth month, CancellationToken cancellationToken)
    {
        var (first, last) = (month.First, month.Last);
        var sums = await db.AllMoneyRows()
            .Where(row => row.Date >= first && row.Date <= last)
            .GroupBy(row => new { Cash = row.Method == PaymentMethods.Cash, row.Kind })
            .Select(group => new { group.Key.Cash, group.Key.Kind, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        var held = await HeldAsync(last, cancellationToken);

        var cash = await ledger.TurnoverAsync("cash", first, last, cancellationToken);
        var bank = await ledger.TurnoverAsync("bank", first, last, cancellationToken);
        var advances = await ledger.TurnoverAsync("customer_advances", null, last, cancellationToken);
        return
        [
            new(5, "cash", Moved(cash: true), cash.Debit - cash.Credit),
            new(6, "bank", Moved(cash: false), bank.Debit - bank.Credit),
            new(7, "orderMoney", held, advances.Credit - advances.Debit),
        ];

        decimal Moved(bool cash) => sums.Where(sum => sum.Cash == cash).Sum(sum => TillMoves.Sign(sum.Kind) * sum.Amount);
    }

    /// <summary>
    /// What customers paid in advance and the company still holds at the end of a day: the money of all orders, taken, less given back,
    /// less used on invoices, and the advances from the old program, whose money given back is a row beside the orders'. An undo is a negative row.
    /// </summary>
    private async Task<decimal> HeldAsync(DateOnly day, CancellationToken cancellationToken) =>
        await db.OrderAdvances.Where(row => row.Date <= day)
            .SumAsync(row => row.Kind == AdvanceKinds.Refund ? -row.Amount : row.Amount, cancellationToken)
        + await db.CustomerOpeningAdvances.Where(row => row.EntryDate <= day).SumAsync(row => row.Amount, cancellationToken)
        - await db.AdvanceApplications.Where(row => row.Date <= day).SumAsync(row => row.Amount, cancellationToken);
}
