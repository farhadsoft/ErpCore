using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>
/// What a warehouse is to the company: the one place that lists the kinds (decision 143). It only labels: no rule reads it, and a
/// kind says nothing about tills or payments.
/// </summary>
internal static class WarehouseKinds
{
    public const string Warehouse = "warehouse";

    public const string Shop = "shop";

    public static IReadOnlyList<string> All { get; } = [Warehouse, Shop];
}

/// <summary>One warehouse: where stock is counted and posted. It is deactivated, never deleted, so old movements keep a valid place.</summary>
internal sealed class Warehouse : ITenantOwned
{
    private Warehouse()
    {
        Code = string.Empty;
        Name = string.Empty;
        Kind = WarehouseKinds.Warehouse;
    }

    public WarehouseId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>One of <see cref="WarehouseKinds"/>.</summary>
    public string Kind { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Warehouse Create(TenantId tenantId, string code, string name, bool isActive, string kind, DateTimeOffset now) =>
        new()
        {
            Id = WarehouseId.New(),
            TenantId = tenantId,
            Code = code.Trim(),
            Name = name.Trim(),
            IsActive = isActive,
            Kind = kind,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };

    public void Update(string code, string name, bool isActive, string kind, DateTimeOffset now)
    {
        Code = code.Trim();
        Name = name.Trim();
        IsActive = isActive;
        Kind = kind;
        Version++;
        UpdatedAt = now;
    }
}
