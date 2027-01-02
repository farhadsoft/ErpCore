using System.Data.Common;
using System.Diagnostics;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The <see cref="IAdvanceApplier"/>. It reads and writes only the <c>payments</c> schema and never asks Sales back: Sales depends on it
/// while it posts.
/// </summary>
internal sealed class AdvanceApplier(
    PaymentsDbContext db,
    DbContextOptions<PaymentsDbContext> options,
    ITenantContext tenant,
    IClock clock,
    IAuditSink audit) : IAdvanceApplier
{
    private static readonly Error OtherCustomer = new(
        "sales.order_advance_customer_mismatch",
        "The money held on this order was taken from another customer. Give it back before you post this invoice.");

    private static readonly Error OtherShop = new(
        "sales.order_advance_other_shop",
        "Money is held on this order, so its invoice is posted from the order's warehouse.");

    public async Task<Result<Money>> PreviewAsync(AdvanceUse use, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(use);
        return await UsableAsync(db, use, cancellationToken);
    }

    public async Task<Result<AdvanceApplied?>> ApplyAsync(AdvanceUse use, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(transaction);
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<AdvanceApplied?>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<AdvanceApplied?>(PaymentsService.ActorRequired);
        }

        var connection = transaction.Connection
            ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction));

        // A context of its own on the caller's connection and transaction: the row lands with the posting or not at all.
        await using var joined = new PaymentsDbContext(options);
        joined.Database.SetDbConnection(connection, contextOwnsConnection: false);
        _ = await joined.Database.UseTransactionAsync(transaction, cancellationToken)
            ?? throw new ArgumentException("The transaction could not be joined.", nameof(transaction));

        var usable = await UsableAsync(joined, use, cancellationToken);
        if (usable.IsFailure)
        {
            return Result.Failure<AdvanceApplied?>(usable.Error!);
        }

        if (usable.Value.Amount <= 0m)
        {
            return Result.Success<AdvanceApplied?>(null);
        }

        // Never before the money it uses, or a report of a day in between would show less than nothing held.
        var date = use.IssueDate;
        foreach (var other in new[]
        {
            await joined.OrderAdvances.Where(row => row.OrderId == use.OrderId).MaxAsync(row => (DateOnly?)row.Date, cancellationToken),
            await joined.AdvanceApplications.Where(row => row.OrderId == use.OrderId).MaxAsync(row => (DateOnly?)row.Date, cancellationToken),
        })
        {
            date = other > date ? other.Value : date;
        }

        var application = AdvanceApplication.Record(tenantId, use.OrderId, use.InvoiceId, date, usable.Value, clock.UtcNow, actor);
        joined.AdvanceApplications.Add(application);
        await audit.WriteAsync([Entry(application, "advance.apply", tenant, clock)], joined, cancellationToken);
        await joined.SaveChangesAsync(cancellationToken);
        return Result.Success<AdvanceApplied?>(new AdvanceApplied(
            application.Id.Value,
            tenantId,
            use.OrderId,
            use.InvoiceId,
            date,
            usable.Value,
            actor));
    }

    /// <summary>The audit entry of a use or its taking back: it names the order or the old advance, and neither an amount nor the reason.</summary>
    internal static AuditRecord Entry(AdvanceApplication row, string action, ITenantContext tenant, IClock clock) => new(
        nameof(AdvanceApplication),
        row.Id.Value.ToString(),
        action,
        [
            row.OpeningAdvanceId is { } advance
                ? new AuditFieldChange("openingAdvance", null, advance.ToString())
                : new AuditFieldChange("order", null, row.OrderId.ToString()),
        ],
        tenant.UserId,
        tenant.Current?.Value,
        clock.UtcNow,
        Activity.Current?.TraceId.ToString());

    /// <summary>
    /// The smaller of what is held and what the invoice may use. An order without money refuses nothing, and a refusal comes before the
    /// ceiling: an invoice of the wrong buyer or shop is refused even when it could use none of the money.
    /// </summary>
    private static async Task<Result<Money>> UsableAsync(PaymentsDbContext context, AdvanceUse use, CancellationToken cancellationToken)
    {
        var held = (await new OrderMoneyQuery(context).SumAsync(use.OrderId, cancellationToken)).Held;
        if (held <= 0m)
        {
            return Result.Success(Money.Zero(use.Ceiling.Currency));
        }

        // Every row of an order names the same customer and shop: neither changes once money was recorded on it.
        var taken = await context.OrderAdvances.AsNoTracking()
            .Where(row => row.OrderId == use.OrderId)
            .Select(row => new { row.CustomerId, row.OrderWarehouseId })
            .FirstAsync(cancellationToken);
        if (taken.CustomerId != use.CustomerId)
        {
            return Result.Failure<Money>(OtherCustomer);
        }

        return taken.OrderWarehouseId != use.WarehouseId
            ? Result.Failure<Money>(OtherShop)
            : Result.Success(new Money(Math.Max(0m, Math.Min(held, use.Ceiling.Amount)), use.Ceiling.Currency));
    }
}
