using ErpCore.SharedKernel;

namespace ErpCore.Modules.Audit.Domain;

internal readonly record struct AuditEntryId(Guid Value) : IStronglyTypedId
{
    public static AuditEntryId New() => new(Guid.CreateVersion7());
}
