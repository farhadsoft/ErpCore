using System.Data.Common;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Authorization;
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
/// Pays an invoice from an old advance of its customer, and takes such a use back (decision 227). Locks in the order of every write of
/// money: the closing date, the customer's old advances, the invoice. What is held and what is owed are read after them. An old advance
/// belongs to no shop, so a member limited to some is refused both.
/// </summary>
internal sealed class OpeningAdvanceUses(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IPartyQuery parties,
    ISalesInvoiceQuery invoices,
    IReceivableQuery receivables,
    ILedgerBalanceQuery ledger,
    IDataScope dataScope,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IAuditSink audit) : IOpeningAdvanceUses
{
    internal static readonly Error UndoRow = new(
        "payments.opening_advance_is_undo",
        "This row takes an old advance back, so there is no money in it. Choose an advance that stands.");

    private static readonly Error OtherCurrency = new(
        "payments.base_currency_invalid",
        "The invoice and the old advance are in two currencies.");

    public async Task<Result<AdvanceApplicationView>> UseAsync(
        Guid advanceId, Guid invoiceId, decimal amount, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Fail(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Fail(PaymentsService.ActorRequired);
        }

        if (!PaymentsService.IsAmount(amount))
        {
            return Fail(PaymentsService.AmountInvalid);
        }

        // The row never changes, so what is read here is still true under the lock.
        var rowId = new CustomerOpeningAdvanceId(advanceId);
        var advance = (await dataScope.GetAsync(cancellationToken)).IsRestricted
            ? null
            : await db.CustomerOpeningAdvances.AsNoTracking().SingleOrDefaultAsync(row => row.Id == rowId, cancellationToken);
        if (advance is null)
        {
            return Fail(OpeningAdvanceService.NotFound);
        }

        if (advance.ReversesId is not null)
        {
            return Fail(UndoRow);
        }

        if (await invoices.GetAsync(invoiceId, cancellationToken) is not { } invoice)
        {
            return Fail(PaymentsService.InvoiceNotFound(invoiceId));
        }

        // No key of the database can see this: invoices are in Sales. The customer is the invoice's own, never one the request names.
        var names = await parties.GetNamesAsync([advance.CustomerId, invoice.CustomerId], cancellationToken);
        var facts = new Facts(advance.OldNumber, Name(advance.CustomerId), invoice.Number);
        if (invoice.CustomerId != advance.CustomerId)
        {
            return Fail(OtherCustomer(facts, Name(invoice.CustomerId)));
        }

        if (invoice.Gross.Currency.Code != advance.Currency)
        {
            return Fail(OtherCurrency);
        }

        if (!(await ledger.PostedSourceIdsAsync(
                LedgerSourceTypes.OpeningAdvance, advance.EntryDate, advance.EntryDate, cancellationToken)).Contains(advanceId))
        {
            return Fail(OpeningAdvanceService.NotInTheBooks);
        }

        var issued = (await invoices.OfCustomerAsync(invoice.CustomerId, cancellationToken)).Single(row => row.InvoiceId == invoiceId).IssueDate;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await EnterAsync(transaction.GetDbTransaction(), tenantId, advance.CustomerId, invoiceId, cancellationToken);
        if (await db.CustomerOpeningAdvances.AnyAsync(row => row.ReversesId == rowId, cancellationToken))
        {
            return Fail(OpeningAdvanceService.AlreadyReversed);
        }

        // Never before the invoice either.
        var date = await OpeningAdvanceMoney.NextDateAsync(
            db,
            rowId,
            CompanyTime.Today(clock.UtcNow, profile.TimeZone),
            issued > advance.EntryDate ? issued : advance.EntryDate,
            cancellationToken);
        if (ClosedPeriod.Refusal(date, closing) is { } closed)
        {
            return Fail(closed);
        }

        var left = (await OpeningAdvanceMoney.ListAsync(db, advance.CustomerId, null, cancellationToken)).Single(row => row.Advance.Id == rowId).Left;
        var balance = await receivables.GetAsync(invoiceId, cancellationToken)
            ?? throw new InvalidOperationException($"The invoice {invoiceId} was not found under its lock.");
        if (TooMuch(facts, amount > left, amount > balance.Outstanding.Amount) is { } tooMuch)
        {
            return Fail(tooMuch);
        }

        var use = AdvanceApplication.RecordOpening(advance, invoiceId, date, amount, clock.UtcNow, actor);
        await outbox.PublishAsync(new AdvanceApplied(
            use.Id.Value,
            tenantId,
            null,
            invoiceId,
            date,
            new Money(amount, invoice.Gross.Currency),
            actor,
            advanceId));
        return await CommitAsync(use, "advance.apply", cancellationToken);

        string Name(Guid customer) => names.GetValueOrDefault(customer, customer.ToString());
    }

    /// <summary>Takes back <paramref name="original"/>, a use of an old advance. No rule of an order applies.</summary>
    public async Task<Result<AdvanceApplicationView>> TakeBackAsync(
        AdvanceApplication original, string reason, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Fail(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Fail(PaymentsService.ActorRequired);
        }

        if (original.OpeningAdvanceId is not { } advance || original.CustomerId is not { } customer)
        {
            throw new ArgumentException("The use is not one of an old advance.", nameof(original));
        }

        if ((await dataScope.GetAsync(cancellationToken)).IsRestricted)
        {
            return Fail(AdvanceService.AdvanceNotFound);
        }

        if (original.ReversesId is not null)
        {
            return Fail(PaymentsService.NotReversible);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await EnterAsync(transaction.GetDbTransaction(), tenantId, customer, original.InvoiceId, cancellationToken);
        if (await db.AdvanceApplications.AnyAsync(row => row.ReversesId == original.Id, cancellationToken))
        {
            return Fail(PaymentsService.AlreadyReversed);
        }

        if (await AdvanceService.RefundRestsOnAsync(db, receivables, original, cancellationToken))
        {
            return Fail(PaymentsService.UndoRefundFirst);
        }

        var date = await OpeningAdvanceMoney.NextDateAsync(
            db, advance, CompanyTime.Today(clock.UtcNow, profile.TimeZone), original.Date, cancellationToken);
        if (ClosedPeriod.Refusal(date, closing) is { } closed)
        {
            return Fail(closed);
        }

        var reversal = original.Reverse(date, reason, clock.UtcNow, actor);
        await outbox.PublishAsync(new AdvanceApplicationReversed(
            reversal.Id.Value,
            tenantId,
            original.Id.Value,
            null,
            original.InvoiceId,
            date,
            new Money(original.Amount, new Currency(original.Currency)),
            actor,
            advance.Value));
        return await CommitAsync(reversal, "advance.unapply", cancellationToken);
    }

    /// <summary>The three locks, in their order. A payment, a refund and a credit note of the invoice take its lock too.</summary>
    private async Task<LockedClosingDate> EnterAsync(
        DbTransaction transaction, TenantId tenantId, Guid customerId, Guid invoiceId, CancellationToken cancellationToken)
    {
        var closing = await closingDate.LockAsync(transaction, cancellationToken);
        await OpeningAdvanceMoney.LockAsync(db, tenantId, customerId, cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({ReceivableLock.Key(invoiceId)}))",
            cancellationToken);
        return closing;
    }

    /// <summary>The row, its audit entry, the answer's key and the envelope commit together.</summary>
    private async Task<Result<AdvanceApplicationView>> CommitAsync(AdvanceApplication row, string action, CancellationToken cancellationToken)
    {
        db.AdvanceApplications.Add(row);
        await audit.WriteAsync([AdvanceApplier.Entry(row, action, tenant, clock)], db, cancellationToken);
        var view = AdvanceService.View(row);
        await idempotency.RecordAsync(db, view);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    private static Error OtherCustomer(Facts facts, string invoiceCustomer) => new(
        "payments.opening_advance_other_customer",
        $"The old advance {facts.Advance} is of {facts.Customer}, and the invoice {facts.Invoice} is of {invoiceCustomer}. "
            + "Choose an advance of the invoice's own customer.",
        Extensions: new Dictionary<string, object?>(facts.Extensions) { ["invoiceCustomer"] = invoiceCustomer });

    /// <summary>
    /// Both limits in one answer (decision 174). No sum is said: the right to use an advance does not bring the right to read payments.
    /// </summary>
    private static Error? TooMuch(Facts facts, bool aboveLeft, bool aboveOwed)
    {
        if (!aboveLeft && !aboveOwed)
        {
            return null;
        }

        var said = new List<string>(2);
        if (aboveLeft)
        {
            said.Add($"The old advance {facts.Advance} of {facts.Customer} has less left than this amount. Write at most what is left of it.");
        }

        if (aboveOwed)
        {
            said.Add($"The invoice {facts.Invoice} of {facts.Customer} owes less than this amount. Write at most what it still owes.");
        }

        return new Error(
            aboveLeft ? "payments.opening_advance_exceeds_left" : "payments.opening_advance_exceeds_invoice",
            string.Join(' ', said),
            new Dictionary<string, IReadOnlyList<string>> { ["/amount"] = said },
            new Dictionary<string, object?>(facts.Extensions) { ["aboveInvoice"] = aboveOwed });
    }

    private static Result<AdvanceApplicationView> Fail(Error error) => Result.Failure<AdvanceApplicationView>(error);

    /// <summary>What a refusal names: the old advance, its customer and the invoice.</summary>
    private sealed record Facts(string Advance, string Customer, string Invoice)
    {
        public Dictionary<string, object?> Extensions => new() { ["advance"] = Advance, ["customer"] = Customer, ["invoice"] = Invoice };
    }
}
