using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

internal readonly record struct EmployeeId(Guid Value) : IStronglyTypedId
{
    public static EmployeeId New() => new(Guid.CreateVersion7());
}
