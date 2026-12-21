using ErpCore.Api.Demo;
using ErpCore.Infrastructure.Configuration;
using ErpCore.Modules.Parties.Domain;
using Microsoft.Extensions.Configuration;

namespace ErpCore.IntegrationTests.Host;

/// <summary>The demo company per locale: no database, only the profile table the seeder reads.</summary>
public sealed class DemoProfileTests
{
    private static DemoProfile Resolve(string? locale)
    {
        var values = new Dictionary<string, string?>();
        if (locale is not null)
        {
            values[DemoProfile.ConfigurationKey] = locale;
        }

        return DemoProfile.Resolve(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
    }

    [Fact]
    public void No_locale_is_the_Polish_demo_company_it_always_was()
    {
        var profile = Resolve(null);

        Assert.Equal("PL", profile.Country);
        Assert.Equal("PLN", profile.Currency);
        Assert.Equal("23", profile.VatRate);
        Assert.Equal("Demo Sp. z o.o.", profile.CompanyName);
        Assert.Equal("1234563218", profile.CompanyTaxId);
    }

    [Theory]
    [InlineData("az", "AZ", "AZN", "18")]
    [InlineData("uk", "UA", "UAH", "20")]
    [InlineData("pl", "PL", "PLN", "23")]
    [InlineData("de", "DE", "EUR", "19")]
    [InlineData("AZ", "AZ", "AZN", "18")]
    public void A_locale_picks_the_country_currency_and_vat_rate_of_its_company(string locale, string country, string currency, string vat)
    {
        var profile = Resolve(locale);

        Assert.Equal(country, profile.Country);
        Assert.Equal(currency, profile.Currency);
        Assert.Equal(vat, profile.VatRate);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("xx")]
    public void A_locale_without_a_demo_company_is_refused_with_the_ones_that_have_one(string locale)
    {
        var refused = Assert.Throws<ConfigurationErrorException>(() => Resolve(locale));

        Assert.Contains(DemoProfile.ConfigurationKey, refused.Message, StringComparison.Ordinal);
        Assert.Contains("az", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("az")]
    [InlineData("uk")]
    [InlineData("de")]
    public void Every_tax_id_of_a_profile_passes_the_checksum_of_its_country(string locale)
    {
        var profile = Resolve(locale);

        foreach (var taxId in new[] { profile.CompanyTaxId, profile.FirstCustomer.TaxId, profile.SecondCustomer.TaxId })
        {
            var result = TaxIds.Normalize(profile.Country, PartyKind.Legal, taxId);

            Assert.True(result.IsSuccess, $"{locale}: {taxId} is not a valid {profile.Country} tax id");
            Assert.Equal(taxId, result.Value);
        }
    }

    [Fact]
    public void The_demo_names_differ_between_the_customers_of_a_profile()
    {
        foreach (var locale in DemoProfile.Locales)
        {
            var profile = Resolve(locale);

            Assert.NotEqual(profile.FirstCustomer.Name, profile.SecondCustomer.Name);
            Assert.NotEqual(profile.FirstCustomer.TaxId, profile.SecondCustomer.TaxId);
        }
    }
}
