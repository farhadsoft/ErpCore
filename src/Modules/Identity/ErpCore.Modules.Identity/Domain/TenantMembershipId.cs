using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

internal readonly record struct TenantMembershipId(Guid Value) : IStronglyTypedId
{
    public static TenantMembershipId New() => new(Guid.CreateVersion7());
}
