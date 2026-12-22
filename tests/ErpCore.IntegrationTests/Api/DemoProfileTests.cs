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

        foreach (var taxId in new[] { profile.CompanyTaxId, profile.FirstCustomer.TaxId!, profile.SecondCustomer.TaxId! })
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

    [Fact]
    public void Every_profile_names_the_same_amount_of_extra_data_and_every_name_is_unique()
    {
        foreach (var locale in DemoProfile.Locales)
        {
            var extras = Resolve(locale).Extras;
            var profile = Resolve(locale);

            Assert.Equal(DemoPlan.CustomerCount - 2, extras.MoreCustomers.Count);
            Assert.Equal(DemoPlan.Products.Count(p => p.IsGoods) - 3, extras.MoreGoods.Count);
            Assert.True(extras.Suppliers.Count >= 3, locale);
            Assert.True(extras.PriceLists.Count >= 2, locale);

            var customers = new[] { profile.FirstCustomer.Name, profile.SecondCustomer.Name }.Concat(extras.MoreCustomers.Select(c => c.Name)).ToList();
            Assert.Equal(customers.Count, customers.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(extras.Suppliers.Count, extras.Suppliers.Distinct(StringComparer.Ordinal).Count());
            Assert.All(extras.MoreGoods.Append(extras.ServiceName).Concat(extras.PriceLists).Concat([extras.SecondWarehouse, extras.Street, extras.City]), value => Assert.False(string.IsNullOrWhiteSpace(value)));
        }
    }

    [Fact]
    public void The_extra_customers_carry_no_tax_id_because_a_made_up_one_would_fail_its_checksum_or_belong_to_somebody()
    {
        foreach (var locale in DemoProfile.Locales)
        {
            Assert.All(Resolve(locale).Extras.MoreCustomers, customer => Assert.Null(customer.TaxId));
        }
    }

    [Fact]
    public void The_plan_is_consistent_every_document_sells_a_known_product_from_stock_that_exists()
    {
        var products = DemoPlan.Products.ToDictionary(p => p.Code, StringComparer.Ordinal);
        var sold = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var invoice in DemoPlan.Invoices)
        {
            Assert.InRange(invoice.Customer, 0, DemoPlan.CustomerCount - 1);
            Assert.True(invoice.DaysAgo > 0 && invoice.DaysAgo <= 90, "an invoice older than 90 days falls out of the ageing report");
            Assert.InRange(invoice.PaidPercent, 0, 100);
            Assert.True(invoice.PaidPercent == 0 || invoice.PayAfterDays < invoice.DaysAgo, "a payment is not dated in the future");

            foreach (var line in invoice.Lines)
            {
                Assert.True(products.ContainsKey(line.Product), line.Product);
                sold[line.Product] = sold.GetValueOrDefault(line.Product) + line.Quantity;
            }
        }

        foreach (var line in DemoPlan.Transfer)
        {
            sold[line.Product] = sold.GetValueOrDefault(line.Product);
            Assert.True(sold[line.Product] + line.Quantity <= products[line.Product].Stock, $"{line.Product}: the transfer needs more than is left");
        }

        foreach (var (code, quantity) in sold.Where(pair => products[pair.Key].IsGoods))
        {
            Assert.True(quantity <= products[code].Stock, $"{code}: sells {quantity} of {products[code].Stock}");
        }

        Assert.DoesNotContain(DemoPlan.Invoices, invoice => invoice.Lines.Count == 0);
        Assert.True(DemoPlan.CreditNote.DaysAgo < DemoPlan.Invoices[DemoPlan.CreditNote.Invoice].DaysAgo);
        Assert.Contains(DemoPlan.Invoices[DemoPlan.CreditNote.Invoice].Lines, line => line.Product == DemoPlan.CreditNote.Product && line.Quantity >= DemoPlan.CreditNote.Quantity);
    }
}
