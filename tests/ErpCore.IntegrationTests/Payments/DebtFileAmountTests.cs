using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Application.DebtFile;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>An amount with one mark and three digits after it is not guessed (ERPCO-991, decision 217).</summary>
public sealed class DebtFileAmountTests
{
    [Theory]
    [InlineData("1.250", "1250 1.25", "Write 1250 or 1.25.")]
    [InlineData("1,250", "1250 1.25", "Write 1250 or 1.25.")]
    [InlineData("12.500", "12500 12.5", "Write 12500 or 12.5.")]
    [InlineData("+1.250", "1250 1.25", "Write 1250 or 1.25.")]
    [InlineData("999,000", "999000 999", "Write 999000 or 999.")]
    [InlineData("1.005", "1005", "Write 1005, or an amount with at most two decimals.")]
    public void A_text_with_one_mark_and_three_digits_is_refused_and_says_what_to_write(string typed, string meant, string write)
    {
        foreach (var role in new[] { PartyRole.Customer, PartyRole.Supplier })
        {
            var row = Read(role, new ImportCell(ImportCellKind.Text, typed));

            var error = Assert.Single(row.Errors);
            Assert.Equal(
                ("payments.opening_row_amount_mark", "amount", 2, typed, 2, 0m),
                (error.Code, error.Field, error.Column, error.Typed, row.Number, row.Amount));
            Assert.Equal(meant, string.Join(' ', error.Meant!));
            Assert.StartsWith($"\"{typed}\" ", error.Message, StringComparison.Ordinal);
            Assert.EndsWith(write, error.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(ImportCellKind.Text, "1250", "1250")]
    [InlineData(ImportCellKind.Text, "1250.40", "1250.40")]
    [InlineData(ImportCellKind.Text, "1250,40", "1250.40")]
    [InlineData(ImportCellKind.Text, "1,25", "1.25")]
    // Nobody writes a thousand with a leading 0: taken as before, a quarter.
    [InlineData(ImportCellKind.Text, "0.250", "0.25")]
    [InlineData(ImportCellKind.Text, "0,250", "0.25")]
    [InlineData(ImportCellKind.Text, "1250.000", "1250")]
    // A number cell of a workbook says one value.
    [InlineData(ImportCellKind.Number, "1.25", "1.25")]
    [InlineData(ImportCellKind.Number, "1.250", "1.25")]
    public void Any_other_amount_is_taken_as_before(ImportCellKind kind, string written, string amount)
    {
        var row = Read(PartyRole.Customer, new ImportCell(kind, written));

        Assert.Empty(row.Errors);
        Assert.Equal(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), row.Amount);
    }

    /// <summary>Both marks in one amount, the last one before exactly two digits, have one reading (decision 226).</summary>
    [Theory]
    [InlineData("1.250,00", "1250")]
    [InlineData("1,250.00", "1250")]
    [InlineData("12.500,40", "12500.40")]
    [InlineData(" 1.250.000,50 ", "1250000.50")]
    [InlineData("1,250,000.50", "1250000.50")]
    public void An_amount_with_both_marks_is_read_as_money(string written, string amount)
    {
        foreach (var role in new[] { PartyRole.Customer, PartyRole.Supplier })
        {
            var row = Read(role, new ImportCell(ImportCellKind.Text, written));

            Assert.Empty(row.Errors);
            Assert.Equal(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), row.Amount);
        }
    }

    [Theory]
    [InlineData("1.25,00")]
    [InlineData("1.250,0")]
    [InlineData("1.250,000")]
    [InlineData("1250.000,00")]
    [InlineData("0.250,00")]
    [InlineData("1.250.00")]
    [InlineData("1,250.000,00")]
    public void Both_marks_in_any_other_order_are_no_amount(string written)
    {
        var row = Read(PartyRole.Customer, new ImportCell(ImportCellKind.Text, written));

        Assert.Equal(("payments.opening_row_amount", 0m), (Assert.Single(row.Errors).Code, row.Amount));
    }

    private static DebtFileRow Read(PartyRole role, ImportCell amount)
    {
        ImportCell[] header =
        [
            new(ImportCellKind.Text, role == PartyRole.Customer ? "customer" : "supplier"),
            new(ImportCellKind.Text, "amount"),
        ];
        var sheet = new ImportSheet(header, [new ImportRow(2, [new ImportCell(ImportCellKind.Text, "Sahil"), amount])]);
        return Assert.Single(DebtFileReader.Read(sheet, DebtFileReader.Match(sheet, ImportChoice.None, role), role).Value);
    }
}
