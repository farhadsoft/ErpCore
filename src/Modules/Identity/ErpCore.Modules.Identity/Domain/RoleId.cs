using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

internal readonly record struct RoleId(Guid Value) : IStronglyTypedId
{
    public static RoleId New() => new(Guid.CreateVersion7());
}
