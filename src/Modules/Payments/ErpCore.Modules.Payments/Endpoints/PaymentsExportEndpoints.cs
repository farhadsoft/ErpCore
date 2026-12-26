using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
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
                DateOnly? from,
                DateOnly? to,
                string? format,
                string? csv,
                IPaymentsService payments,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var result = await payments.ListAsync(invoiceId, cancellationToken, from, to);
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
                        ]),
                    ],
                    null);
                return await ListExport.FileAsync(
                    "payments.payments",
                    table,
                    result.Value.Count,
                    format,
                    csv,
                    new { invoiceId, from, to },
                    audit.RecordAsync,
                    cancellationToken);
            })
            .RequirePermission(PaymentsPermissions.Read)
            .RequirePermission(ReportingPermissions.Export)
            .ScopeFiltered()
            .WithSummary("Downloads the payments and refunds, newest first, as CSV or XLSX")
            .WithDescription("The payment list's filters: invoiceId, and from/to (yyyy-MM-dd, inclusive) on the date. The amount of a refund is negative. An undo is of kind `payment_undo` or `refund_undo`, has the opposite amount of the row it takes back, and names that row and the reason.");

        return group;
    }
}
