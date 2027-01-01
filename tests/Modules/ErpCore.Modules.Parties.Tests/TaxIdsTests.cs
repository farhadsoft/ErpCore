using ErpCore.Modules.Parties.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Parties.Tests;

/// <summary>
/// The tax ID formats of the first four markets. The checksums are the part that matters: a valid-looking NIP or EDRPOU with one
/// wrong digit is refused before it reaches a document, and the normalization is what makes the uniqueness index catch a duplicate
/// written with dashes or a country prefix.
/// </summary>
public sealed class TaxIdsTests
{
    [Theory]
    [InlineData("PL 111-111-11-11", "1111111111")]
    [InlineData("111-111-11-11", "1111111111")]
    [InlineData("1111111111", "1111111111")]
    [InlineData("2222222222", "2222222222")]
    [InlineData("1234563218", "1234563218")]
    public void A_polish_nip_is_stored_without_prefix_or_separators(string raw, string expected)
    {
        var result = TaxIds.Normalize("PL", PartyKind.Legal, raw);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void A_polish_nip_with_a_wrong_check_digit_is_refused_by_field()
    {
        var result = TaxIds.Normalize("PL", PartyKind.Legal, "111-111-11-12");

        Assert.Equal("parties.tax_id_invalid", result.Error?.Code);
        Assert.Contains("/taxId", result.Error!.Fields!.Keys);
        Assert.Contains("'111-111-11-12' is not a valid tax ID for PL.", result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("00100227", true)]
    [InlineData("00100228", false)]
    public void A_ukrainian_edrpou_checks_its_control_digit(string value, bool valid)
    {
        var result = TaxIds.Normalize("UA", PartyKind.Legal, value);

        Assert.Equal(valid, result.IsSuccess);
    }

    [Theory]
    [InlineData("1234567899", true)]
    [InlineData("1234567890", false)]
    [InlineData("9000000002", true)]
    public void A_ukrainian_rnokpp_checks_its_control_digit(string value, bool valid)
    {
        var result = TaxIds.Normalize("UA", PartyKind.Individual, value);

        Assert.Equal(valid, result.IsSuccess);
    }

    [Fact]
    public void An_ukrainian_legal_entity_does_not_accept_a_personal_number()
    {
        Assert.True(TaxIds.Normalize("UA", PartyKind.Individual, "1234567899").IsSuccess);
        Assert.False(TaxIds.Normalize("UA", PartyKind.Legal, "1234567899").IsSuccess);
    }

    [Theory]
    [InlineData("1234567890", true)]
    [InlineData("123456789", false)]
    [InlineData("12345678901", false)]
    public void An_azerbaijani_voen_is_exactly_ten_digits(string value, bool valid)
    {
        Assert.Equal(valid, TaxIds.Normalize("AZ", PartyKind.Legal, value).IsSuccess);
    }

    [Theory]
    [InlineData("123456789", "DE123456789")]
    [InlineData("DE123456789", "DE123456789")]
    [InlineData("de 123 456 789", "DE123456789")]
    public void A_german_vat_id_is_stored_with_its_prefix(string raw, string expected)
    {
        var result = TaxIds.Normalize("DE", PartyKind.Legal, raw);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void A_german_vat_id_with_eight_digits_is_refused()
    {
        Assert.False(TaxIds.Normalize("DE", PartyKind.Legal, "DE12345678").IsSuccess);
    }

    [Fact]
    public void Another_country_accepts_a_compact_value_up_to_twenty_characters()
    {
        Assert.Equal("ABC123", TaxIds.Normalize("FR", PartyKind.Legal, "abc 123").Value);
        Assert.False(TaxIds.Normalize("FR", PartyKind.Legal, new string('1', 21)).IsSuccess);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_tax_id_is_null_not_an_error(string? raw)
    {
        var result = TaxIds.Normalize("PL", PartyKind.Legal, raw);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    /// <summary>A file does not say the country, so every way the same text can have been stored is asked for.</summary>
    [Theory]
    [InlineData("PL", "123-456-32-18")]
    [InlineData("PL", "PL 1234563218")]
    [InlineData("DE", "123456788")]
    [InlineData("AZ", "1400057421")]
    [InlineData("FR", "fr 12.345")]
    public void What_a_file_says_finds_what_was_stored(string country, string typed)
    {
        var stored = TaxIds.Normalize(country, PartyKind.Legal, typed);

        Assert.True(stored.IsSuccess);
        Assert.Contains(stored.Value, TaxIds.StoredForms(typed));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("-")]
    public void A_cell_without_a_tax_id_has_no_form(string? typed) => Assert.Empty(TaxIds.StoredForms(typed));

    [Theory]
    [InlineData("AZ", "Legal", 10)]
    [InlineData("PL", "Individual", 10)]
    [InlineData("UA", "Legal", 8)]
    [InlineData("UA", "Individual", 10)]
    [InlineData("DE", "Legal", 9)]
    [InlineData("FR", "Legal", null)]
    public void A_country_says_how_many_digits_its_tax_id_has(string country, string kind, int? digits) =>
        Assert.Equal(digits, TaxIds.Digits(country, Enum.Parse<PartyKind>(kind)));
}
