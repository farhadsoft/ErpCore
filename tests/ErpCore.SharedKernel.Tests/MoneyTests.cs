using ErpCore.SharedKernel;
using FsCheck.Xunit;

namespace ErpCore.SharedKernel.Tests;

public sealed class MoneyTests
{
    [Property(Arbitrary = [typeof(MoneyGenerators)])]
    public bool Addition_is_commutative(Currency currency, Amount a, Amount b) =>
        new Money(a.Value, currency) + new Money(b.Value, currency) == new Money(b.Value, currency) + new Money(a.Value, currency);

    [Property(Arbitrary = [typeof(MoneyGenerators)])]
    public bool Addition_is_associative(Currency currency, Amount a, Amount b, Amount c)
    {
        var (x, y, z) = (new Money(a.Value, currency), new Money(b.Value, currency), new Money(c.Value, currency));
        return (x + y) + z == x + (y + z);
    }

    [Property(Arbitrary = [typeof(MoneyGenerators)])]
    public bool Zero_is_the_identity_of_addition(Currency currency, Amount a)
    {
        var money = new Money(a.Value, currency);
        return money + Money.Zero(currency) == money && Money.Zero(currency) + money == money;
    }

    [Property(Arbitrary = [typeof(MoneyGenerators)])]
    public bool A_money_minus_itself_is_zero(Currency currency, Amount a)
    {
        var money = new Money(a.Value, currency);
        return money - money == Money.Zero(currency);
    }

    [Property(Arbitrary = [typeof(MoneyGenerators)])]
    public bool Negation_is_the_additive_inverse(Currency currency, Amount a)
    {
        var money = new Money(a.Value, currency);
        return money + -money == Money.Zero(currency);
    }

    [Property(Arbitrary = [typeof(MoneyGenerators)])]
    public bool Multiplying_by_two_equals_adding_to_itself(Currency currency, Amount a)
    {
        var money = new Money(a.Value, currency);
        return money.Multiply(2m) == money + money;
    }

    [Property(Arbitrary = [typeof(MoneyGenerators)])]
    public bool Mixing_currencies_always_throws(CurrencyPair currencies, Amount a, Amount b)
    {
        var left = new Money(a.Value, currencies.First);
        var right = new Money(b.Value, currencies.Second);

        return ThrowsMismatch(() => left + right) && ThrowsMismatch(() => left - right);
    }

    [Theory]
    [InlineData("")]
    [InlineData("pln")]
    [InlineData("PL")]
    [InlineData("PLNN")]
    [InlineData("P1N")]
    [InlineData("ПЛН")]
    public void Currency_codes_are_three_uppercase_ASCII_letters(string code) =>
        Assert.Throws<ArgumentException>(() => new Currency(code));

    [Fact]
    public void A_currency_code_cannot_be_null() =>
        Assert.Throws<ArgumentNullException>(() => new Currency(null!));

    private static bool ThrowsMismatch(Func<Money> operation)
    {
        try
        {
            operation();
            return false;
        }
        catch (CurrencyMismatchException)
        {
            return true;
        }
    }
}
