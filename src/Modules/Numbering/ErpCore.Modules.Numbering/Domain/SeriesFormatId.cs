using ErpCore.SharedKernel;

namespace ErpCore.Modules.Numbering.Domain;

internal readonly record struct SeriesFormatId(Guid Value) : IStronglyTypedId
{
    public static SeriesFormatId New() => new(Guid.CreateVersion7());
}
