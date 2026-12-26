using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

internal sealed record ProductCharacteristicInput(string? Value);

internal sealed record ProductCharacteristicChange(string? Value, bool? IsActive, int Version);

internal sealed record ProductCharacteristicView(Guid Id, string Value, bool IsActive, int Version);

/// <summary>Whether to keep a product by its characteristic. Null when the body says nothing, which is refused.</summary>
internal sealed record CharacteristicTrackingInput(bool? IsTracked);

/// <summary>The product's mark and the company switch; its lines name a value only when both are true.</summary>
internal sealed record CharacteristicTrackingView(bool IsTracked, bool IsSwitchedOn);

/// <summary>The values of one product as the product card keeps them.</summary>
internal interface IProductCharacteristicService
{
    Task<Result<CharacteristicTrackingView>> GetTrackingAsync(Guid productId, CancellationToken cancellationToken);

    Task<Result<CharacteristicTrackingView>> SetTrackingAsync(
        Guid productId,
        CharacteristicTrackingInput input,
        CancellationToken cancellationToken);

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
