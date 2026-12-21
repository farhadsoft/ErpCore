namespace ErpCore.SharedKernel;

public readonly record struct TenantId(Guid Value) : IStronglyTypedId
{
    public static TenantId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}
