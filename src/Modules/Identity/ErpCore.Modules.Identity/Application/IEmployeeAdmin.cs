using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Application;

/// <summary>The employee list as its endpoints use it. Every call is about the current company.</summary>
internal interface IEmployeeAdmin
{
    Task<IReadOnlyList<EmployeeView>> ListAsync(CancellationToken cancellationToken);

    Task<Result<EmployeeView>> CreateAsync(EmployeeInput input, CancellationToken cancellationToken);

    Task<Result<EmployeeView>> UpdateAsync(Guid employeeId, EmployeeInput input, CancellationToken cancellationToken);

    /// <summary>The signed-in user's own record, name only; refused when they already have one.</summary>
    Task<Result<EmployeeView>> CreateOwnAsync(string? name, CancellationToken cancellationToken);
}

internal sealed record EmployeeInput(string? Name, Guid? WarehouseId, Guid? UserId, bool? IsActive);

internal sealed record EmployeeView(Guid Id, string Name, Guid? WarehouseId, Guid? UserId, bool IsActive);
