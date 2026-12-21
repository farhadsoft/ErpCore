using ErpCore.SharedKernel;
using FsCheck;
using FsCheck.Fluent;

namespace ErpCore.SharedKernel.Tests;

/// <summary>A decimal amount within +-10^12 with four decimal places, so sums of a few amounts cannot overflow.</summary>
public readonly record struct Amount(decimal Value);

public readonly record struct CurrencyPair(Currency First, Currency Second);

public static class MoneyGenerators
{
    private static readonly Currency[] Currencies = [new("PLN"), new("UAH"), new("EUR"), new("AZN")];

    private const long MaxUnits = 10_000_000_000_000_000L; // 10^12 with four decimal places

    public static Arbitrary<Currency> Currency() => Gen.Elements(Currencies).ToArbitrary();

    public static Arbitrary<CurrencyPair> DistinctCurrencies() =>
        (from first in Gen.Elements(Currencies)
         from second in Gen.Elements(Currencies).Where(c => c != first)
         select new CurrencyPair(first, second)).ToArbitrary();

    public static Arbitrary<Amount> Amounts() =>
        (from high in Gen.Choose(0, int.MaxValue)
         from low in Gen.Choose(0, int.MaxValue)
         select new Amount((((high * 2_147_483_648L) + low) % ((2 * MaxUnits) + 1) - MaxUnits) / 10_000m)).ToArbitrary();
}
