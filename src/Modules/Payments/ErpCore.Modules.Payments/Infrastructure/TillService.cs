using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Sums the tills from their rows. No start date is asked: a till cannot start while a row before its day stands, so what lies before it
/// adds up to nothing, and the sum over all tills is the ledger's cash account whatever has started.
/// </summary>
internal sealed class TillService(
    PaymentsDbContext db,
    IClock clock,
    ITenantProfileQuery profiles,
    TillReader tills,
    ILedgerBalanceQuery ledger,
    IDataScope dataScope) : ITillService
{
    /// <summary>The ledger posts within seconds, and a refused posting is found whatever its age; this only bounds the search for the rest.</summary>
    private static readonly TimeSpan PostingWindow = TimeSpan.FromDays(7);

    internal static readonly Error TillUnknown = new("payments.till_not_found", "This till was not found.");

    public async Task<Result<TillList>> ListAsync(CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<TillList>(PaymentsService.TenantRequired);
        }

        var groups = await db.CashRows()
            .GroupBy(row => new { row.WarehouseId, row.Kind })
            .Select(group => new { group.Key.WarehouseId, group.Key.Kind, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        var sums = groups.ToLookup(group => group.WarehouseId, group => TillMoves.Sign(group.Kind) * group.Amount);
        var starts = (await db.StandingOpenings()
                .Where(row => row.Method == PaymentMethods.Cash)
                .Select(row => new { row.WarehouseId, row.Date })
                .ToListAsync(cancellationToken))
            .ToLookup(row => row.WarehouseId, row => (DateOnly?)row.Date);

        var shops = await tills.ListAsync([.. sums.Where(till => till.Key is not null).Select(till => till.Key!.Value)], cancellationToken);
        var scope = await dataScope.GetAsync(cancellationToken);
        var rows = shops
            .Where(shop => !scope.IsRestricted || scope.Allows(shop.Id))
            .OrderBy(shop => shop.Name, StringComparer.CurrentCulture)
            .Select(shop => View(shop.Id, shop.Name, shop.Active))
            .ToList();

        // Cash recorded without a shop is the whole company's. A company without a shop keeps all of its cash there.
        if (!scope.IsRestricted && (sums.Contains(null) || !shops.Any(shop => shop.Active)))
        {
            rows.Add(View(null, null, active: !shops.Any(shop => shop.Active)));
        }

        if (scope.IsRestricted)
        {
            return Result.Success(new TillList(rows, Total: null, BookBalance: null, profile.BaseCurrency.Code));
        }

        var book = await ledger.TurnoverAsync(PaymentMethods.Cash, null, null, cancellationToken);
        return Result.Success(new TillList(rows, rows.Sum(row => row.Balance), book.Debit - book.Credit, profile.BaseCurrency.Code));

        TillView View(Guid? id, string? name, bool active) =>
            new(id, name, active, starts[id].SingleOrDefault(), sums[id].Sum(), sums.Contains(id));
    }

    public async Task<Result<TillDay>> TodayAsync(TillChoice choice, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<TillDay>(PaymentsService.TenantRequired);
        }

        // A member limited to some shops asks for one of them: the cash of no shop and the sum of all are the whole company's.
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted && !(choice.WarehouseId is { } asked && scope.Allows(asked)))
        {
            return Result.Failure<TillDay>(PaymentsService.OutOfScope);
        }

        if (choice.WarehouseId is { } named && !(await tills.ListAsync([named], cancellationToken)).Any(shop => shop.Id == named))
        {
            return Result.Failure<TillDay>(TillUnknown);
        }

        var rows = db.CashRows();
        if (choice.WarehouseId is { } till)
        {
            rows = rows.Where(row => row.WarehouseId == till);
        }
        else if (choice.NoShop)
        {
            rows = rows.Where(row => row.WarehouseId == null);
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        var sums = await rows
            .GroupBy(row => new { row.Kind, Today = row.Date == today })
            .Select(group => new { group.Key.Kind, group.Key.Today, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        var waiting = await WaitingAsync(choice, cancellationToken);
        return Result.Success(new TillDay(
            today,
            sums.Where(sum => !sum.Today || sum.Kind == TillMoves.Opening).Sum(sum => TillMoves.Sign(sum.Kind) * sum.Amount),
            Of(TillMoves.Payment),
            Of(TillMoves.Refund),
            Of(TillMoves.AdvanceIn),
            Of(TillMoves.AdvanceBack),
            Of(TillMoves.Expense),
            Of(TillMoves.TransferIn) - Of(TillMoves.TransferOut),
            Of(TillMoves.OwnerIn) - Of(TillMoves.OwnerOut),
            Of(TillMoves.Supplier),
            sums.Sum(sum => TillMoves.Sign(sum.Kind) * sum.Amount),
            waiting.Count,
            waiting.Sum(),
            profile.BaseCurrency.Code));

        decimal Of(string kind) => sums.Where(sum => sum.Today && sum.Kind == kind).Sum(sum => sum.Amount);
    }

    /// <summary>What the cash rows the ledger has no entry for do to the till, one signed amount each.</summary>
    private async Task<List<decimal>> WaitingAsync(TillChoice choice, CancellationToken cancellationToken)
    {
        var since = clock.UtcNow - PostingWindow;
        var failed = new HashSet<Guid>();
        foreach (var type in SourceTypes)
        {
            failed.UnionWith(await ledger.FailedSourceIdsAsync(type, cancellationToken));
        }

        var payments = failed.Select(id => new PaymentId(id)).ToList();
        var refunds = failed.Select(id => new RefundId(id)).ToList();
        var spent = failed.Select(id => new MoneyOutId(id)).ToList();
        var advances = failed.Select(id => new OrderAdvanceId(id)).ToList();
        var openings = failed.Select(id => new MoneyOpeningId(id)).ToList();
        List<Candidate> rows =
        [
            .. (await db.Payments.AsNoTracking()
                    .Where(row => row.Method == PaymentMethods.Cash && (row.CreatedAt >= since || payments.Contains(row.Id)))
                    .ToListAsync(cancellationToken))
                .Select(row => new Candidate(
                    row.Id.Value,
                    row.ReversesPaymentId is null ? LedgerSourceTypes.Payment : LedgerSourceTypes.PaymentReversal,
                    row.PaymentDate,
                    row.WarehouseId,
                    row.Amount)),
            .. (await db.Refunds.AsNoTracking()
                    .Where(row => row.Method == PaymentMethods.Cash && (row.CreatedAt >= since || refunds.Contains(row.Id)))
                    .ToListAsync(cancellationToken))
                .Select(row => new Candidate(
                    row.Id.Value,
                    row.ReversesRefundId is null ? LedgerSourceTypes.Refund : LedgerSourceTypes.RefundReversal,
                    row.RefundDate,
                    row.WarehouseId,
                    -row.Amount)),
            .. (await db.MoneyOut.AsNoTracking()
                    .Where(row => row.Method == PaymentMethods.Cash && row.TargetMethod != PaymentMethods.Cash
                        && (row.CreatedAt >= since || spent.Contains(row.Id)))
                    .ToListAsync(cancellationToken))
                .Select(row => new Candidate(
                    row.Id.Value,
                    MoneyOutBooks.SourceType(row.Kind, row.ReversesId is not null),
                    row.Date,
                    row.WarehouseId,
                    row.Kind == MoneyOutKinds.OwnerIn ? row.Amount : -row.Amount)),
            .. (await db.MoneyOut.AsNoTracking()
                    .Where(row => row.Method != PaymentMethods.Cash && row.TargetMethod == PaymentMethods.Cash
                        && (row.CreatedAt >= since || spent.Contains(row.Id)))
                    .ToListAsync(cancellationToken))
                .Select(row => new Candidate(
                    row.Id.Value,
                    MoneyOutBooks.SourceType(row.Kind, row.ReversesId is not null),
                    row.Date,
                    row.TargetWarehouseId,
                    row.Amount)),
            .. (await db.OrderAdvances.AsNoTracking()
                    .Where(row => row.Method == PaymentMethods.Cash && (row.CreatedAt >= since || advances.Contains(row.Id)))
                    .ToListAsync(cancellationToken))
                .Select(row => new Candidate(
                    row.Id.Value,
                    row.ReversesId is not null ? LedgerSourceTypes.AdvanceReversal
                        : row.Kind == AdvanceKinds.Received ? LedgerSourceTypes.Advance
                        : LedgerSourceTypes.AdvanceRefund,
                    row.Date,
                    row.WarehouseId,
                    row.Kind == AdvanceKinds.Received ? row.Amount : -row.Amount)),
            .. (await db.MoneyOpenings.AsNoTracking()
                    .Where(row => row.Method == PaymentMethods.Cash && row.Amount != 0m && (row.CreatedAt >= since || openings.Contains(row.Id)))
                    .ToListAsync(cancellationToken))
                .Select(row => new Candidate(
                    row.Id.Value,
                    row.ReversesId is null ? LedgerSourceTypes.Opening : LedgerSourceTypes.OpeningReversal,
                    row.Date,
                    row.WarehouseId,
                    row.Amount)),
        ];

        var waiting = new List<decimal>();
        foreach (var type in rows
            .Where(row => choice.WarehouseId is { } till ? row.WarehouseId == till : !choice.NoShop || row.WarehouseId is null)
            .GroupBy(row => row.SourceType))
        {
            // Asked about these rows alone: the journal has no index by date, so a range of days reads all of it.
            var posted = await ledger.PostedAmongAsync([type.Key], [.. type.Select(row => row.Id)], null, cancellationToken);
            waiting.AddRange(type.Where(row => !posted.Contains(row.Id)).Select(row => row.Amount));
        }

        return waiting;
    }

    /// <summary>What a cash row can be posted as.</summary>
    private static readonly string[] SourceTypes =
    [
        LedgerSourceTypes.Payment,
        LedgerSourceTypes.PaymentReversal,
        LedgerSourceTypes.Refund,
        LedgerSourceTypes.RefundReversal,
        LedgerSourceTypes.Expense,
        LedgerSourceTypes.ExpenseReversal,
        LedgerSourceTypes.Transfer,
        LedgerSourceTypes.TransferReversal,
        LedgerSourceTypes.OwnerMoney,
        LedgerSourceTypes.OwnerMoneyReversal,
        LedgerSourceTypes.SupplierPayment,
        LedgerSourceTypes.SupplierPaymentReversal,
        LedgerSourceTypes.Advance,
        LedgerSourceTypes.AdvanceRefund,
        LedgerSourceTypes.AdvanceReversal,
        LedgerSourceTypes.Opening,
        LedgerSourceTypes.OpeningReversal,
    ];

    private sealed record Candidate(Guid Id, string SourceType, DateOnly Date, Guid? WarehouseId, decimal Amount);
}
