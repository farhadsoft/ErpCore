using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

internal sealed record ProductCharacteristicInput(string? Value);

internal sealed record ProductCharacteristicChange(string? Value, bool? IsActive, int Version);

internal sealed record ProductCharacteristicView(Guid Id, string Value, bool IsActive, int Version);

/// <summary>The values of one product as the product card keeps them.</summary>
internal interface IProductCharacteristicService
{
    Task<Result<IReadOnlyList<ProductCharacteristicView>>> ListAsync(Guid productId, CancellationToken cancellationToken);

    Task<Result<ProductCharacteristicView>> CreateAsync(
        Guid productId,
        ProductCharacteristicInput input,
        CancellationToken cancellationToken);

    Task<Result<ProductCharacteristicView>> UpdateAsync(
        Guid productId,
        Guid id,
        ProductCharacteristicChange input,
        CancellationToken cancellationToken);
}
