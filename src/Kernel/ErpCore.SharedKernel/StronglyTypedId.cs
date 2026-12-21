namespace ErpCore.SharedKernel;

/// <summary>
/// Marker for entity identifiers. Every ID is a <c>readonly record struct XId(Guid Value)</c> created with
/// <see cref="Guid.CreateVersion7()"/> (architecture rule 6). Persistence maps it to a <c>uuid</c> column.
/// </summary>
public interface IStronglyTypedId
{
    Guid Value { get; }
}
