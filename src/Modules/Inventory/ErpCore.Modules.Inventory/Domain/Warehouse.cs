using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>One warehouse: where stock is counted and posted. It is deactivated, never deleted, so old movements keep a valid place.</summary>
internal sealed class Warehouse : ITenantOwned
{
    private Warehouse()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    public WarehouseId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public bool IsActive { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Warehouse Create(TenantId tenantId, string code, string name, bool isActive, DateTimeOffset now) =>
        new()
        {
            Id = WarehouseId.New(),
            TenantId = tenantId,
            Code = code.Trim(),
            Name = name.Trim(),
            IsActive = isActive,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };

    public void Update(string code, string name, bool isActive, DateTimeOffset now)
    {
        Code = code.Trim();
        Name = name.Trim();
        IsActive = isActive;
        Version++;
        UpdatedAt = now;
    }
}
