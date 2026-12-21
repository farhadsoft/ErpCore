using ErpCore.SharedKernel;

namespace ErpCore.Modules.Parties.Domain;

internal readonly record struct PartyId(Guid Value) : IStronglyTypedId
{
    public static PartyId New() => new(Guid.CreateVersion7());
}

internal readonly record struct PartyAddressId(Guid Value) : IStronglyTypedId
{
    public static PartyAddressId New() => new(Guid.CreateVersion7());
}

internal readonly record struct PartyContactId(Guid Value) : IStronglyTypedId
{
    public static PartyContactId New() => new(Guid.CreateVersion7());
}

internal readonly record struct PartyGroupId(Guid Value) : IStronglyTypedId
{
    public static PartyGroupId New() => new(Guid.CreateVersion7());
}
