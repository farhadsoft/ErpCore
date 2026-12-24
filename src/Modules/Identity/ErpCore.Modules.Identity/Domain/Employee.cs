using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>
/// Who did the work, by name. Only the name is kept about the person: a shop or warehouse and a sign-in may be linked. Nobody is
/// deleted, only deactivated, because documents name them.
/// </summary>
internal sealed class Employee : ITenantOwned
{
    public const int MaxNameLength = 100;

    // EF Core materializes the entity through this constructor and the private setters.
    private Employee()
    {
        Name = string.Empty;
    }

    public Employee(TenantId tenantId, string name, Guid? warehouseId = null, Guid? userId = null, bool isActive = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Id = EmployeeId.New();
        TenantId = tenantId;
        Name = name;
        WarehouseId = warehouseId;
        UserId = userId;
        IsActive = isActive;
    }

    public EmployeeId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    [PersonalData]
    public string Name { get; private set; }

    /// <summary>The shop or warehouse the person works in; an id in Inventory, checked when saved.</summary>
    public Guid? WarehouseId { get; private set; }

    /// <summary>The sign-in that is this person, at most one per user and company.</summary>
    public Guid? UserId { get; private set; }

    public bool IsActive { get; private set; }

    public void Change(string name, Guid? warehouseId, Guid? userId, bool isActive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Name = name;
        WarehouseId = warehouseId;
        UserId = userId;
        IsActive = isActive;
    }
}
