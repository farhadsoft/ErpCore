using System.Runtime.CompilerServices;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Reporting.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Payments.Endpoints;

/// <summary>
/// The payment list as CSV or XLSX, with the list's own filters. It needs <see cref="PaymentsPermissions.Read"/> and
/// <see cref="ReportingPermissions.Export"/>, and writes one audit row.
/// </summary>
internal static class PaymentsExportEndpoints
{
    public static RouteGroupBuilder MapPaymentsExports(this RouteGroupBuilder group)
    {
        group.MapGet("/payments/export", async (
                Guid? invoiceId,
                Guid? openingDebtId,
                DateOnly? from,
                DateOnly? to,
                string? method,
                string? format,
                string? csv,
                IPaymentsService payments,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                // Refused before the file starts: once rows are written the answer can no longer say why.
                var only = PaymentsEndpoints.Method(method);
                if (MethodFilter.Refusal(only, PaymentMethods.All) is { } refused)
                {
                    return PaymentsProblems.Failure(refused);
                }

                return await ListExport.RowsAsync(
                    "payments.payments",
                    "payments",
                    PaymentColumns,
                    null,
                    PaymentRowsAsync(payments, invoiceId, openingDebtId, from, to, only, cancellationToken),
                    format,
                    csv,
                    new { invoiceId, openingDebtId, from, to, method = only },
                    audit.RecordAsync,
                    cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(PaymentsPermissions.Read)
            .RequirePermission(ReportingPermissions.Export)
            .ScopeFiltered()
            .WithSummary("Downloads the payments, refunds and order money, newest first, as CSV or XLSX")
            .WithDescription("The payment list's filters: invoiceId, openingDebtId, from/to (yyyy-MM-dd, inclusive) on the date, and method (cash, card or bank). The amount of money given back is negative. Money of a customer order has no invoice id and names its order. A payment of an old debt has no invoice id either and names the debt, the old document number and the customer. Money given back from an advance of the old program names no order: it carries the opening advance id, the old document number and the customer. An undo is of kind `payment_undo`, `refund_undo`, `advance_undo` or `advance_refund_undo`, has the opposite amount of the row it takes back, and names that row and the reason.");

        return group;
    }

    /// <summary>How many rows of the download are read and written at a time.</summary>
    private const int BatchRows = 1_000;

    private static readonly ExportColumn[] PaymentColumns =
    [
        new("Id", ExportCellKind.Text),
        new("Kind", ExportCellKind.Text),
        new("Invoice id", ExportCellKind.Text),
        new("Payment date", ExportCellKind.Date),
        new("Method", ExportCellKind.Text),
        new("Amount", ExportCellKind.Money),
        new("Currency", ExportCellKind.Text),
        new("Recorded at", ExportCellKind.Date),
        new("Reverses id", ExportCellKind.Text),
        new("Reason", ExportCellKind.Text),
        new("Order id", ExportCellKind.Text),
        new("Order number", ExportCellKind.Text),
        new("Opening debt id", ExportCellKind.Text),
        new("Old document number", ExportCellKind.Text),
        new("Customer", ExportCellKind.Text),
        new("Opening advance id", ExportCellKind.Text),
    ];

    /// <summary>The pages of the payment list one behind the other: the same rows in the same order as the list, a page at a time.</summary>
    private static async IAsyncEnumerable<IReadOnlyList<IReadOnlyList<ExportCell>>> PaymentRowsAsync(
        IPaymentsService payments,
        Guid? invoiceId,
        Guid? openingDebtId,
        DateOnly? from,
        DateOnly? to,
        string? method,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        PaymentCursor? after = null;
        do
        {
            var page = await payments.ListPageAsync(BatchRows, after, cancellationToken, invoiceId, from, to, openingDebtId, method);
            yield return [.. page.Value.Rows.Select(PaymentRow)];
            after = page.Value.Next;
        }
        while (after is not null);
    }

    private static IReadOnlyList<ExportCell> PaymentRow(PaymentView payment) =>
    [
        ExportCell.Of(payment.Id),
        ExportCell.Of(payment.Kind),
        ExportCell.Of(payment.InvoiceId),
        ExportCell.Date(payment.PaymentDate),
        ExportCell.Of(payment.Method),
        ExportCell.Money(payment.Amount),
        ExportCell.Of(payment.Currency),
        ExportCell.Instant(payment.CreatedAt),
        ExportCell.Of(payment.ReversesId),
        ExportCell.Of(payment.Reason ?? string.Empty),
        ExportCell.Of(payment.OrderId),
        ExportCell.Of(payment.OrderNumber ?? string.Empty),
        ExportCell.Of(payment.OpeningDebtId),
        ExportCell.Of(payment.OldNumber ?? string.Empty),
        ExportCell.Of(payment.CustomerName ?? string.Empty),
        ExportCell.Of(payment.OpeningAdvanceId),
    ];
}
