using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>Draft while its lines are edited; posted once, when it becomes the movements that correct the balances.</summary>
internal enum StockCountStatus
{
    Draft,
    Posted,
}

/// <summary>
/// A physical count of one warehouse. A draft accepts lines and changes them; posting it posts one adjustment per difference against
/// the book quantity each line kept (decision 121) and links the count to the document that did it. A posted count never changes again.
/// </summary>
internal sealed class StockCount : ITenantOwned
{
    private StockCount()
    {
    }

    public StockCountId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public WarehouseId WarehouseId { get; private set; }

    public StockCountStatus Status { get; private set; }

    public Guid? DocumentId { get; private set; }

    /// <summary>The number of the count (series IV), taken when it is posted; a count posted before numbers existed has none.</summary>
    public string? Number { get; private set; }

    /// <summary>The company's date the count was posted (UTC for a company with no zone of its own); it never changes once the number is set.</summary>
    public DateOnly? DocumentDate { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    /// <summary>Goes up with every save of the lines and with the posting, so a screen that holds an older one is refused.</summary>
    public int Version { get; private set; }

    /// <summary>The employee who counted, chosen or the signed-in user's own; fixed at posting.</summary>
    public Guid? EmployeeId { get; private set; }

    /// <summary>The employee's name as it was when the count was posted; a later rename does not change it.</summary>
    [PersonalData]
    public string? EmployeeName { get; private set; }

    public bool IsDraft => Status == StockCountStatus.Draft;

    public static StockCount Create(TenantId tenantId, WarehouseId warehouseId, DateTimeOffset now) =>
        new()
        {
            Id = StockCountId.New(),
            TenantId = tenantId,
            WarehouseId = warehouseId,
            Status = StockCountStatus.Draft,
            CreatedAt = now,
            Version = 1,
        };

    /// <summary>True when the caller names a version other than the stored one; a caller that names none is taken as it comes.</summary>
    public bool IsStale(int? seen) => seen is { } version && version != Version;

    /// <summary>Records that the lines were replaced, under the count's row lock.</summary>
    public void Touch() => Version++;

    /// <summary>Names the employee who counted, before the count is posted; a posted count keeps them for good.</summary>
    public void StampEmployee(Guid employeeId, string employeeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(employeeName);
        EmployeeId = employeeId;
        EmployeeName = employeeName;
    }

    /// <summary>Marks the count posted, numbers it and links the movements that recorded its adjustments, if there were any.</summary>
    public Result Post(Guid? documentId, string number, DateOnly documentDate, DateTimeOffset now)
    {
        if (!IsDraft)
        {
            return Result.Failure(new Error("inventory.count_posted", "The stock count is already posted."));
        }

        if (EmployeeId is null || string.IsNullOrWhiteSpace(EmployeeName))
        {
            throw new InvalidOperationException("A count is posted by an employee: stamp it first.");
        }

        Status = StockCountStatus.Posted;
        DocumentId = documentId;
        Number = number;
        DocumentDate = documentDate;
        PostedAt = now;
        Version++;
        return Result.Success();
    }
}

/// <summary>
/// One counted product. The expected quantity is the book quantity kept when the line was first typed, or counted again; the
/// adjustment is measured against it, and posting is refused when the balance is no longer that (decision 121).
/// </summary>
internal sealed class StockCountLine : ITenantOwned
{
    private StockCountLine()
    {
    }

    public StockCountLineId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public StockCountId StockCountId { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>The counted value of the product's characteristic, a series say; empty counts goods without one.</summary>
    public Guid? CharacteristicId { get; private set; }

    public decimal CountedQuantity { get; private set; }

    public decimal? ExpectedQuantity { get; private set; }

    public static StockCountLine Create(
        TenantId tenantId,
        StockCountId stockCountId,
        Guid productId,
        decimal countedQuantity,
        decimal? expectedQuantity,
        Guid? characteristicId = null) =>
        new()
        {
            Id = StockCountLineId.New(),
            TenantId = tenantId,
            StockCountId = stockCountId,
            ProductId = productId,
            CharacteristicId = characteristicId,
            CountedQuantity = countedQuantity,
            ExpectedQuantity = expectedQuantity,
        };
}
