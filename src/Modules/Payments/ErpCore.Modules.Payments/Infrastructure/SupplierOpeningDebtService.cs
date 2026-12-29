using System.Globalization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Writes and takes back what the company owed its suppliers on its start date. A save holds the closing date lock shared, so the start
/// date cannot move under it (a move holds that lock alone), then the lock of each supplier. That lock, and no index, keeps one standing
/// figure per supplier.
/// </summary>
internal sealed class SupplierOpeningDebtService(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IMoneyStartQuery companyStart,
    IVatStatusQuery vat,
    IPartyQuery parties,
    SupplierDebtReader debts,
    ISupplierOpeningReadiness chart,
    ILedgerBalanceQuery ledger,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency) : ISupplierOpeningDebtService
{
    public const int MaxLines = 100;

    private static readonly Error StartMissing = new("payments.start_date_missing", "Set the company's start date first.");

    private static readonly Error LinesInvalid = new(
        "payments.supplier_debt_lines_invalid", $"Save the debts to 1 to {MaxLines} suppliers at once.");

    private static readonly Error NotFound = new("payments.supplier_debt_not_found", "This opening debt was not found.");

    private static readonly Error PaidAlready = new(
        "payments.supplier_debt_paid", "A payment to this supplier went to this debt. Undo the payment first.");

    private static readonly Error NotInTheBooks = new(
        "payments.original_not_booked", "This debt is not in the books yet. If its posting failed, retry it first.");

    public async Task<Result<IReadOnlyList<SupplierOpeningDebtView>>> ListAsync(CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is null)
        {
            return Result.Failure<IReadOnlyList<SupplierOpeningDebtView>>(PaymentsService.TenantRequired);
        }

        var rows = await db.StandingSupplierDebts().OrderBy(debt => debt.Id).ToListAsync(cancellationToken);
        var names = await parties.GetNamesAsync([.. rows.Select(debt => debt.SupplierId)], cancellationToken);
        var posted = await ledger.PostedSourceIdsAsync(LedgerSourceTypes.OpeningPayable, null, null, cancellationToken);
        var failed = await ledger.FailedSourceIdsAsync(LedgerSourceTypes.OpeningPayable, cancellationToken);
        return Result.Success<IReadOnlyList<SupplierOpeningDebtView>>(
        [
            .. rows.Select(debt => View(
                debt,
                names.GetValueOrDefault(debt.SupplierId, debt.SupplierId.ToString()),
                posted.Contains(debt.Id.Value) ? BookStates.Posted
                    : failed.Contains(debt.Id.Value) ? BookStates.Failed
                    : BookStates.Pending)),
        ]);
    }

    public async Task<Result<SupplierOpeningDebtsSaved>> RecordAsync(
        IReadOnlyList<SupplierOpeningDebtLine> lines, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Refuse(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Refuse(PaymentsService.ActorRequired);
        }

        if (lines.Count is < 1 or > MaxLines)
        {
            return Refuse(LinesInvalid);
        }

        // Every wrong line is found before the save is refused, so one answer names them all (decision 174).
        var faults = new LineFaults();
        for (var index = 0; index < lines.Count; index++)
        {
            if (!PaymentsService.IsAmount(lines[index].Amount))
            {
                faults.Add(index, "amount", PaymentsService.AmountInvalid.Code, PaymentsService.AmountInvalid.Message);
            }
        }

        if (await chart.CheckAsync(cancellationToken) is { IsFailure: true } unready)
        {
            return Refuse(unready.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (await companyStart.CompanyStartAsync(cancellationToken) is not { } start)
        {
            return Refuse(StartMissing);
        }

        if (Closed(start, closing) is { } closed)
        {
            return Refuse(closed);
        }

        if (await vat.IsPayerOnAsync(start, cancellationToken)
            || await vat.IsPayerOnAsync(CompanyTime.Today(clock.UtcNow, profile.TimeZone), cancellationToken))
        {
            return Refuse(SupplierPaymentService.VatPayer);
        }

        // In one order for every save, so two that share suppliers cannot wait for each other.
        var suppliers = lines.Select(line => line.SupplierId).Distinct().Order().ToList();
        foreach (var supplier in suppliers)
        {
            await debts.LockAsync(tenantId, supplier, cancellationToken);
        }

        var written = (await db.StandingSupplierDebts()
                .Where(debt => suppliers.Contains(debt.SupplierId))
                .Select(debt => debt.SupplierId)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var names = new string[lines.Count];
        for (var index = 0; index < lines.Count; index++)
        {
            var supplier = lines[index].SupplierId;
            var party = await parties.GetAsync(supplier, cancellationToken);
            if (party is null)
            {
                faults.Add(index, "supplierId", SupplierPaymentService.SupplierNotFound.Code, SupplierPaymentService.SupplierNotFound.Message);
            }
            else if (!party.IsSupplier || !party.IsActive)
            {
                faults.Add(index, "supplierId", "payments.supplier_not_allowed", "Choose a supplier in use.");
            }
            else if (!written.Add(supplier))
            {
                faults.Add(
                    index, "supplierId", "payments.supplier_debt_exists", "An opening debt to this supplier is already written. Undo it first.");
            }
            else
            {
                names[index] = party.Name;
            }
        }

        if (faults.Any)
        {
            return Refuse(faults.Refusal());
        }

        var rows = new List<SupplierOpeningDebtView>(lines.Count);
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var amount = new Money(line.Amount, profile.BaseCurrency);
            var debt = SupplierOpeningDebt.Record(tenantId, line.SupplierId, amount, start, clock.UtcNow, actor);
            db.SupplierOpeningDebts.Add(debt);
            await outbox.PublishAsync(new SupplierOpeningDebtRecorded(debt.Id.Value, tenantId, debt.SupplierId, start, amount, actor));
            rows.Add(View(debt, names[index], BookStates.Pending));
        }

        var saved = new SupplierOpeningDebtsSaved(rows);

        // The answer's key, the rows and the envelopes commit together.
        await idempotency.RecordAsync(db, saved);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(saved);
    }

    public async Task<Result<SupplierOpeningDebtView>> ReverseAsync(Guid id, string? reason, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<SupplierOpeningDebtView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<SupplierOpeningDebtView>(PaymentsService.ActorRequired);
        }

        if (PaymentsService.Reason(reason) is not { } why)
        {
            return Result.Failure<SupplierOpeningDebtView>(PaymentsService.ReasonInvalid);
        }

        // The row never changes, so what is read here is still true under the lock.
        var rowId = new SupplierOpeningDebtId(id);
        var original = await db.SupplierOpeningDebts.AsNoTracking().SingleOrDefaultAsync(row => row.Id == rowId, cancellationToken);
        if (original is null)
        {
            return Result.Failure<SupplierOpeningDebtView>(NotFound);
        }

        if (original.ReversesDebtId is not null)
        {
            return Result.Failure<SupplierOpeningDebtView>(PaymentsService.NotReversible);
        }

        // The ledger mirrors the lines it stored, so there is nothing to take back before it has them.
        if (!(await ledger.PostedSourceIdsAsync(
                LedgerSourceTypes.OpeningPayable, original.EntryDate, original.EntryDate, cancellationToken)).Contains(id))
        {
            return Result.Failure<SupplierOpeningDebtView>(NotInTheBooks);
        }

        var names = await parties.GetNamesAsync([original.SupplierId], cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

        // Dated the debt's own day whatever today is, so in a closed period the closing date moves back first.
        if (Closed(original.EntryDate, closing) is { } closed)
        {
            return Result.Failure<SupplierOpeningDebtView>(closed);
        }

        await debts.LockAsync(tenantId, original.SupplierId, cancellationToken);
        if (await db.SupplierOpeningDebts.AnyAsync(row => row.ReversesDebtId == rowId, cancellationToken))
        {
            return Result.Failure<SupplierOpeningDebtView>(PaymentsService.AlreadyReversed);
        }

        // What went to this debt counts, not whether the rest of the account would cover it: payments close it before any receipt.
        var account = await debts.ReadAsync(original.SupplierId, cancellationToken);
        if (account.Parts().Any(part => part.Debt.Id == id && part.Paid > 0m))
        {
            return Result.Failure<SupplierOpeningDebtView>(PaidAlready);
        }

        var reversal = original.Reverse(why, clock.UtcNow, actor);
        db.SupplierOpeningDebts.Add(reversal);
        await outbox.PublishAsync(new SupplierOpeningDebtReversed(
            reversal.Id.Value,
            tenantId,
            id,
            reversal.EntryDate,
            new Money(original.Amount, new Currency(original.Currency)),
            actor));

        var view = View(reversal, names.GetValueOrDefault(original.SupplierId, original.SupplierId.ToString()), BookStates.Pending);
        await idempotency.RecordAsync(db, view);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    /// <summary>
    /// The closed period's own refusal, with its code and data; only the words differ, because no other date can be chosen for this debt.
    /// </summary>
    private static Error? Closed(DateOnly entryDate, LockedClosingDate closing) =>
        ClosedPeriod.Refusal(entryDate, closing) is not { } refusal
            ? null
            : refusal with
            {
                Message = $"The books are closed until {Text(closing.Until!.Value)}, and opening debts are dated the start date, "
                    + $"{Text(entryDate)}. Move the closing date back first, then close the period again.",
            };

    private static SupplierOpeningDebtView View(SupplierOpeningDebt debt, string supplierName, string books) => new(
        debt.Id.Value,
        debt.SupplierId,
        supplierName,
        debt.EntryDate,
        debt.Amount,
        debt.Currency,
        debt.ReversesDebtId?.Value,
        books);

    private static Result<SupplierOpeningDebtsSaved> Refuse(Error error) => Result.Failure<SupplierOpeningDebtsSaved>(error);

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
