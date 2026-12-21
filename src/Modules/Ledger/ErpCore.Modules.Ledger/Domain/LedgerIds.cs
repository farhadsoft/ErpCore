using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Domain;

internal readonly record struct AccountId(Guid Value) : IStronglyTypedId
{
    public static AccountId New() => new(Guid.CreateVersion7());
}

internal readonly record struct AccountRoleId(Guid Value) : IStronglyTypedId
{
    public static AccountRoleId New() => new(Guid.CreateVersion7());
}

internal readonly record struct PostingFailureId(Guid Value) : IStronglyTypedId
{
    public static PostingFailureId New() => new(Guid.CreateVersion7());
}
