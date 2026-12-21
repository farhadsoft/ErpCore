namespace ErpCore.SharedKernel;

/// <summary>Thrown when two <see cref="Money"/> values in different currencies are combined.</summary>
public sealed class CurrencyMismatchException(Currency left, Currency right)
    : InvalidOperationException($"Cannot combine amounts in {left} and {right}.")
{
    public Currency Left { get; } = left;

    public Currency Right { get; } = right;
}
