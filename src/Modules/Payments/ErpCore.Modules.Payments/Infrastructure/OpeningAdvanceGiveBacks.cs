using System.Diagnostics;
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
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Gives an old advance of a customer back as money, and undoes a give-back written by mistake (decision 227). Locks in the order of every
/// write of money: the closing date, the customer's old advances, the till. What is held is read after them. An old advance belongs to no
/// shop, so a member limited to some is refused both.
/// </summary>
internal sealed class OpeningAdvanceGiveBacks(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IPartyQuery parties,
    ILedgerBalanceQuery ledger,
    TillReader tills,
    TillCover cover,
    StartDates startDates,
    IEmployeeDirectory employees,
    IDataScope dataScope,
    ITenantAccessResolver access,
    TenantContext caller,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IAuditSink audit) : IOpeningAdvanceGiveBacks
{
    public async Task<Result<AdvanceView>> GiveBackAsync(OpeningAdvanceRefundInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Fail(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Fail(PaymentsService.ActorRequired);
        }

        if (PaymentsService.Reason(input.Reason) is not { } reason)
        {
            return Fail(PaymentsService.ReasonInvalid);
        }

        if (!PaymentsService.IsAmount(input.Amount))
        {
            return Fail(PaymentsService.AmountInvalid);
        }

        if (input.Method is not { } method || !PaymentMethods.All.Contains(method))
        {
            return Fail(PaymentsService.MethodInvalid);
        }

        // The row never changes, so what is read here is still true under the lock.
        var rowId = new CustomerOpeningAdvanceId(input.AdvanceId);
        var advance = (await dataScope.GetAsync(cancellationToken)).IsRestricted
            ? null
            : await db.CustomerOpeningAdvances.AsNoTracking().SingleOrDefaultAsync(row => row.Id == rowId, cancellationToken);
        if (advance is null)
        {
            return Fail(OpeningAdvanceService.NotFound);
        }

        if (advance.ReversesId is not null)
        {
            return Fail(OpeningAdvanceUses.UndoRow);
        }

        if (!(await ledger.PostedSourceIdsAsync(
                LedgerSourceTypes.OpeningAdvance, advance.EntryDate, advance.EntryDate, cancellationToken)).Contains(input.AdvanceId))
        {
            return Fail(OpeningAdvanceService.NotInTheBooks);
        }

        var till = await tills.ResolveAsync(method, input.WarehouseId, documentShop: null, cancellationToken);
        if (till.IsFailure)
        {
            return Fail(till.Error!);
        }

        var customer = (await parties.GetNamesAsync([advance.CustomerId], cancellationToken))
            .GetValueOrDefault(advance.CustomerId, advance.CustomerId.ToString());

        // Nobody knows how the old program was paid, so no cash counts as taken: all of it needs whoever may undo payments (decision 159).
        var cashRefused = method == PaymentMethods.Cash
            && !await AuthorizationSetup.HasPermissionAsync(access, caller, PaymentsPermissions.Reverse, cancellationToken);

        // Last, because a first use writes the user's own employee on Identity's connection: a request refused above leaves no trace.
        var employee = await EmployeeStamp.ResolveAsync(employees, input.EmployeeId, cancellationToken);
        if (employee.IsFailure)
        {
            return Fail(employee.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        await OpeningAdvanceMoney.LockAsync(db, tenantId, advance.CustomerId, cancellationToken);
        if (await db.CustomerOpeningAdvances.AnyAsync(row => row.ReversesId == rowId, cancellationToken))
        {
            return Fail(OpeningAdvanceService.AlreadyReversed);
        }

        var date = await OpeningAdvanceMoney.NextDateAsync(
            db, rowId, CompanyTime.Today(clock.UtcNow, profile.TimeZone), advance.EntryDate, cancellationToken);
        if (await DateRefusalAsync(date, closing, method, till.Value, cancellationToken) is { } early)
        {
            return Fail(early);
        }

        var left = (await OpeningAdvanceMoney.ListAsync(db, advance.CustomerId, null, cancellationToken)).Single(row => row.Advance.Id == rowId).Left;
        if (Refusal(advance.OldNumber, customer, input.Amount > left, cashRefused) is { } refused)
        {
            return Fail(refused);
        }

        if (await cover.RefusalAsync(method, till.Value, input.Amount, advance.Currency, cancellationToken) is { } uncovered)
        {
            return Fail(uncovered);
        }

        var row = OrderAdvance.GiveBackOpening(
            advance, date, method, input.Amount, till.Value, reason, employee.Value.Id, employee.Value.Name, clock.UtcNow, actor);
        await outbox.PublishAsync(new AdvanceRefunded(
            row.Id.Value,
            tenantId,
            null,
            date,
            method,
            new Money(input.Amount, new Currency(advance.Currency)),
            actor,
            input.AdvanceId));
        return await CommitAsync(row, input.AdvanceId, "advance.giveback", cancellationToken);
    }

    /// <summary>
    /// Undoes <paramref name="original"/>, money given back from an old advance. The advance holds it again; no rule of an order applies,
    /// neither its open value nor its prices nor the VAT status.
    /// </summary>
    public async Task<Result<AdvanceView>> UndoAsync(OrderAdvance original, string reason, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Fail(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Fail(PaymentsService.ActorRequired);
        }

        if (original.OpeningAdvanceId is not { } advance)
        {
            throw new ArgumentException("The row is not money of an old advance.", nameof(original));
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
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        await OpeningAdvanceMoney.LockAsync(db, tenantId, original.CustomerId, cancellationToken);
        if (await db.OrderAdvances.AnyAsync(row => row.ReversesId == original.Id, cancellationToken))
        {
            return Fail(PaymentsService.AlreadyReversed);
        }

        var date = await OpeningAdvanceMoney.NextDateAsync(
            db, advance, CompanyTime.Today(clock.UtcNow, profile.TimeZone), original.Date, cancellationToken);
        if (await DateRefusalAsync(date, closing, original.Method, original.WarehouseId, cancellationToken) is { } early)
        {
            return Fail(early);
        }

        var reversal = original.Reverse(date, reason, clock.UtcNow, actor);
        await outbox.PublishAsync(new AdvanceReversed(
            reversal.Id.Value,
            tenantId,
            original.Id.Value,
            original.Kind,
            null,
            date,
            original.Method,
            new Money(original.Amount, new Currency(original.Currency)),
            actor,
            advance.Value));
        return await CommitAsync(reversal, advance.Value, "advance.undo", cancellationToken);
    }

    private async Task<Error?> DateRefusalAsync(
        DateOnly date, LockedClosingDate closing, string method, Guid? till, CancellationToken cancellationToken) =>
        ClosedPeriod.Refusal(date, closing) ?? await startDates.RefusalAsync(method, till, date, null, cancellationToken);

    /// <summary>The row, its audit entry, the answer's key and the envelope commit together. The entry names neither the amount nor the reason.</summary>
    private async Task<Result<AdvanceView>> CommitAsync(OrderAdvance row, Guid advance, string action, CancellationToken cancellationToken)
    {
        db.OrderAdvances.Add(row);
        await audit.WriteAsync(
            [
                new AuditRecord(
                    nameof(OrderAdvance),
                    row.Id.Value.ToString(),
                    action,
                    [new AuditFieldChange("openingAdvance", null, advance.ToString())],
                    tenant.UserId,
                    tenant.Current?.Value,
                    clock.UtcNow,
                    Activity.Current?.TraceId.ToString()),
            ],
            db,
            cancellationToken);
        var view = AdvanceService.View(row);
        await idempotency.RecordAsync(db, view);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    /// <summary>
    /// Both refusals in one answer (decision 174). No sum is said: the right to give money back does not bring the right to read payments.
    /// </summary>
    private static Error? Refusal(string advance, string customer, bool aboveLeft, bool cashRefused)
    {
        if (!aboveLeft && !cashRefused)
        {
            return null;
        }

        var fields = new Dictionary<string, IReadOnlyList<string>>();
        if (aboveLeft)
        {
            fields["/amount"] =
                [$"The old advance {advance} of {customer} has less left than this amount. Write at most what is left of it."];
        }

        if (cashRefused)
        {
            fields["/method"] =
            [
                $"The program does not know how the old advance {advance} of {customer} was paid, so it is not given back in cash without the "
                    + "right to undo payments. Give it back by bank or card, or ask someone who has that right.",
            ];
        }

        return new Error(
            aboveLeft ? "payments.opening_advance_exceeds_left" : "payments.opening_advance_cash_right",
            string.Join(' ', fields.Values.SelectMany(said => said)),
            fields,
            new Dictionary<string, object?> { ["advance"] = advance, ["customer"] = customer, ["cashRefused"] = cashRefused });
    }

    private static Result<AdvanceView> Fail(Error error) => Result.Failure<AdvanceView>(error);
}
