using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Infrastructure;

/// <summary>The month end page's figures of stock, receivables and sales: the same reads as the reports, each beside its account.</summary>
internal sealed partial class ReportService
{
    public async Task<Result<MonthEndView>> MonthEndAsync(MonthEndQuery query, CancellationToken cancellationToken)
    {
        var currency = await CurrencyAsync(cancellationToken);
        var (first, last) = (query.Month.First, query.Month.Last);

        MonthEndSides? value = null, owed = null, net = null, vat = null;
        if (query.IncludeStockValue)
        {
            value = await StockValueAsync();
            value = value.Matches ? value : await StockValueAsync();
        }

        if (query.IncludeReceivables)
        {
            // This read repeats itself when the two sides differ.
            var report = await ReceivablesAsync(new ReceivablesReportQuery(last, null, 1, null), cancellationToken);
            if (report.IsFailure)
            {
                return Result.Failure<MonthEndView>(report.Error!);
            }

            owed = new MonthEndSides(report.Value.Totals.Total, report.Value.Reconciliation.Ledger);
        }

        if (query.IncludeSales)
        {
            var sold = await SoldInMonthAsync();
            if (sold is { Net.Matches: false } or { Vat.Matches: false })
            {
                sold = await SoldInMonthAsync();
            }

            if (sold is null)
            {
                return Result.Failure<MonthEndView>(MixedCurrency);
            }

            (net, vat) = (sold.Net, sold.Vat);
        }

        return Result.Success(new MonthEndView(
            query.Month,
            currency.Code,
            [
                new(1, "stockValue", value),
                new(2, "receivables", owed),
                new(3, "salesNet", net),
                new(4, "salesVat", vat),
            ]));

        async Task<MonthEndSides> StockValueAsync()
        {
            var summary = await stock.SummaryAsOfAsync(last, cancellationToken);
            var turnover = await ledger.TurnoverAsync("inventory", null, last, cancellationToken);
            return new MonthEndSides(summary.Value.Amount, turnover.Debit - turnover.Credit);
        }

        // Null: a document is in another currency.
        async Task<SoldInMonth?> SoldInMonthAsync()
        {
            var sums = await sales.PostedTotalsAsync(new PostedTotalsQuery(first, last, PostedTotalsBy.Month), cancellationToken);
            if (sums.Any(sum => !string.Equals(sum.Currency, currency.Code, StringComparison.Ordinal)))
            {
                return null;
            }

            var revenue = await ledger.TurnoverAsync("revenue", first, last, cancellationToken);
            var output = await ledger.TurnoverAsync("vat_output", first, last, cancellationToken);
            return new SoldInMonth(
                new MonthEndSides(sums.Sum(sum => sum.Net), revenue.Credit - revenue.Debit),
                new MonthEndSides(sums.Sum(sum => sum.Vat), output.Credit - output.Debit));
        }
    }

    private sealed record SoldInMonth(MonthEndSides Net, MonthEndSides Vat);
}
