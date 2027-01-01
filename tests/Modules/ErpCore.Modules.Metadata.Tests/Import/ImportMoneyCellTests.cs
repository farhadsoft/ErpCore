using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Metadata.Application.Import;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Tests.Import;

/// <summary>A money amount of a product or customer file that can be read two ways is refused, not guessed (decision 217).</summary>
public sealed class ImportMoneyCellTests
{
    private static readonly Currency Manat = new("AZN");

    private static readonly ImportField Deposit = new(
        new JsonObject { ["name"] = "x_deposit", ["type"] = "money", ["label"] = new JsonObject { ["en"] = "Deposit" } },
        supported: true,
        textOnly: false);

    [Theory]
    [InlineData("1.250", "1250 1.25", "Write 1250 or 1.25.")]
    [InlineData("1,250", "1250 1.25", "Write 1250 or 1.25.")]
    [InlineData("12.500", "12500 12.5", "Write 12500 or 12.5.")]
    [InlineData("1.255", "1255", "Write 1255, or an amount with at most two decimals.")]
    public void A_text_amount_with_one_mark_before_three_digits_is_refused_with_what_to_write(string typed, string meant, string write)
    {
        var (value, problem) = ImportCells.Read(Deposit, new ImportCell(ImportCellKind.Text, typed), Manat);

        Assert.Null(value);
        Assert.Equal("metadata.import_amount_mark", problem!.Code);
        Assert.Equal(meant.Split(' '), Assert.IsAssignableFrom<IReadOnlyList<string>>(problem.Extensions!["meant"]));
        Assert.StartsWith($"\"{typed}\" ", problem.Message, StringComparison.Ordinal);
        Assert.EndsWith(write, problem.Message, StringComparison.Ordinal);
    }

    /// <summary>A number cell of a workbook says one value, whatever it looks like.</summary>
    [Theory]
    [InlineData(ImportCellKind.Text, "1250", "1250")]
    [InlineData(ImportCellKind.Text, "1250.40", "1250.40")]
    [InlineData(ImportCellKind.Text, "1250,40", "1250.40")]
    [InlineData(ImportCellKind.Text, "1,25", "1.25")]
    [InlineData(ImportCellKind.Text, "0.250", "0.250")]
    [InlineData(ImportCellKind.Number, "1.25", "1.25")]
    [InlineData(ImportCellKind.Number, "1.255", "1.255")]
    public void Any_other_amount_is_passed_on_as_before(ImportCellKind kind, string typed, string amount)
    {
        var (value, problem) = ImportCells.Read(Deposit, new ImportCell(kind, typed), Manat);

        Assert.Null(problem);
        Assert.Equal((amount, "AZN"), (value!["amount"]!.GetValue<string>(), value["currency"]!.GetValue<string>()));
    }
}
