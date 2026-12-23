using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>A draft has no number and moves no stock; a posted document has its movements and never changes again.</summary>
internal enum StockDocumentStatus
{
    Draft,
    Posted,
}

/// <summary>The kinds a stock document can have.</summary>
internal static class StockDocumentKinds
{
    /// <summary>A document older than the headers whose movements did not tell what it was.</summary>
    public const string Legacy = "legacy";

    public static IReadOnlyList<string> All { get; } =
        [StockMovementKinds.Receipt, StockMovementKinds.Issue, StockMovementKinds.Transfer, Legacy];
}

/// <summary>The number series of the stock documents; a series is also its own prefix (<c>MD/2026/0001</c>).</summary>
internal static class StockDocumentSeries
{
    public const string Receipt = "MD";

    public const string Issue = "MX";

    public const string Transfer = "YR";

    public const string Count = "IV";

    public static string Of(string kind) => kind switch
    {
        StockMovementKinds.Receipt => Receipt,
        StockMovementKinds.Issue => Issue,
        StockMovementKinds.Transfer => Transfer,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only a receipt, an issue or a transfer is a stock document."),
    };
}

/// <summary>
/// The header of a receipt, an issue or a transfer; its id is the document id its movements carry. Once posted, its number, kind, date,
/// warehouses and status cannot change and the row cannot be deleted: the trigger <c>guard_stock_documents</c> refuses it for every role.
/// A document older than the headers has no number, and the kind <c>legacy</c> when its movements did not tell which one it was.
/// </summary>
internal sealed class StockDocument : ITenantOwned
{
    private StockDocument()
    {
        Kind = string.Empty;
    }

    public StockDocumentId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Kind { get; private set; }

    public StockDocumentStatus Status { get; private set; }

    public string? Number { get; private set; }

    /// <summary>The UTC date of posting.</summary>
    public DateOnly DocumentDate { get; private set; }

    public WarehouseId WarehouseId { get; private set; }

    /// <summary>The receiving warehouse of a transfer; the other kinds have none.</summary>
    public WarehouseId? TargetWarehouseId { get; private set; }

    /// <summary>Free text, so it may name a person.</summary>
    [PersonalData]
    public string? Comment { get; private set; }

    public bool DeletionMarked { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? PostedBy { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    /// <summary>A document created and posted in one step.</summary>
    public static StockDocument CreatePosted(
        StockDocumentId id,
        TenantId tenantId,
        string kind,
        string number,
        DateOnly documentDate,
        WarehouseId warehouseId,
        WarehouseId? targetWarehouseId,
        Guid? userId,
        DateTimeOffset postedAt) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            Kind = kind,
            Status = StockDocumentStatus.Posted,
            Number = number,
            DocumentDate = documentDate,
            WarehouseId = warehouseId,
            TargetWarehouseId = targetWarehouseId,
            CreatedBy = userId,
            CreatedAt = postedAt,
            PostedBy = userId,
            PostedAt = postedAt,
        };
}
