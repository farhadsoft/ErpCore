using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Domain;

internal readonly record struct EntityOverlayVersionId(Guid Value) : IStronglyTypedId
{
    public static EntityOverlayVersionId New() => new(Guid.CreateVersion7());
}
