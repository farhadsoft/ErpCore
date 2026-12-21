using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>The key of one remembered command, strongly typed like every entity key.</summary>
public readonly record struct IdempotencyEntryId(Guid Value) : IStronglyTypedId
{
    public static IdempotencyEntryId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}
