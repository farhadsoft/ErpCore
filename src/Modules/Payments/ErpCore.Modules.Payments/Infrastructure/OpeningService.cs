using System.Globalization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Sets the start date and writes the opening figures. Each write holds the company's closing date lock alone: it decides from every
/// money row and goods receipt already written, so none may be in flight, and two figures for one till cannot both be the first.
/// </summary>
internal sealed class OpeningService(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IMoneyStartQuery companyStart,
    IGoodsReceiptDates receipts,
    TillReader tills,
    ILedgerBalanceQuery ledger,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency) : IOpeningService
{
    private static readonly Error NotFound = new("payments.opening_not_found", "This record was not found.");

    private static readonly Error MethodInvalid = new(
        "payments.method_invalid",
        $"The method of an opening figure is one of: {string.Join(", ", PaymentMethods.OfOpenings)}.");

    private static readonly Error AmountInvalid = new(
        "payments.amount_invalid",
        "An opening figure is zero or more, with at most two decimals.");

    private static readonly Error Exists = new("payments.opening_exists", "Already entered. To change it, reverse it.");

    private static readonly Error StartMissing = new(
        "payments.start_date_missing",
        "Set the company's start date first.");

    private static readonly Error StartInUse = new(
        "payments.start_date_in_use",
        "Opening money, old debts or old advances of customers, or opening debts to suppliers rely on this date. Reverse them first.");

    private static readonly Error NotInTheBooks = new(
        "payments.original_not_booked",
        "This figure is not in the books yet. Reverse it once it is.");

    public async Task<Result<OpeningsView>> ReadAsync(CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<OpeningsView>(PaymentsService.TenantRequired);
        }

        var rows = await db.MoneyOpenings.AsNoTracking().ToListAsync(cancellationToken);
        var undone = rows.Where(row => row.ReversesId is not null).ToDictionary(row => row.ReversesId!.Value, row => row.Id.Value);
        var posted = new HashSet<Guid>();
        var failed = new HashSet<Guid>();
        foreach (var type in new[] { LedgerSourceTypes.Opening, LedgerSourceTypes.OpeningReversal })
        {
            posted.UnionWith(await ledger.PostedSourceIdsAsync(type, null, null, cancellationToken));
            failed.UnionWith(await ledger.FailedSourceIdsAsync(type, cancellationToken));
        }

        return Result.Success(new OpeningsView(
            await companyStart.CompanyStartAsync(cancellationToken),
            profile.BaseCurrency.Code,
            [
                .. rows.OrderByDescending(row => row.CreatedAt)
                    .ThenByDescending(row => row.Id)
                    .Select(row => View(
                        row,
                        row.Amount == 0m || posted.Contains(row.Id.Value) ? BookStates.Posted
                            : failed.Contains(row.Id.Value) ? BookStates.Failed
                            : BookStates.Pending,
                        undone.TryGetValue(row.Id, out var by) ? by : null)),
            ]));
    }

    public async Task<Result<DateOnly>> SetStartAsync(string? date, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<DateOnly>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<DateOnly>(PaymentsService.ActorRequired);
        }

        if (!PaymentsService.TryParseDate(date, out var start))
        {
            return Result.Failure<DateOnly>(PaymentsService.DateInvalid);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Not a dated document, so the closed period has no say; the lock is taken for what it keeps out.
        _ = await closingDate.LockExclusiveAsync(transaction.GetDbTransaction(), cancellationToken);
        if (FutureDate(start, profile) is { } future)
        {
            return Result.Failure<DateOnly>(future);
        }

        var row = await db.MoneyStarts.SingleOrDefaultAsync(cancellationToken);
        if (row?.StartDate == start)
        {
            return Result.Success(start);
        }

        // The bank and the cash of no shop are dated the company's day; a till only not before it.
        // An old debt or advance of a customer and an opening debt to a supplier are dated the company's day itself, so they hold the date in both directions.
        if (await db.StandingOpenings().AnyAsync(opening => opening.WarehouseId == null || opening.Date < start, cancellationToken)
            || await db.StandingDebts().AnyAsync(cancellationToken)
            || await db.StandingOpeningAdvances().AnyAsync(cancellationToken)
            || await db.StandingSupplierDebts().AnyAsync(cancellationToken))
        {
            return Result.Failure<DateOnly>(StartInUse);
        }

        var money = await db.StandingBefore(start)
            .Where(earlier => earlier.Method != PaymentMethods.Cash || earlier.WarehouseId == null)
            .MinAsync(earlier => (DateOnly?)earlier.Date, cancellationToken);
        var goods = await receipts.EarliestBeforeAsync(start, cancellationToken);
        if (money is not null || goods is not null)
        {
            return Result.Failure<DateOnly>(EarlierRows(
                money is null || goods < money ? goods!.Value : money.Value,
                "Bank or card money, or a goods receipt, is already recorded on"));
        }

        if (row is null)
        {
            db.MoneyStarts.Add(CompanyMoneyStart.Create(tenantId, start, clock.UtcNow, actor));
        }
        else
        {
            row.Move(start, clock.UtcNow, actor);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(start);
    }

    public async Task<Result<OpeningView>> RecordAsync(OpeningInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<OpeningView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<OpeningView>(PaymentsService.ActorRequired);
        }

        if (input.Method is not { } method || !PaymentMethods.OfOpenings.Contains(method))
        {
            return Result.Failure<OpeningView>(MethodInvalid);
        }

        if (input.Amount != 0m && !PaymentsService.IsAmount(input.Amount))
        {
            return Result.Failure<OpeningView>(AmountInvalid);
        }

        DateOnly? asked = null;
        if (input.Date is not null)
        {
            if (!PaymentsService.TryParseDate(input.Date, out var parsed))
            {
                return Result.Failure<OpeningView>(PaymentsService.DateInvalid);
            }

            asked = parsed;
        }

        // An active warehouse, or none at all for the bank and for a company that has no shop.
        var till = await tills.ResolveAsync(method, input.WarehouseId, documentShop: null, cancellationToken);
        if (till.IsFailure)
        {
            return Result.Failure<OpeningView>(till.Error!);
        }

        (Guid Id, string Name)? shop = till.Value is { } warehouse ? (warehouse, await tills.NameAsync(warehouse, cancellationToken)) : null;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockExclusiveAsync(transaction.GetDbTransaction(), cancellationToken);
        if (await companyStart.CompanyStartAsync(cancellationToken) is not { } start)
        {
            return Result.Failure<OpeningView>(StartMissing);
        }

        // Only a shop's till starts on a day of its own.
        if (shop is not null && asked is null)
        {
            return Result.Failure<OpeningView>(PaymentsService.DateInvalid);
        }

        var date = asked ?? start;
        if (FutureDate(date, profile) is { } future)
        {
            return Result.Failure<OpeningView>(future);
        }

        if (date < start || (shop is null && date != start))
        {
            return Result.Failure<OpeningView>(OnDate(
                "payments.opening_date_invalid",
                shop is null
                    ? $"This figure is the one of the company's start date, {start:yyyy-MM-dd}."
                    : $"A till cannot start before the company does, on {start:yyyy-MM-dd}."));
        }

        if (ClosedPeriod.Refusal(date, closing, "/date") is { } closed)
        {
            return Result.Failure<OpeningView>(closed);
        }

        var warehouseId = shop?.Id;
        if (await db.StandingOpenings().AnyAsync(row => row.Method == method && row.WarehouseId == warehouseId, cancellationToken))
        {
            return Result.Failure<OpeningView>(Exists);
        }

        // For the bank and the cash of no shop the company's date has made sure of it.
        if (shop is not null
            && await db.StandingBefore(date)
                .Where(row => row.Method == PaymentMethods.Cash && row.WarehouseId == warehouseId)
                .MinAsync(row => (DateOnly?)row.Date, cancellationToken) is { } earliest)
        {
            // No day of this till would do: it cannot start before the company either.
            if (earliest < start)
            {
                return Result.Failure<OpeningView>(EarlierThanCompany(earliest, start));
            }

            return Result.Failure<OpeningView>(EarlierRows(earliest, "Cash of this till is already recorded on"));
        }

        var amount = new Money(input.Amount, profile.BaseCurrency);
        var opening = MoneyOpening.Record(tenantId, method, shop, date, amount, clock.UtcNow, actor);
        if (opening.Amount != 0m)
        {
            await outbox.PublishAsync(new OpeningMoneyRecorded(opening.Id.Value, tenantId, date, method, amount, actor));
        }

        return await CommitAsync(opening, cancellationToken);
    }

    public async Task<Result<OpeningView>> ReverseAsync(Guid id, string? reason, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<OpeningView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<OpeningView>(PaymentsService.ActorRequired);
        }

        if (PaymentsService.Reason(reason) is not { } why)
        {
            return Result.Failure<OpeningView>(PaymentsService.ReasonInvalid);
        }

        // The row never changes, so what is read here is still true under the lock.
        var rowId = new MoneyOpeningId(id);
        var original = await db.MoneyOpenings.AsNoTracking().SingleOrDefaultAsync(row => row.Id == rowId, cancellationToken);
        if (original is null)
        {
            return Result.Failure<OpeningView>(NotFound);
        }

        if (original.ReversesId is not null)
        {
            return Result.Failure<OpeningView>(PaymentsService.NotReversible);
        }

        // As for an expense: the ledger mirrors the lines it stored. A figure of zero has none and needs none.
        if (original.Amount != 0m
            && !(await ledger.PostedSourceIdsAsync(LedgerSourceTypes.Opening, original.Date, original.Date, cancellationToken)).Contains(id))
        {
            return Result.Failure<OpeningView>(NotInTheBooks);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Dated the original's day whatever today is, so in a closed period the administrator opens the period first.
        var closing = await closingDate.LockExclusiveAsync(transaction.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(original.Date, closing) is { } closed)
        {
            return Result.Failure<OpeningView>(closed);
        }

        if (await db.MoneyOpenings.AnyAsync(row => row.ReversesId == rowId, cancellationToken))
        {
            return Result.Failure<OpeningView>(PaymentsService.AlreadyReversed);
        }

        var reversal = original.Reverse(why, clock.UtcNow, actor);
        if (original.Amount != 0m)
        {
            await outbox.PublishAsync(new OpeningMoneyReversed(
                reversal.Id.Value,
                tenantId,
                original.Id.Value,
                reversal.Date,
                original.Method,
                new Money(original.Amount, new Currency(original.Currency)),
                actor));
        }

        return await CommitAsync(reversal, cancellationToken);
    }

    private Error? FutureDate(DateOnly date, TenantProfile profile)
    {
        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        return date > today ? OnDate("payments.date_future", $"The date {date:yyyy-MM-dd} is after today ({today:yyyy-MM-dd}).") : null;
    }

    private static Error OnDate(string code, string message) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { ["/date"] = [message] });

    private static Error EarlierRows(DateOnly earliest, string what) => new(
        "payments.start_has_earlier_rows",
        $"{what} {earliest:yyyy-MM-dd}. Start on that day or before it.",
        Fields: null,
        new Dictionary<string, object?> { ["earliest"] = earliest.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });

    private static Error EarlierThanCompany(DateOnly earliest, DateOnly start) => new(
        "payments.till_earlier_than_company",
        $"Cash of this till is already recorded on {earliest:yyyy-MM-dd}, before the company's start date {start:yyyy-MM-dd}. Undo the cash of {earliest:yyyy-MM-dd} first, with a date before the day the till starts.",
        Fields: null,
        new Dictionary<string, object?> { ["earliest"] = earliest.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });

    private async Task<Result<OpeningView>> CommitAsync(MoneyOpening row, CancellationToken cancellationToken)
    {
        db.MoneyOpenings.Add(row);
        var view = View(row, row.Amount == 0m ? BookStates.Posted : BookStates.Pending, reversedBy: null);

        // As for an expense: the answer's key, the row and the envelope commit together.
        await idempotency.RecordAsync(db, view);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    private static OpeningView View(MoneyOpening row, string books, Guid? reversedBy) => new(
        row.Id.Value,
        row.Method,
        row.WarehouseId,
        row.WarehouseName,
        row.Date,
        row.Amount,
        row.Currency,
        row.ReversesId?.Value,
        reversedBy,
        row.Reason,
        books,
        row.CreatedAt,
        row.CreatedBy);
}
