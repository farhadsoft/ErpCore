using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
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
/// One customer's debt: the open invoices of every shop and the debts from before the program. A payment of it is split over them
/// oldest first and written as an ordinary payment of each, all in one transaction. A member limited to some shops takes the invoices
/// of those shops and the old debts; of the others that member learns the sum only.
/// </summary>
internal sealed class CustomerDebtService(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ISalesInvoiceQuery invoices,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    ReceivableQuery receivables,
    TillReader tills,
    StartDates startDates,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IDataScope dataScope,
    IEmployeeDirectory employees,
    ITenantAccessResolver access,
    TenantContext caller,
    IPartyQuery parties) : ICustomerDebtService
{
    /// <summary>The kind of a row that is an old debt, beside the sales documents' own kinds.</summary>
    private const string OpeningDebt = "opening_debt";

    private static readonly Error CustomerNotFound = new("payments.customer_not_found", "This customer was not found.");

    private static readonly Error BankNotHere = Field(
        "payments.customer_bank_not_here",
        "/method",
        "A member limited to some shops takes cash or card. A bank transfer is recorded by the office.");

    public async Task<Result<CustomerDebt>> GetAsync(Guid customerId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<CustomerDebt>(PaymentsService.TenantRequired);
        }

        if (await parties.GetAsync(customerId, cancellationToken) is not { } customer)
        {
            return Result.Failure<CustomerDebt>(CustomerNotFound);
        }

        // A retail buyer's invoice is paid in full from the invoice (ERPCO-512), so nothing of it is taken here, and a walk-in
        // buyer's long history is not read.
        if (customer.RetailWarehouseId is not null)
        {
            return Result.Success(new CustomerDebt(customerId, customer.Name, profile.BaseCurrency.Code, 0m, 0m, true, []));
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        var open = await OpenAsync(customerId, cancellationToken);
        List<Owed> here = [.. open.Where(owed => owed.TakenBy(scope))];
        return Result.Success(new CustomerDebt(
            customerId,
            customer.Name,
            profile.BaseCurrency.Code,
            open.Sum(owed => owed.Remaining),
            here.Sum(owed => owed.Remaining),
            false,
            [.. here.Select(owed => new CustomerDebtRow(owed.Kind, owed.Id, owed.Number, owed.Date, owed.Remaining))],
            scope.IsRestricted ? null : (await OpeningAdvanceMoney.ListAsync(db, customerId, null, cancellationToken)).Sum(row => row.Left)));
    }

    public async Task<Result<CustomerPaymentView>> PayAsync(CustomerPaymentInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Fail(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Fail(PaymentsService.ActorRequired);
        }

        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Fail(PaymentsService.TenantRequired);
        }

        if (!PaymentsService.IsAmount(input.Amount))
        {
            return Fail(PaymentsService.AmountInvalid);
        }

        if (!PaymentMethods.All.Contains(input.Method))
        {
            return Fail(PaymentsService.MethodInvalid);
        }

        if (await parties.GetAsync(input.CustomerId, cancellationToken) is not { } customer)
        {
            return Fail(CustomerNotFound);
        }

        if (customer.RetailWarehouseId is not null)
        {
            return Fail(new Error(
                "payments.retail_buyer_by_invoice",
                $"{customer.Name} is the retail buyer of a shop, whose invoices are paid in full one by one. Open the invoice and take its whole amount.",
                Extensions: new Dictionary<string, object?> { ["customer"] = customer.Name }));
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        var till = await TillAsync(input, scope, cancellationToken);
        if (till.IsFailure)
        {
            return Fail(till.Error!);
        }

        // Last, because a first use writes the user's own employee on Identity's connection: a request refused above leaves no trace.
        var stamp = await EmployeeStamp.ResolveAsync(employees, input.EmployeeId, cancellationToken);
        if (stamp.IsFailure)
        {
            return Fail(stamp.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company row first, then the receivables' keys, as every payment does.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        if (ClosedPeriod.Refusal(today, closing, "/amount") is { } closed)
        {
            return Fail(closed);
        }

        if (await startDates.RefusalAsync(input.Method, till.Value, today, "/amount", cancellationToken) is { } notStarted)
        {
            return Fail(notStarted);
        }

        // The balances are true only under the keys, so they are read again once all are held. Ids in one order, so two takes of
        // the same documents wait for each other instead of deadlocking.
        var candidates = (await OpenAsync(input.CustomerId, cancellationToken)).Where(owed => owed.TakenBy(scope)).Select(owed => owed.Id).ToHashSet();
        await LockAllAsync(candidates, cancellationToken);
        var open = await OpenAsync(input.CustomerId, cancellationToken);
        List<Owed> here = [.. open.Where(owed => candidates.Contains(owed.Id))];

        if (here.FirstOrDefault(owed => owed.Currency != profile.BaseCurrency.Code) is { } foreign)
        {
            return Fail(new Error(
                "payments.base_currency_invalid",
                $"{foreign.Number} is in {foreign.Currency} and the company's base currency is {profile.BaseCurrency.Code}."));
        }

        var takeable = here.Sum(owed => owed.Remaining);
        if (input.Amount > takeable)
        {
            // Only a limited member is kept from documents. One that became open while the keys were taken is not one of those.
            var elsewhere = open.Where(owed => !owed.TakenBy(scope)).Sum(owed => owed.Remaining);
            return Fail(await TooMuchAsync(customer.Name, input.Amount, takeable, elsewhere, scope.IsRestricted, cancellationToken));
        }

        var rows = new List<CustomerPaymentRow>();
        var left = input.Amount;
        var now = clock.UtcNow;
        foreach (var owed in here)
        {
            if (left == 0m)
            {
                break;
            }

            var amount = Math.Min(left, owed.Remaining);

            // A bank row has no till and keeps its invoice's shop, as a single payment does (TillReader); an old debt has none.
            var shop = PaymentMethods.HasTill(input.Method) ? till.Value : owed.WarehouseId;
            var payment = owed.Kind == OpeningDebt
                ? Payment.RecordOnDebt(tenantId, new CustomerOpeningDebtId(owed.Id), today, input.Method, amount, profile.BaseCurrency, shop, stamp.Value.Id, stamp.Value.Name, now, actor)
                : Payment.Record(tenantId, owed.Id, today, input.Method, amount, profile.BaseCurrency, shop, stamp.Value.Id, stamp.Value.Name, now, actor);
            db.Payments.Add(payment);
            await outbox.PublishAsync(new PaymentRecorded(
                payment.Id.Value,
                payment.TenantId,
                payment.InvoiceId,
                payment.PaymentDate,
                payment.Method,
                new Money(payment.Amount, profile.BaseCurrency),
                payment.CreatedBy,
                payment.OpeningDebtId?.Value));
            rows.Add(new CustomerPaymentRow(payment.Id.Value, owed.Kind, owed.Id, owed.Number, amount));
            left -= amount;
        }

        var view = new CustomerPaymentView(input.CustomerId, today, input.Method, input.Amount, profile.BaseCurrency.Code, till.Value, rows);

        // As a single payment: the rows, the key and the envelopes commit together.
        await idempotency.RecordAsync(db, view);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<PaymentTake>> TakeOfAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<PaymentTake>(PaymentsService.TenantRequired);
        }

        var id = new PaymentId(paymentId);
        if (await db.Payments.AsNoTracking().SingleOrDefaultAsync(payment => payment.Id == id, cancellationToken) is not { } asked)
        {
            return Result.Failure<PaymentTake>(PaymentsService.PaymentNotFound);
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        var none = new PaymentTake(null, profile.BaseCurrency.Code, 0m, [], null);

        Guid customerId;
        Guid? shop;
        if (asked.InvoiceId is { } invoiceId)
        {
            if (await invoices.GetAsync(invoiceId, cancellationToken) is not { } invoice)
            {
                return Result.Failure<PaymentTake>(PaymentsService.PaymentNotFound);
            }

            (customerId, shop) = (invoice.CustomerId, invoice.WarehouseId);
        }
        else
        {
            var debt = await db.CustomerOpeningDebts.AsNoTracking()
                .SingleAsync(row => row.Id == asked.OpeningDebtId, cancellationToken);
            (customerId, shop) = (debt.CustomerId, asked.WarehouseId);
        }

        // As the payment list: a limited member sees the money of their shops' invoices, and of an old debt that of their tills.
        if (scope.IsRestricted && !(shop is { } own && scope.Allows(own)))
        {
            return Result.Failure<PaymentTake>(PaymentsService.PaymentNotFound);
        }

        // A walk-in buyer's long history is not read: each of their invoices is paid by itself (ERPCO-512).
        if (await parties.GetAsync(customerId, cancellationToken) is not { RetailWarehouseId: null } customer)
        {
            return Result.Success(none);
        }

        var stillOwed = (await OpenAsync(customerId, cancellationToken)).Sum(owed => owed.Remaining);

        // PayAsync writes every payment of one take with one time, and nothing else writes two payments at once: so these are one take.
        var together = await db.Payments.AsNoTracking()
            .Where(payment => payment.PaymentDate == asked.PaymentDate && payment.CreatedAt == asked.CreatedAt
                && payment.CreatedBy == asked.CreatedBy && payment.Method == asked.Method && payment.ReversesPaymentId == null)
            .ToListAsync(cancellationToken);
        var ids = together.Select(payment => (PaymentId?)payment.Id).ToList();
        var undone = (await db.Payments.AsNoTracking()
                .Where(payment => ids.Contains(payment.ReversesPaymentId))
                .Select(payment => payment.ReversesPaymentId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var sold = (await invoices.OfCustomerAsync(customerId, cancellationToken)).ToDictionary(invoice => invoice.InvoiceId);
        var debts = await db.CustomerOpeningDebts.AsNoTracking()
            .Where(debt => debt.CustomerId == customerId)
            .ToDictionaryAsync(debt => debt.Id, cancellationToken);

        var documents = new List<(DateOnly Date, CustomerPaymentRow Row)>();
        foreach (var payment in together.Where(payment => !undone.Contains(payment.Id)))
        {
            if (payment.InvoiceId is { } paid && sold.TryGetValue(paid, out var invoice))
            {
                if (scope.IsRestricted && !(invoice.WarehouseId is { } sells && scope.Allows(sells)))
                {
                    return Result.Success(none with { StillOwed = stillOwed });
                }

                documents.Add((invoice.IssueDate, new(payment.Id.Value, SalesDocumentKinds.Invoice, paid, invoice.Number, payment.Amount)));
            }
            else if (payment.OpeningDebtId is { } old && debts.TryGetValue(old, out var debt))
            {
                if (scope.IsRestricted && !(payment.WarehouseId is { } till && scope.Allows(till)))
                {
                    return Result.Success(none with { StillOwed = stillOwed });
                }

                documents.Add((debt.DocumentDate, new(payment.Id.Value, OpeningDebt, old.Value, debt.OldNumber, payment.Amount)));
            }
        }

        // The order the money was split in (OpenAsync).
        List<CustomerPaymentRow> rows = [.. documents
            .OrderBy(document => document.Date)
            .ThenBy(document => document.Row.Kind == OpeningDebt ? 0 : 1)
            .ThenBy(document => document.Row.Number, StringComparer.Ordinal)
            .ThenBy(document => document.Row.DocumentId)
            .Select(document => document.Row)];
        return Result.Success(new PaymentTake(customer.Name, profile.BaseCurrency.Code, rows.Sum(row => row.Amount), rows, stillOwed));
    }

    /// <summary>
    /// The one drawer the money goes into. A limited member's is one of their own shops: the only one, else the one the request names.
    /// The others name an active one, or the company has only one. The bank has none.
    /// </summary>
    private async Task<Result<Guid?>> TillAsync(CustomerPaymentInput input, DataScope scope, CancellationToken cancellationToken)
    {
        if (!scope.IsRestricted)
        {
            return await tills.ResolveAsync(input.Method, input.WarehouseId, documentShop: null, cancellationToken);
        }

        return PaymentMethods.HasTill(input.Method)
            ? await tills.ResolveOwnAsync(input.WarehouseId, cancellationToken)
            : Result.Failure<Guid?>(BankNotHere);
    }

    /// <summary>Everything the customer still has to pay, oldest document first; on one day an old debt comes before an invoice.</summary>
    private async Task<List<Owed>> OpenAsync(Guid customerId, CancellationToken cancellationToken)
    {
        var sold = await invoices.OfCustomerAsync(customerId, cancellationToken);
        var paid = await receivables.PaidAsync([.. sold.Select(invoice => invoice.InvoiceId)], cancellationToken);
        var open = sold
            .Select(invoice => new Owed(
                SalesDocumentKinds.Invoice,
                invoice.InvoiceId,
                invoice.Number,
                invoice.IssueDate,
                invoice.Gross.Amount - invoice.Credited.Amount - paid.GetValueOrDefault(invoice.InvoiceId),
                invoice.Gross.Currency.Code,
                invoice.WarehouseId))
            .ToList();

        var rows = await db.CustomerOpeningDebts.AsNoTracking()
            .Where(debt => debt.CustomerId == customerId)
            .ToListAsync(cancellationToken);
        var takenBack = rows.Where(debt => debt.ReversesDebtId is not null).Select(debt => debt.ReversesDebtId!.Value).ToHashSet();
        var debts = rows.Where(debt => debt.ReversesDebtId is null && !takenBack.Contains(debt.Id)).ToList();
        var ids = debts.Select(debt => (CustomerOpeningDebtId?)debt.Id).ToList();
        var paidDebts = (await db.Payments.AsNoTracking()
                .Where(payment => ids.Contains(payment.OpeningDebtId))
                .Select(payment => new { payment.OpeningDebtId, payment.Amount })
                .ToListAsync(cancellationToken))
            .ToLookup(payment => payment.OpeningDebtId!.Value, payment => payment.Amount);
        open.AddRange(debts.Select(debt => new Owed(
            OpeningDebt,
            debt.Id.Value,
            debt.OldNumber,
            debt.DocumentDate,
            debt.Amount - paidDebts[debt.Id].Sum(),
            debt.Currency,
            WarehouseId: null)));

        // An overpaid document is not taken off the others, as in the receivables report.
        return [.. open
            .Where(owed => owed.Remaining > 0m)
            .OrderBy(owed => owed.Date)
            .ThenBy(owed => owed.Kind == OpeningDebt ? 0 : 1)
            .ThenBy(owed => owed.Number, StringComparer.Ordinal)
            .ThenBy(owed => owed.Id)];
    }

    /// <summary>The keys every change of one receivable takes (ReceivableLock), all in one statement.</summary>
    private Task<int> LockAllAsync(IEnumerable<Guid> receivableIds, CancellationToken cancellationToken)
    {
        var keys = receivableIds.Order().Select(ReceivableLock.Key).ToArray();
        return db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext(k)) FROM unnest({keys}) AS k",
            cancellationToken);
    }

    /// <summary>Says who, the most that can be taken, where the rest is paid and what to type. The sum not taken here only to who may read payments.</summary>
    private async Task<Error> TooMuchAsync(
        string customer, decimal amount, decimal here, decimal elsewhere, bool limited, CancellationToken cancellationToken)
    {
        var told = elsewhere > 0m && await AuthorizationSetup.HasPermissionAsync(access, caller, PaymentsPermissions.Read, cancellationToken);
        var message = (here, told) switch
        {
            // The same words to a limited member whether or not anything else is owed, so they tell nothing. What is not taken here
            // is not called another shop's: it may be an invoice of no shop.
            (0m, false) when limited => $"{customer} owes nothing that can be taken here. What is not taken here is paid in its own shop or at the office.",
            (0m, false) => $"{customer} owes nothing now. Do not take the money.",
            (0m, true) => $"{customer} owes nothing that can be taken here. The {elsewhere:0.00} still owed is paid in its own shop or at the office.",
            (_, false) => $"At most {here:0.00} can be taken here from {customer}; you typed {amount:0.00}. Type {here:0.00} or less.",
            (_, true) => $"At most {here:0.00} can be taken here from {customer}; you typed {amount:0.00}. The other {elsewhere:0.00} is not taken here: it is paid in its own shop or at the office. Type {here:0.00} or less.",
        };
        return new Error(
            "payments.exceeds_customer_debt",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/amount"] = [message] },
            new Dictionary<string, object?>
            {
                ["customer"] = customer,
                ["amount"] = DecimalText.Amount(amount),
                ["here"] = DecimalText.Amount(here),
                ["elsewhere"] = told ? DecimalText.Amount(elsewhere) : null,
            });
    }

    private static Result<CustomerPaymentView> Fail(Error error) => Result.Failure<CustomerPaymentView>(error);

    private static Error Field(string code, string field, string message) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    /// <summary>One document that still owes; an old debt belongs to no shop.</summary>
    private sealed record Owed(string Kind, Guid Id, string Number, DateOnly Date, decimal Remaining, string Currency, Guid? WarehouseId)
    {
        public bool TakenBy(DataScope scope) =>
            !scope.IsRestricted || Kind == OpeningDebt || (WarehouseId is { } shop && scope.Allows(shop));
    }
}
