using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>One line of a saving: what the company already owed this supplier.</summary>
internal sealed record SupplierOpeningDebtLine(Guid SupplierId, decimal Amount);

/// <summary>An opening debt, or the row that takes one back, which carries the amount negative.</summary>
internal sealed record SupplierOpeningDebtView(
    Guid Id, Guid SupplierId, string SupplierName, DateOnly EntryDate, decimal Amount, string Currency, Guid? ReversesId, string Books);

/// <summary>The answer to a saving: every row of it.</summary>
internal sealed record SupplierOpeningDebtsSaved(IReadOnlyList<SupplierOpeningDebtView> Rows);

/// <summary>What the company owed its suppliers on its start date.</summary>
internal interface ISupplierOpeningDebtService
{
    Task<Result<IReadOnlyList<SupplierOpeningDebtView>>> ListAsync(CancellationToken cancellationToken);

    Task<Result<SupplierOpeningDebtsSaved>> RecordAsync(IReadOnlyList<SupplierOpeningDebtLine> lines, CancellationToken cancellationToken);

    Task<Result<SupplierOpeningDebtView>> ReverseAsync(Guid id, string? reason, CancellationToken cancellationToken);
}
