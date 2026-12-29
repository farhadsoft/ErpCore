using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>The invoices come from Sales through its query contract; what is paid on them is this module's own rows.</summary>
internal sealed class ShopDayQuery(
    ReceivableQuery receivables,
    ISalesInvoiceQuery invoices,
    IPartyQuery parties,
    ITenantProfileQuery profiles,
    IClock clock,
    IDataScope dataScope) : IShopDayQuery
{
    public async Task<Result<SoldUnpaid>> SoldUnpaidAsync(string? date, Guid warehouseId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<SoldUnpaid>(PaymentsService.TenantRequired);
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted && !scope.Allows(warehouseId))
        {
            return Result.Failure<SoldUnpaid>(PaymentsService.OutOfScope);
        }

        var asked = PaymentsService.AskedDay(date, profile, clock.UtcNow);
        if (asked.IsFailure)
        {
            return Result.Failure<SoldUnpaid>(asked.Error!);
        }

        var issued = (await invoices.PostedAsync(asked.Value, asked.Value, cancellationToken))
            .Where(document => document.Kind == SalesDocumentKinds.Invoice)
            .Select(document => document.Id)
            .ToList();
        var sold = (await invoices.GetManyAsync(issued, cancellationToken))
            .Where(invoice => invoice.WarehouseId == warehouseId)
            .ToList();
        var owing = (await BalancedAsync(sold, cancellationToken))
            .Where(row => row.Balance.Outstanding > 0m)
            .ToList();
        var names = await parties.GetNamesAsync([.. owing.Select(row => row.Invoice.CustomerId).Distinct()], cancellationToken);

        return Result.Success(new SoldUnpaid(
            asked.Value,
            [.. owing.GroupBy(row => row.Balance.Gross.Currency)
                .OrderBy(group => group.Key.Code != profile.BaseCurrency.Code)
                .ThenBy(group => group.Key.Code, StringComparer.Ordinal)
                .Select(group => new Money(group.Sum(row => row.Balance.Outstanding), group.Key))],
            [.. owing.OrderByDescending(row => row.Invoice.Number, StringComparer.Ordinal)
                .Select(row => new SoldUnpaidInvoice(
                    row.Invoice.InvoiceId,
                    row.Invoice.Number,
                    row.Invoice.CustomerId,
                    names.GetValueOrDefault(row.Invoice.CustomerId, row.Invoice.CustomerId.ToString()),
                    row.Balance.Gross,
                    row.Balance.Outstanding))]));
    }

    public async Task<IReadOnlyList<InvoiceBalance>> BalancesAsync(
        IReadOnlyCollection<Guid> invoiceIds,
        CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);
        var found = (await invoices.GetManyAsync(invoiceIds, cancellationToken))
            .Where(invoice => !scope.IsRestricted || (invoice.WarehouseId is { } shop && scope.Allows(shop)))
            .ToList();
        return [.. (await BalancedAsync(found, cancellationToken)).Select(row => row.Balance)];
    }

    private async Task<List<(InvoiceBalanceInfo Invoice, InvoiceBalance Balance)>> BalancedAsync(
        IReadOnlyCollection<InvoiceBalanceInfo> found,
        CancellationToken cancellationToken)
    {
        var paid = await receivables.PaidAsync([.. found.Select(invoice => invoice.InvoiceId)], cancellationToken);
        return
        [
            .. found.Select(invoice =>
            {
                var received = paid.GetValueOrDefault(invoice.InvoiceId);
                return (invoice, new InvoiceBalance(
                    invoice.InvoiceId,
                    invoice.Gross,
                    invoice.Credited.Amount,
                    received,
                    invoice.Gross.Amount - invoice.Credited.Amount - received));
            }),
        ];
    }
}
