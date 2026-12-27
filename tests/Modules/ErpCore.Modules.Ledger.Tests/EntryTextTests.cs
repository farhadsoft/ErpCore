using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>The text of a new journal entry is in the language of the company's book (GH #816, PR 3), and never holds an internal id.</summary>
public sealed class EntryTextTests
{
    private static readonly Currency Azn = new("AZN");

    private static Chart ChartOf(string language) => new(
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["receivables"] = "211",
            ["revenue_goods"] = "601",
            ["cash"] = "221",
            ["bank"] = "223",
            ["inventory"] = "205",
            ["grni"] = "531",
            ["cogs"] = "701",
            ["stock_count_gain"] = "611",
            ["stock_count_loss"] = "731",
            ["opening_balance"] = "000",
            ["expense_transport"] = "711",
            ["expense_other"] = "721",
        },
        new HashSet<string>(StringComparer.Ordinal) { "211", "601", "221", "223", "205", "531", "701", "611", "731", "000", "711", "721" },
        language);

    private static SalesPostingLine Line() => new("goods", "S18", new Money(100m, Azn), new Money(0m, Azn));

    private static SalesInvoicePosted Invoice() => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), "FV/2026/0015", new DateOnly(2026, 12, 23), Guid.CreateVersion7(),
        new Money(100m, Azn), new Money(0m, Azn), new Money(100m, Azn), [Line()], new Money(0m, Azn), null);

    private static SalesCreditNotePosted CreditNote() => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), "KQ/2026/0003", new DateOnly(2026, 12, 23),
        Guid.CreateVersion7(), new Money(100m, Azn), new Money(0m, Azn), new Money(100m, Azn), [Line()], new Money(0m, Azn), null);

    private static PaymentRecorded Payment(string method) => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), Guid.CreateVersion7(), new DateOnly(2026, 12, 23), method,
        new Money(100m, Azn), null);

    private static PaymentRefunded Refund(string method) => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), Guid.CreateVersion7(), new DateOnly(2026, 12, 23), method,
        new Money(100m, Azn), null);

    private static ExpenseRecorded Expense(string category) => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), "XR/2026/0001", category, new DateOnly(2026, 12, 23), "cash",
        new Money(100m, Azn), null);

    private static StockMoved Stock(string kind, decimal cost = 10m) => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), Guid.CreateVersion7(), kind, Guid.CreateVersion7(),
        Guid.CreateVersion7(), 1m, new Money(cost, Azn), DateTimeOffset.UtcNow, null, Guid.CreateVersion7(), new DateOnly(2026, 12, 23));

    [Theory]
    [InlineData("az", "Satış qaiməsi FV/2026/0015")]
    [InlineData("en", "Sales invoice FV/2026/0015")]
    public void An_invoice_describes_itself_in_the_books_language(string language, string expected) =>
        Assert.Equal(expected, PostingRules.For(Invoice(), ChartOf(language), Azn).Value.Description);

    [Theory]
    [InlineData("az", "Kredit qaiməsi KQ/2026/0003")]
    [InlineData("en", "Sales credit note KQ/2026/0003")]
    public void A_credit_note_describes_itself_in_the_books_language(string language, string expected) =>
        Assert.Equal(expected, PostingRules.For(CreditNote(), ChartOf(language), Azn).Value.Description);

    [Theory]
    [InlineData("az", "cash", "FV/2026/0015", "Ödəniş, qaimə FV/2026/0015 (nağd)")]
    [InlineData("az", "bank", "FV/2026/0015", "Ödəniş, qaimə FV/2026/0015 (bank)")]
    [InlineData("en", "cash", "FV/2026/0015", "Payment, invoice FV/2026/0015 (cash)")]
    [InlineData("en", "bank", "FV/2026/0015", "Payment, invoice FV/2026/0015 (bank)")]
    [InlineData("az", "card", "FV/2026/0015", "Ödəniş, qaimə FV/2026/0015 (kart)")]
    [InlineData("en", "card", "FV/2026/0015", "Payment, invoice FV/2026/0015 (card)")]
    [InlineData("az", "cash", null, "Ödəniş (nağd)")]
    [InlineData("en", "bank", null, "Payment (bank)")]
    public void A_payment_names_its_invoice_and_never_its_id(string language, string method, string? number, string expected)
    {
        var payment = Payment(method);
        var text = PostingRules.For(payment, ChartOf(language), Azn, number).Value.Description;

        Assert.Equal(expected, text);
        Assert.DoesNotContain(payment.PaymentId.ToString(), text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("az", "cash", "FV/2026/0015", "Pul qaytarılması, qaimə FV/2026/0015 (nağd)")]
    [InlineData("az", "card", "FV/2026/0015", "Pul qaytarılması, qaimə FV/2026/0015 (kart)")]
    [InlineData("az", "bank", null, "Pul qaytarılması (bank)")]
    [InlineData("en", "card", "FV/2026/0015", "Money returned, invoice FV/2026/0015 (card)")]
    [InlineData("en", "cash", null, "Money returned (cash)")]
    public void Money_given_back_names_its_invoice_and_never_its_id(string language, string method, string? number, string expected)
    {
        var refund = Refund(method);
        var text = PostingRules.For(refund, ChartOf(language), Azn, number).Value.Description;

        Assert.Equal(expected, text);
        Assert.DoesNotContain(refund.RefundId.ToString(), text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("az", "rent", "Xərc XR/2026/0001 (icarə)")]
    [InlineData("az", "salary", "Xərc XR/2026/0001 (əməkhaqqı)")]
    [InlineData("az", "transport", "Xərc XR/2026/0001 (nəqliyyat)")]
    [InlineData("az", "utilities", "Xərc XR/2026/0001 (kommunal)")]
    [InlineData("az", "other", "Xərc XR/2026/0001 (digər)")]
    [InlineData("en", "rent", "Expense XR/2026/0001 (rent)")]
    [InlineData("en", "salary", "Expense XR/2026/0001 (salary)")]
    [InlineData("en", "transport", "Expense XR/2026/0001 (transport)")]
    [InlineData("en", "utilities", "Expense XR/2026/0001 (utilities)")]
    [InlineData("en", "other", "Expense XR/2026/0001 (other)")]
    public void An_expense_names_its_number_and_what_it_was_for(string language, string category, string expected) =>
        Assert.Equal(expected, PostingRules.For(Expense(category), ChartOf(language), Azn).Value.Description);

    [Theory]
    [InlineData("az", StockMovementKinds.Receipt, "Mal mədaxili")]
    [InlineData("az", StockMovementKinds.Issue, "Mal məxarici")]
    [InlineData("en", StockMovementKinds.Receipt, "Stock receipt")]
    [InlineData("en", StockMovementKinds.Issue, "Stock issue")]
    [InlineData("az", StockMovementKinds.Opening, "Malların ilkin qalığı")]
    [InlineData("en", StockMovementKinds.Opening, "Opening stock")]
    public void A_stock_movement_describes_itself_in_the_books_language(string language, string kind, string expected) =>
        Assert.Equal(expected, PostingRules.For(Stock(kind), ChartOf(language), Azn).Value.Description);

    [Theory]
    [InlineData("az", "Malların ilkin qalığının ləğvi")]
    [InlineData("en", "Opening stock cancelled")]
    public void A_cancelled_opening_describes_itself_in_the_books_language(string language, string expected)
    {
        JournalLine[] booked =
        [
            JournalLine.DebitOf(new AccountCode("205"), 10m, Azn),
            JournalLine.CreditOf(new AccountCode("000"), 10m, Azn),
        ];

        var posting = PostingRules.ForOpeningCancel(Stock(StockMovementKinds.OpeningCancel, -10m), booked, Azn, language);

        Assert.Equal(expected, posting.Value.Description);
    }

    [Theory]
    [InlineData("az", "Mal mədaxilinin ləğvi")]
    [InlineData("en", "Stock receipt cancelled")]
    public void A_cancelled_receipt_describes_itself_in_the_books_language(string language, string expected)
    {
        var moved = Stock(StockMovementKinds.ReceiptCancel, -10m) with { ReceiptCost = new Money(10m, Azn) };

        Assert.Equal(expected, PostingRules.For(moved, ChartOf(language), Azn).Value.Description);
    }

    [Theory]
    [InlineData("az", 10, "İnventarizasiya: artıq")]
    [InlineData("az", -10, "İnventarizasiya: əskik")]
    [InlineData("en", 10, "Stock count surplus")]
    [InlineData("en", -10, "Stock count shortage")]
    public void A_count_difference_describes_itself_in_the_books_language(string language, int cost, string expected) =>
        Assert.Equal(expected, PostingRules.For(Stock(StockMovementKinds.CountAdjustment, cost), ChartOf(language), Azn).Value.Description);

    [Theory]
    [InlineData("az", "Storno: Satış qaiməsi FV/2026/0015")]
    [InlineData("en", "Reversal: Satış qaiməsi FV/2026/0015")]
    public void A_reversal_follows_the_old_text(string language, string expected) =>
        Assert.Equal(expected, PostingTexts.Reversal(language, "Satış qaiməsi FV/2026/0015", Guid.CreateVersion7()));

    [Theory]
    [InlineData("az", "Storno: Ödəniş, qaimə FV/2026/0015 (kart)", "Storno: Pul qaytarılması, qaimə FV/2026/0015 (kart)")]
    [InlineData("en", "Reversal: Payment, invoice FV/2026/0015 (card)", "Reversal: Money returned, invoice FV/2026/0015 (card)")]
    public void An_undone_payment_and_an_undone_refund_say_what_is_taken_back(string language, string payment, string refund)
    {
        var paid = PostingRules.For(Payment("card"), ChartOf(language), Azn, "FV/2026/0015").Value;
        var returned = PostingRules.For(Refund("card"), ChartOf(language), Azn, "FV/2026/0015").Value;

        Assert.Equal(payment, PostingTexts.Reversal(language, paid.Description, paid.SourceEventId));
        Assert.Equal(refund, PostingTexts.Reversal(language, returned.Description, returned.SourceEventId));
    }

    [Theory]
    [InlineData("az", "Storno")]
    [InlineData("en", "Reversal")]
    public void The_undo_of_an_old_payment_or_reversal_entry_holds_no_id(string language, string expected)
    {
        var id = Guid.CreateVersion7();

        Assert.Equal(expected, PostingTexts.Reversal(language, $"Payment {id}", id));
        Assert.Equal(expected, PostingTexts.Reversal(language, $"Reversal of entry {id}", id));
        // Another id is not this entry's own: the text is kept.
        Assert.StartsWith($"{expected}: ", PostingTexts.Reversal(language, $"Payment {Guid.CreateVersion7()}", id), StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_old_text_is_cut_to_what_an_entry_holds()
    {
        var text = PostingTexts.Reversal("az", new string('x', 300), Guid.CreateVersion7());

        Assert.Equal(200, text.Length);
    }
}
