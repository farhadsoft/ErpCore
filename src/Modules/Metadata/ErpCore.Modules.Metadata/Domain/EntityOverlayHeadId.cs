using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Domain;

internal readonly record struct EntityOverlayHeadId(Guid Value) : IStronglyTypedId
{
    public static EntityOverlayHeadId New() => new(Guid.CreateVersion7());
}
