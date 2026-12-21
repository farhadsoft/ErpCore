using ErpCore.SharedKernel;

namespace ErpCore.Modules.Numbering.Domain;

internal readonly record struct NumberSeriesId(Guid Value) : IStronglyTypedId
{
    public static NumberSeriesId New() => new(Guid.CreateVersion7());
}
