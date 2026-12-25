using System.Globalization;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Authorization;

/// <summary>
/// Which locations a member may see and write in the current company (GH #620): everything, or the warehouses named. A location
/// is a warehouse. A member limited to no warehouse sees nothing of the location data. Scope never adds a right: a permission is
/// checked first.
/// </summary>
public sealed record DataScope
{
    private DataScope(bool isRestricted, IReadOnlyCollection<Guid> warehouseIds)
    {
        IsRestricted = isRestricted;
        WarehouseIds = warehouseIds;
    }

    /// <summary>A member who is not limited, and work that no request asked for.</summary>
    public static DataScope All { get; } = new(false, []);

    /// <summary>A limited member with no warehouse, and a request whose caller could not be resolved.</summary>
    public static DataScope None { get; } = new(true, []);

    public bool IsRestricted { get; }

    /// <summary>The warehouses of a limited member; empty for one who is not limited.</summary>
    public IReadOnlyCollection<Guid> WarehouseIds { get; }

    public static DataScope Only(IEnumerable<Guid> warehouseIds)
    {
        ArgumentNullException.ThrowIfNull(warehouseIds);

        return new DataScope(true, [.. warehouseIds]);
    }

    public bool Allows(Guid warehouseId) => !IsRestricted || WarehouseIds.Contains(warehouseId);

    /// <summary>
    /// The refusal of a date a member may not write, or null (decisions 94 and 149): a member limited to some warehouses writes
    /// today's date only, while one who sees the whole company may choose. <paramref name="today"/> is the company's.
    /// </summary>
    public Error? DateRefusal(DateOnly date, DateOnly today, string code, string field)
    {
        if (!IsRestricted || date == today)
        {
            return null;
        }

        var message = string.Create(
            CultureInfo.InvariantCulture,
            $"You are limited to some warehouses, so you write today's date ({today:yyyy-MM-dd}) only, not {date:yyyy-MM-dd}.");
        return new Error(code, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });
    }
}

/// <summary>
/// The scope of the caller, for an owner endpoint to apply: there is no global query filter. Inside a request whose member cannot
/// be resolved it is <see cref="DataScope.None"/>; a background handler or seeding has <see cref="DataScope.All"/>.
/// </summary>
public interface IDataScope
{
    ValueTask<DataScope> GetAsync(CancellationToken cancellationToken);
}
