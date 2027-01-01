using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>The rows of one method and their money: what was given back and undone is already taken off.</summary>
internal sealed record MethodTotal(string Method, int Count, decimal Amount);

/// <summary>
/// What a money list adds up to over every row its filters ask for, not one page of it. Each method the list can hold has a line, also
/// one without rows, so a reader never has to tell "none" from "not said".
/// </summary>
internal sealed record MethodTotals(string Currency, IReadOnlyList<MethodTotal> Methods)
{
    public int Count => Methods.Sum(line => line.Count);

    public decimal Total => Methods.Sum(line => line.Amount);

    /// <summary>One line per method of <paramref name="methods"/>, in that order, from parts that may name a method more than once or not at all.</summary>
    public static MethodTotals Of(string currency, IReadOnlyList<string> methods, IReadOnlyCollection<MethodTotal> parts) => new(
        currency,
        [
            .. methods.Select(method =>
            {
                var own = parts.Where(part => part.Method == method).ToList();
                return new MethodTotal(method, own.Sum(part => part.Count), own.Sum(part => part.Amount));
            }),
        ]);
}

/// <summary>The <c>method</c> filter of the money lists.</summary>
internal static class MethodFilter
{
    /// <summary>The refusal of a method the list cannot hold, or null; without the refusal such a filter would look like a period without money.</summary>
    public static Error? Refusal(string? method, IReadOnlyList<string> methods) =>
        method is null || methods.Contains(method, StringComparer.Ordinal)
            ? null
            : new Error(
                "payments.method_invalid",
                $"The method filter \"{method}\" is not one of this list. Choose one of: {string.Join(", ", methods)}. Leave it out to see every method.");
}
