using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>
/// The inventory account moves the way the stock value moves (GH #935): below a negative average a receipt can lower the value and an
/// issue can raise it, so the sides follow the sign of the cost. Amounts stay positive.
/// </summary>
public sealed class NegativeCostPostingRulesTests
{
    private const string Stock = "205";
    private const string Cogs = "701";
    private const string Grni = "531";
    private const string Receivables = "211";

    private static readonly Currency Azn = new("AZN");

    private static readonly Chart Chart = new(
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["inventory"] = Stock,
            ["cogs"] = Cogs,
            ["grni"] = Grni,
            ["receivables"] = Receivables,
        },
        new HashSet<string>(StringComparer.Ordinal) { Stock, Cogs, Grni, Receivables });

    [Theory]
    [InlineData(StockMovementKinds.Receipt, 30, Stock, Grni)]
    [InlineData(StockMovementKinds.Receipt, -30, Grni, Stock)]
    [InlineData(StockMovementKinds.Issue, -30, Cogs, Stock)]
    [InlineData(StockMovementKinds.Issue, 30, Stock, Cogs)]
    public void A_stock_movement_takes_its_sides_from_the_sign_of_its_cost(string kind, int cost, string debit, string credit)
    {
        var moved = new StockMoved(
            Guid.CreateVersion7(),
            new TenantId(Guid.CreateVersion7()),
            Guid.CreateVersion7(),
            kind,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            kind == StockMovementKinds.Issue ? -1m : 1m,
            new Money(cost, Azn),
            DateTimeOffset.UnixEpoch,
            null,
            Guid.CreateVersion7(),
            new DateOnly(2027, 1, 1));

        AssertSides(PostingRules.For(moved, Chart, Azn), debit, credit);
    }

    [Theory]
    [InlineData(30, Cogs, Stock)]
    [InlineData(-30, Stock, Cogs)]
    public void An_invoice_takes_the_sides_of_its_cost_from_the_sign(int cost, string debit, string credit)
    {
        var posted = new SalesInvoicePosted(
            Guid.CreateVersion7(),
            new TenantId(Guid.CreateVersion7()),
            "FV/2027/0001",
            new DateOnly(2027, 1, 1),
            Guid.CreateVersion7(),
            Money.Zero(Azn),
            Money.Zero(Azn),
            Money.Zero(Azn),
            [],
            new Money(cost, Azn),
            null);

        AssertSides(PostingRules.For(posted, Chart, Azn), debit, credit);
    }

    [Theory]
    [InlineData(30, Stock, Cogs)]
    [InlineData(-30, Cogs, Stock)]
    public void A_credit_note_mirrors_its_invoice_for_either_sign(int cost, string debit, string credit)
    {
        var posted = new SalesCreditNotePosted(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            new TenantId(Guid.CreateVersion7()),
            "KOR/2027/0001",
            new DateOnly(2027, 1, 1),
            Guid.CreateVersion7(),
            Money.Zero(Azn),
            Money.Zero(Azn),
            Money.Zero(Azn),
            [],
            new Money(cost, Azn),
            null);

        AssertSides(PostingRules.For(posted, Chart, Azn), debit, credit);
    }

    private static void AssertSides(Result<JournalPosting> posting, string debit, string credit)
    {
        Assert.True(posting.IsSuccess);
        Assert.Collection(
            posting.Value.Lines,
            line =>
            {
                Assert.Equal(debit, line.Account.Value);
                Assert.Equal((30m, 0m), (line.Debit, line.Credit));
            },
            line =>
            {
                Assert.Equal(credit, line.Account.Value);
                Assert.Equal((0m, 30m), (line.Debit, line.Credit));
            });
    }
}
