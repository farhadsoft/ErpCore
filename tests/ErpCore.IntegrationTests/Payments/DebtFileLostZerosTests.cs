using ErpCore.Modules.Payments.Application.DebtFile;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>The tax IDs a number of a spreadsheet may have been, by the lengths of the company's country (ERPCO-958).</summary>
public sealed class DebtFileLostZerosTests
{
    [Theory]
    [InlineData("AZ", "12345678", "0012345678")]
    [InlineData("AZ", "1400057421", "")]
    [InlineData("PL", "12345678", "0012345678")]
    [InlineData("UA", "1234567", "01234567 0001234567")]
    [InlineData("UA", "12345678", "0012345678")]
    [InlineData("DE", "1234567", "001234567")]
    [InlineData("GE", "1234567", "")]
    public void Zeros_are_put_back_up_to_the_lengths_of_the_country(string country, string number, string expected) =>
        Assert.Equal(expected, string.Join(' ', DebtFileReader.WithLostZeros(number, country)));
}
