using ErpCore.Infrastructure.Export;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application.DebtFile;

/// <summary>Old debts from a file, of customers or to suppliers.</summary>
internal interface IOpeningDebtImport
{
    /// <summary>The workbook to fill in, in one of the interface languages; English for any other.</summary>
    Task<Result<ExportFile>> TemplateAsync(PartyRole role, string? language, CancellationToken cancellationToken);

    /// <summary>Checks a file and writes nothing.</summary>
    Task<Result<DebtFilePreview>> PreviewAsync(PartyRole role, byte[] content, bool isCsv, CancellationToken cancellationToken);

    /// <summary>Checks the file again and saves all of its debts or none.</summary>
    Task<Result<DebtFileLoad>> ApplyAsync(PartyRole role, byte[] content, bool isCsv, CancellationToken cancellationToken);
}
