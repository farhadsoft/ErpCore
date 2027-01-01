using System.Net;
using ErpCore.Infrastructure.Email;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Domain;
using ErpCore.Modules.Sales.Infrastructure;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>The words of the mail that carries an invoice: two names somebody typed, and no web address out of either (ERPCO-1001).</summary>
public sealed class InvoiceMailTests
{
    [Theory]
    [InlineData("Win a prize at https://evil.example/x", "Win a prize at https: //evil. example/x")]
    [InlineData("www.evil.example", "www. evil. example")]
    [InlineData("Pay at evil-pay.com today", "Pay at evil-pay. com today")]
    public void A_web_address_in_the_seller_name_is_broken_apart(string seller, string shown)
    {
        var message = Mail(buyer: "Acme", seller: seller);

        Assert.Equal($"Invoice FV-2026-0001 from {shown}", message.Subject);
        Assert.EndsWith($"\r\n\r\n{shown}", message.Text, StringComparison.Ordinal);
        Assert.EndsWith($"<p>{shown}</p>", WebUtility.HtmlDecode(message.Html), StringComparison.Ordinal);
        Assert.DoesNotContain(seller, message.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_web_address_in_the_buyer_name_is_broken_apart()
    {
        var message = Mail(buyer: "Claim your refund at http://evil.example", seller: "Seller");

        const string Shown = "Claim your refund at http: //evil. example";
        Assert.StartsWith($"Dear {Shown},", message.Text, StringComparison.Ordinal);
        Assert.StartsWith($"<p>Dear {Shown},</p>", WebUtility.HtmlDecode(message.Html), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Kowalski Sp. z o.o.")]
    [InlineData("Müller GmbH & Co. KG")]
    [InlineData("\"Şəfəq\" MMC.")]
    public void A_name_without_a_web_address_is_sent_as_typed(string name)
    {
        var message = Mail(buyer: name, seller: name);

        Assert.Equal($"Invoice FV-2026-0001 from {name}", message.Subject);
        Assert.StartsWith($"Dear {name},", message.Text, StringComparison.Ordinal);
        Assert.EndsWith($"\r\n\r\n{name}", message.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_name_has_its_usual_words()
    {
        var message = Mail(buyer: null, seller: null);

        Assert.Equal("Invoice FV-2026-0001 from ErpCore", message.Subject);
        Assert.StartsWith("Dear customer,", message.Text, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\nThe seller", message.Text, StringComparison.Ordinal);
        Assert.EndsWith("<p>the seller</p>", message.Html, StringComparison.Ordinal);
    }

    private static EmailMessage Mail(string? buyer, string? seller)
    {
        var invoice = Invoice.CreateDraft(
            TenantId.New(),
            InvoiceKind.Invoice,
            Guid.CreateVersion7(),
            new DateOnly(2026, 12, 30),
            saleDate: null,
            Guid.CreateVersion7(),
            new Currency("PLN")).Value;
        var posted = invoice.Post(
            "FV-2026-0001",
            new InvoiceSnapshots(buyer, null, "buyer@acme.example", null, seller, null, null),
            costAmount: 0m,
            exemptAmount: 0m,
            retentionUntil: null,
            new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero),
            Guid.CreateVersion7(),
            "Kassir");
        Assert.True(posted.IsSuccess);

        return InvoiceSender.Message(invoice, "buyer@acme.example", new InvoiceFile([1], "FV-2026-0001.pdf"));
    }
}
