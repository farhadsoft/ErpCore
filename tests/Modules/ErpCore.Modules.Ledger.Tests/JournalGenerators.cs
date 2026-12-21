using ErpCore.Modules.Ledger.Domain;
using ErpCore.SharedKernel;
using FsCheck;
using FsCheck.Fluent;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>Lines of an entry that balance by construction: every movement debits one account and credits another by the same amount.</summary>
internal sealed record BalancedLines(IReadOnlyList<JournalLine> Lines);

/// <summary>Lines whose debits exceed their credits by a positive amount.</summary>
internal sealed record UnbalancedLines(IReadOnlyList<JournalLine> Lines);

public static class JournalGenerators
{
    private static readonly Currency[] Currencies = [new("PLN"), new("UAH"), new("EUR"), new("AZN")];

    private static readonly AccountCode[] Accounts =
        [new("100"), new("221"), new("300"), new("401"), new("700"), new("760")];

    private static Gen<decimal> PositiveAmount() =>
        from units in Gen.Choose(1, 2_000_000_000)
        from cents in Gen.Choose(0, 9_999)
        select ((units * 10_000L) + cents) / 10_000m;

    private static Gen<IReadOnlyList<JournalLine>> Movements(Currency currency) =>
        from count in Gen.Choose(1, 6)
        from lines in Gen.ListOf(
            from debit in Gen.Elements(Accounts)
            from credit in Gen.Elements(Accounts)
            from amount in PositiveAmount()
            select (debit, credit, amount),
            count)
        select (IReadOnlyList<JournalLine>)[.. lines.SelectMany(m => new[]
        {
            JournalLine.DebitOf(m.debit, m.amount, currency),
            JournalLine.CreditOf(m.credit, m.amount, currency),
        })];

    internal static Arbitrary<BalancedLines> Balanced() =>
        (from currency in Gen.Elements(Currencies)
         from lines in Movements(currency)
         select new BalancedLines(lines)).ToArbitrary();

    internal static Arbitrary<UnbalancedLines> Unbalanced() =>
        (from currency in Gen.Elements(Currencies)
         from lines in Movements(currency)
         from extra in PositiveAmount()
         from account in Gen.Elements(Accounts)
         select new UnbalancedLines([.. lines, JournalLine.DebitOf(account, extra, currency)])).ToArbitrary();
}
