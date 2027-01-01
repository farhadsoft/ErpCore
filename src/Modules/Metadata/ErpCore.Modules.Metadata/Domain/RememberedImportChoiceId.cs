using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Domain;

internal readonly record struct RememberedImportChoiceId(Guid Value) : IStronglyTypedId
{
    public static RememberedImportChoiceId New() => new(Guid.CreateVersion7());
}
