using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application;

/// <summary>The company's list of the states goods can be in (plan 58): "New", which is built in, and the states the company added.</summary>
internal interface IStockStates
{
    /// <summary>New first, then the company's own states by name, the deactivated ones included.</summary>
    Task<Result<IReadOnlyList<StockStateDto>>> ListAsync(CancellationToken cancellationToken);

    Task<Result<StockStateDto>> CreateAsync(StockStateInput input, CancellationToken cancellationToken);

    /// <summary>Changes a state the company added. New cannot be changed.</summary>
    Task<Result<StockStateDto>> UpdateAsync(Guid id, StockStateInput input, CancellationToken cancellationToken);
}

/// <summary>The body of a state creation or change: <c>{"name":"Defective","canBeSold":true,"isActive":true}</c>. All three are required.</summary>
internal sealed record StockStateInput(string? Name, bool? CanBeSold, bool? IsActive);

/// <summary><c>IsNew</c> marks the built-in state, which a screen words in its own language.</summary>
internal sealed record StockStateDto(Guid Id, string Name, bool CanBeSold, bool IsActive, bool IsNew);
