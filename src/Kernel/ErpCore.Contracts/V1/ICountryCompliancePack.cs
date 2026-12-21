using ErpCore.SharedKernel;

namespace ErpCore.Contracts.V1;

public sealed record InvoiceDocument(Guid InvoiceId, TenantId TenantId, string Number);

public sealed record EInvoiceSubmissionResult(bool Accepted, string? Reference);

public sealed record OfficialReportDescriptor(string ReportId, string Name);

public sealed record ReportParameters(TenantId TenantId, DateOnly PeriodStart, DateOnly PeriodEnd);

/// <summary>Country-specific invoice validation, e-invoice submission and official reports.</summary>
public interface ICountryCompliancePack
{
    /// <summary>ISO 3166-1 alpha-2 country code, for example <c>PL</c>.</summary>
    string CountryCode { get; }

    Task<Result> ValidateInvoiceAsync(InvoiceDocument invoice, CancellationToken cancellationToken);

    Task<EInvoiceSubmissionResult> SubmitEInvoiceAsync(InvoiceDocument invoice, CancellationToken cancellationToken);

    IReadOnlyList<OfficialReportDescriptor> OfficialReports { get; }

    Task<Stream> GenerateReportAsync(string reportId, ReportParameters parameters, CancellationToken cancellationToken);
}
