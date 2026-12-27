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
                string? format,
                string? csv,
                IPaymentsService payments,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var result = await payments.ListAsync(invoiceId, cancellationToken, from, to, openingDebtId);
                if (result.IsFailure)
                {
                    return PaymentsProblems.Failure(result.Error!);
                }

                var table = new ExportTable(
                    "Payments",
                    "payments",
                    [
                        new ExportColumn("Id", ExportCellKind.Text),
                        new ExportColumn("Kind", ExportCellKind.Text),
                        new ExportColumn("Invoice id", ExportCellKind.Text),
                        new ExportColumn("Payment date", ExportCellKind.Date),
                        new ExportColumn("Method", ExportCellKind.Text),
                        new ExportColumn("Amount", ExportCellKind.Money),
                        new ExportColumn("Currency", ExportCellKind.Text),
                        new ExportColumn("Recorded at", ExportCellKind.Date),
                        new ExportColumn("Reverses id", ExportCellKind.Text),
                        new ExportColumn("Reason", ExportCellKind.Text),
                        new ExportColumn("Order id", ExportCellKind.Text),
                        new ExportColumn("Order number", ExportCellKind.Text),
                        new ExportColumn("Opening debt id", ExportCellKind.Text),
                        new ExportColumn("Old document number", ExportCellKind.Text),
                        new ExportColumn("Customer", ExportCellKind.Text),
                    ],
                    [
                        .. result.Value.Select(payment => (IReadOnlyList<ExportCell>)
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
                        ]),
                    ],
                    null);
                return await ListExport.FileAsync(
                    "payments.payments",
                    table,
                    result.Value.Count,
                    format,
                    csv,
                    new { invoiceId, openingDebtId, from, to },
                    audit.RecordAsync,
                    cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(PaymentsPermissions.Read)
            .RequirePermission(ReportingPermissions.Export)
            .ScopeFiltered()
            .WithSummary("Downloads the payments, refunds and order money, newest first, as CSV or XLSX")
            .WithDescription("The payment list's filters: invoiceId, openingDebtId, and from/to (yyyy-MM-dd, inclusive) on the date. The amount of money given back is negative. Money of a customer order has no invoice id and names its order. A payment of an old debt has no invoice id either and names the debt, the old document number and the customer. An undo is of kind `payment_undo`, `refund_undo`, `advance_undo` or `advance_refund_undo`, has the opposite amount of the row it takes back, and names that row and the reason.");

        return group;
    }
}
