using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Domain;

internal readonly record struct RecordId(Guid Value) : IStronglyTypedId
{
    public static RecordId New() => new(Guid.CreateVersion7());
}
