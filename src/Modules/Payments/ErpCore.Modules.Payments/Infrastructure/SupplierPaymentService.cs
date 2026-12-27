using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Numbering.Contracts;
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
/// Shows whom the company owes and pays them. A payment works as in <see cref="MoneyMoveService"/>, and reads the debt under the
/// supplier's lock, so two payments cannot both take the last of it. Only a company that is not a VAT payer: a payer's receipts are
/// owed with the VAT, which they do not carry.
/// </summary>
internal sealed class SupplierPaymentService(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IVatStatusQuery vat,
    IPartyQuery parties,
    SupplierDebtReader debts,
    TillReader tills,
    StartDates startDates,
    IEmployeeDirectory employees,
    INumberSeriesService numbers,
    ILedgerBalanceQuery ledger,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IDataScope dataScope) : ISupplierPaymentService
{
    /// <summary>The number series of payments to suppliers, from the Azerbaijani "təchizatçı ödənişi": TO/2026/0001.</summary>
    internal const string Series = "TO";

    internal static readonly Error VatPayer = new(
        "payments.supplier_debts_vat_payer",
        "Debts to suppliers are kept only for companies that are not VAT payers, for now.");

    internal static readonly Error SupplierNotFound = new("payments.supplier_not_found", "This supplier was not found.");

    private static readonly Error MethodInvalid = new(
        "payments.method_invalid",
        $"A supplier is paid by one of: {string.Join(", ", PaymentMethods.OfMoves)}.");

    private static readonly Error NotFound = new("payments.supplier_payment_not_found", "This payment was not found.");

    private static readonly Error NotInTheBooks = new(
        "payments.original_not_booked",
        "This payment is not in the books yet. Undo it once it is.");

    public async Task<Result<PayablesView>> PayablesAsync(CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<PayablesView>(PaymentsService.TenantRequired);
        }

        if (await vat.IsPayerOnAsync(Today(profile), cancellationToken))
        {
            return Result.Failure<PayablesView>(VatPayer);
        }

        var accounts = (await debts.ReadAllAsync(supplierId: null, cancellationToken)).Where(account => account.Owed != 0m).ToList();
        var names = await parties.GetNamesAsync([.. accounts.Select(account => account.SupplierId).OfType<Guid>()], cancellationToken);
        var rows = accounts
            .Select(account =>
            {
                var open = Open(account);
                return new PayableRow(
                    account.SupplierId,
                    account.SupplierId is { } id ? names.GetValueOrDefault(id, account.Name ?? id.ToString()) : null,
                    open.Count(debt => debt.Kind == OpenDebtKinds.Receipt),
                    Since(open),
                    account.Owed);
            })
            .OrderBy(row => row.SupplierId is null)
            .ThenBy(row => row.Since)
            .ThenBy(row => row.SupplierId)
            .ToList();
        return Result.Success(new PayablesView(
            rows.Sum(row => row.Owed), rows.Count(row => row.SupplierId is not null), rows, profile.BaseCurrency.Code));
    }

    public async Task<Result<PayableDetails>> PayableAsync(Guid supplierId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<PayableDetails>(PaymentsService.TenantRequired);
        }

        if (await vat.IsPayerOnAsync(Today(profile), cancellationToken))
        {
            return Result.Failure<PayableDetails>(VatPayer);
        }

        if (await parties.GetAsync(supplierId, cancellationToken) is not { } supplier)
        {
            return Result.Failure<PayableDetails>(SupplierNotFound);
        }

        var account = await debts.ReadAsync(supplierId, cancellationToken);
        var open = Open(account);
        return Result.Success(new PayableDetails(
            supplierId, supplier.Name, account.Owed, Since(open), open, profile.BaseCurrency.Code));
    }

    public async Task<Result<SupplierPaymentView>> PayAsync(SupplierPaymentInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Refuse(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Refuse(PaymentsService.ActorRequired);
        }

        if (input.Method is not { } method || !PaymentMethods.OfMoves.Contains(method))
        {
            return Refuse(MethodInvalid);
        }

        if (!PaymentsService.TryParseDate(input.Date, out var date))
        {
            return Refuse(PaymentsService.DateInvalid);
        }

        if (!PaymentsService.IsAmount(input.Amount))
        {
            return Refuse(PaymentsService.AmountInvalid);
        }

        var note = string.IsNullOrWhiteSpace(input.Comment) ? null : input.Comment.Trim();
        if (ExpenseService.CommentRefusal(note) is { } badNote)
        {
            return Refuse(badNote);
        }

        // Whoever is owed can be paid, a supplier the company no longer buys from as well.
        if (await parties.GetAsync(input.SupplierId, cancellationToken) is not { } supplier)
        {
            return Refuse(SupplierNotFound);
        }

        var till = await tills.ResolveAsync(method, input.WarehouseId, documentShop: null, cancellationToken);
        if (till.IsFailure)
        {
            return Refuse(till.Error!);
        }

        (Guid Id, string Name)? shop = till.Value is { } id ? (id, await tills.NameAsync(id, cancellationToken)) : null;

        // Last before the transaction: a first use writes the user's own employee on Identity's connection.
        var employee = await EmployeeStamp.ResolveAsync(employees, input.EmployeeId, cancellationToken);
        if (employee.IsFailure)
        {
            return Refuse(employee.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var dbTransaction = transaction.GetDbTransaction();

        // The company row first, as everywhere; the supplier second.
        var closing = await closingDate.LockAsync(dbTransaction, cancellationToken);
        if (ClosedPeriod.Refusal(date, closing, "/date") is { } closed)
        {
            return Refuse(closed);
        }

        if (await startDates.RefusalAsync(method, shop?.Id, date, "/date", cancellationToken) is { } early)
        {
            return Refuse(early);
        }

        var today = Today(profile);
        if (date > today)
        {
            return Refuse(new Error("payments.date_future", $"The date {Text(date)} is after today ({Text(today)})."));
        }

        if (await vat.IsPayerOnAsync(date, cancellationToken) || await vat.IsPayerOnAsync(today, cancellationToken))
        {
            return Refuse(VatPayer);
        }

        await debts.LockAsync(tenantId, input.SupplierId, cancellationToken);
        if (DebtRefusal(await debts.ReadAsync(input.SupplierId, cancellationToken), input, date) is { } refused)
        {
            return Refuse(refused);
        }

        var ensured = await numbers.EnsureAsync(Series, Series, date.Year, dbTransaction, cancellationToken);
        if (ensured.IsFailure)
        {
            return Refuse(ensured.Error!);
        }

        var number = await numbers.NextAsync(Series, date.Year, dbTransaction, cancellationToken);
        if (number.IsFailure)
        {
            return Refuse(number.Error!);
        }

        var amount = new Money(input.Amount, profile.BaseCurrency);
        var row = MoneyOut.ToSupplier(
            new MoveHeader(tenantId, number.Value, date, amount, (employee.Value.Id, employee.Value.Name), note, clock.UtcNow, actor),
            (supplier.Id, supplier.Name),
            method,
            shop);
        db.MoneyOut.Add(row);
        await outbox.PublishAsync(new SupplierPaid(row.Id.Value, tenantId, supplier.Id, row.Number, date, method, amount, actor));
        return await CommitAsync(row, cancellationToken);
    }

    public async Task<Result<SupplierPaymentView>> ReverseAsync(ReversalInput input, CancellationToken cancellationToken)
    {
        var accepted = PaymentsService.Accept(tenant, input);
        if (accepted.IsFailure)
        {
            return Refuse(accepted.Error!);
        }

        var undo = accepted.Value;

        // The row never changes, so what is read here is still true under the lock.
        var id = new MoneyOutId(input.Id);
        var original = await db.MoneyOut.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == id && row.Kind == MoneyOutKinds.Supplier, cancellationToken);
        if (original?.SupplierId is not { } supplierId)
        {
            return Refuse(NotFound);
        }

        if (original.ReversesId is not null)
        {
            return Refuse(PaymentsService.NotReversible);
        }

        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Refuse(PaymentsService.TenantRequired);
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        if (PaymentsService.ReversalDateError(undo.Date, original.Date, Today(profile), scope) is { } refused)
        {
            return Refuse(refused);
        }

        // The ledger mirrors the lines it stored, so there have to be some. Once posted, always posted.
        if (!(await ledger.PostedSourceIdsAsync(LedgerSourceTypes.SupplierPayment, original.Date, original.Date, cancellationToken))
            .Contains(input.Id))
        {
            return Refuse(NotInTheBooks);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(undo.Date, closing, "/date") is { } closed)
        {
            return Refuse(closed);
        }

        await debts.LockAsync(undo.TenantId, supplierId, cancellationToken);
        if (await db.MoneyOut.AnyAsync(row => row.ReversesId == id, cancellationToken))
        {
            return Refuse(PaymentsService.AlreadyReversed);
        }

        var reversal = original.Reverse(undo.Date, undo.Reason, clock.UtcNow, undo.Actor);
        db.MoneyOut.Add(reversal);
        await outbox.PublishAsync(new SupplierPaymentReversed(
            reversal.Id.Value,
            undo.TenantId,
            input.Id,
            supplierId,
            undo.Date,
            original.Method,
            new Money(original.Amount, new Currency(original.Currency)),
            undo.Actor));
        return await CommitAsync(reversal, cancellationToken);
    }

    public async Task<Result<IReadOnlyList<SupplierPaymentView>>> ListAsync(
        SupplierPaymentFilter filter, CancellationToken cancellationToken)
    {
        var payments = db.MoneyOut.AsNoTracking().Where(row => row.Kind == MoneyOutKinds.Supplier
            && (filter.From == null || row.Date >= filter.From)
            && (filter.To == null || row.Date <= filter.To)
            && (filter.SupplierId == null || row.SupplierId == filter.SupplierId));
        var rows = await payments.ToListAsync(cancellationToken);

        // Joined to the whole table and not to the filtered rows: an undo dated outside the period still marks its row.
        var undone = await payments
            .Join(
                db.MoneyOut.AsNoTracking(),
                row => (MoneyOutId?)row.Id,
                reversal => reversal.ReversesId,
                (row, reversal) => new { row.Id, ReversedBy = reversal.Id })
            .ToDictionaryAsync(pair => pair.Id, pair => pair.ReversedBy.Value, cancellationToken);

        var posted = new HashSet<Guid>();
        var failed = new HashSet<Guid>();
        foreach (var type in new[] { LedgerSourceTypes.SupplierPayment, LedgerSourceTypes.SupplierPaymentReversal })
        {
            posted.UnionWith(await ledger.PostedSourceIdsAsync(type, filter.From, filter.To, cancellationToken));
            failed.UnionWith(await ledger.FailedSourceIdsAsync(type, cancellationToken));
        }

        return Result.Success<IReadOnlyList<SupplierPaymentView>>(
        [
            .. rows.OrderByDescending(row => row.Date)
                .ThenByDescending(row => row.CreatedAt)
                .ThenBy(row => row.Id)
                .Select(row => View(
                    row,
                    posted.Contains(row.Id.Value) ? BookStates.Posted
                        : failed.Contains(row.Id.Value) ? BookStates.Failed
                        : BookStates.Pending,
                    undone.TryGetValue(row.Id, out var by) ? by : null)),
        ]);
    }

    /// <summary>
    /// Why this much cannot be paid on this day. The debt has to be the one the user saw, and the payment not above what is owed now nor
    /// above what was owed on its date or on the day of a later payment: goods received later were not owed for yet.
    /// </summary>
    private static Error? DebtRefusal(SupplierAccount account, SupplierPaymentInput input, DateOnly date)
    {
        var owed = account.Owed;
        if (owed != input.Owed)
        {
            return new Error(
                "payments.debt_changed",
                $"The debt to this supplier is now {Text(owed)}. Check it and pay again.",
                Extensions: new Dictionary<string, object?> { ["owed"] = Text(owed) });
        }

        var (day, then) = account.LeastOwedFrom(date);
        var most = Math.Max(0m, Math.Min(owed, then));
        if (input.Amount <= most)
        {
            return null;
        }

        var extensions = new Dictionary<string, object?> { ["most"] = Text(most) };
        if (then >= owed)
        {
            return new Error("payments.exceeds_outstanding", $"This supplier is owed {Text(most)}.", Extensions: extensions);
        }

        extensions["date"] = Text(day);
        return new Error("payments.exceeds_outstanding", $"On {Text(day)} this supplier was owed {Text(most)}.", Extensions: extensions);
    }

    private static List<OpenDebtView> Open(SupplierAccount account) =>
    [
        .. account.Parts()
            .Where(part => part.Paid < part.Debt.Amount)
            .Select(part => new OpenDebtView(
                part.Debt.Kind,
                part.Debt.Id,
                part.Debt.Number,
                part.Debt.Date,
                part.Debt.WarehouseId,
                part.Debt.WarehouseName,
                part.Debt.Amount,
                part.Paid,
                part.Debt.Amount - part.Paid)),
    ];

    private static DateOnly? Since(List<OpenDebtView> open) => open.Count == 0 ? null : open.Min(debt => debt.Date);

    private async Task<Result<SupplierPaymentView>> CommitAsync(MoneyOut row, CancellationToken cancellationToken)
    {
        // The ledger has not seen the row yet: it posts from the event this transaction carries.
        var view = View(row, BookStates.Pending, reversedBy: null);

        // The request's answer joins this transaction, so the row and the key that remembers it commit together.
        await idempotency.RecordAsync(db, view);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    private static SupplierPaymentView View(MoneyOut row, string books, Guid? reversedBy) => new(
        MoneyMoveService.Details(row, books, reversedBy),
        row.SupplierId!.Value,
        row.SupplierName!,
        new MoneyPlace(row.Method, row.WarehouseId, row.WarehouseName));

    private DateOnly Today(TenantProfile profile) => CompanyTime.Today(clock.UtcNow, profile.TimeZone);

    private static Result<SupplierPaymentView> Refuse(Error error) => Result.Failure<SupplierPaymentView>(error);

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Text(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
