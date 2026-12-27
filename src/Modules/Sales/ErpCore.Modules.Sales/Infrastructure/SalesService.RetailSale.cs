using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The counter sale (ERPCO-512): the retail buyer of a shop stands for whoever walks in, so it never owes anything. Its invoice is posted
/// from its own shop and only together with the payment of all that the order's money did not pay.
/// </summary>
internal sealed partial class SalesService
{
    private static readonly Error NothingToPay = new(
        "sales.retail_nothing_to_pay",
        "Nothing is left to pay on this invoice: post it without a payment.");

    private static Error PaymentOnPosted(Invoice invoice) => new(
        "sales.payment_not_allowed_on_posted",
        $"{invoice.Number} is already posted, so nothing was recorded. Reload it to see what was paid.",
        Extensions: new Dictionary<string, object?> { ["number"] = invoice.Number });

    /// <summary>Why this buyer's invoice cannot be posted from its warehouse, or with a payment, whatever it is worth; null when it can.</summary>
    private async Task<Error?> RetailBuyerRefusalAsync(
        Invoice invoice,
        PartyInfo? buyer,
        InvoicePaymentInput? payment,
        CancellationToken cancellationToken)
    {
        if (invoice.Kind != InvoiceKind.Invoice || buyer?.RetailWarehouseId is not { } shop)
        {
            return payment is null
                ? null
                : OnBuyer(
                    buyer,
                    "sales.payment_not_allowed_for_customer",
                    $"This document is for {buyer?.Name ?? "a customer that was not found"}. A payment is sent only with an invoice for the retail buyer of a shop: post it without the payment.");
        }

        if (shop != invoice.WarehouseId)
        {
            // The caller sees the invoice, so its warehouse may be named; the buyer's own shop is not looked up for them.
            var here = await WarehouseNameAsync(invoice.WarehouseId, cancellationToken);
            return OnBuyer(
                buyer,
                "sales.retail_buyer_other_shop",
                here is null
                    ? $"{buyer.Name} belongs to a shop, and the invoice has no warehouse. Choose the warehouse, or a named customer."
                    : $"{buyer.Name} belongs to another shop, and the invoice is from {here}. Choose the retail buyer of {here}.",
                (WarehouseName, here));
        }

        var shopInUse = (await warehouses.ListActiveIdsAsync(cancellationToken)).Contains(shop);
        if (buyer.IsActive && shopInUse)
        {
            return null;
        }

        // The warehouse first: while it is off, its retail buyer cannot be turned on.
        return OnBuyer(
            buyer,
            "sales.retail_buyer_not_offered",
            shopInUse
                ? $"{buyer.Name} is switched off. Choose a named customer, or ask an administrator to turn it on."
                : $"The warehouse of {buyer.Name} is not in use any more. Ask an administrator to turn it on, or choose another warehouse.",
            (WarehouseName, await WarehouseNameAsync(shop, cancellationToken)),
            ("customerInUse", buyer.IsActive),
            ("warehouseInUse", shopInUse));
    }

    private const string WarehouseName = "warehouseName";

    private async Task<string?> WarehouseNameAsync(Guid? warehouseId, CancellationToken cancellationToken) =>
        warehouseId is { } id
            ? (await warehouses.GetNamesAsync([id], cancellationToken)).GetValueOrDefault(id)
            : null;

    private static Error OnBuyer(PartyInfo? buyer, string code, string message, params (string Name, object? Value)[] facts) =>
        new(
            code,
            message,
            Extensions: new Dictionary<string, object?>(facts.Select(fact => KeyValuePair.Create(fact.Name, fact.Value)))
            {
                ["customerName"] = buyer?.Name,
            });

    /// <summary>Why the payment cannot carry its date, or null: money for an invoice is not taken before the invoice, nor after today.</summary>
    private static Error? RetailPaymentDateRefusal(PartyInfo buyer, DateOnly date, DateOnly issueDate, DateOnly today)
    {
        if (date >= issueDate && date <= today)
        {
            return null;
        }

        var (from, to) = ($"{issueDate:yyyy-MM-dd}", $"{today:yyyy-MM-dd}");
        var message = $"The payment on the invoice for {buyer.Name} is dated {date:yyyy-MM-dd}. Choose a day from the invoice's date ({from}) to today ({to}).";
        return new Error(
            "sales.retail_payment_date_invalid",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/payment/date"] = [message] },
            new Dictionary<string, object?> { ["from"] = from, ["to"] = to });
    }

    /// <summary>
    /// Why a retail invoice with <paramref name="toPay"/> left to pay cannot be posted with this payment, or null. A wrong date
    /// and a wrong amount are told in one answer, so the date waits for the amount, which is known only under the order's locks. A caller
    /// who may not read payments is told of the date alone: with both, a date that is always refused would let them try out amounts
    /// until one is right. Only the extension <see cref="ToPay"/> says how much is left; the route takes it out for that caller.
    /// </summary>
    private static Error? RetailPaymentRefusal(
        decimal toPay, PartyInfo buyer, InvoicePaymentInput? payment, DateOnly paidOn, DateOnly issueDate, DateOnly today)
    {
        if (toPay <= 0m)
        {
            return payment is null ? null : NothingToPay;
        }

        if (payment is null)
        {
            return OnBuyer(
                buyer,
                "sales.retail_buyer_full_payment_required",
                $"An invoice for {buyer.Name} is posted together with its payment. Enter how it was paid and the amount, then post it again.");
        }

        var misdated = RetailPaymentDateRefusal(buyer, paidOn, issueDate, today);
        if (payment.Amount == toPay || (misdated is not null && !payment.CallerReadsPayments))
        {
            return misdated;
        }

        var message = $"The payment is {DecimalText.Amount(payment.Amount)}, which is not the whole amount left to pay on the invoice for {buyer.Name}. Reload it and check the amount.";
        var unequal = new Error(
            "sales.retail_payment_must_equal_total",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/payment/amount"] = [message] },
            new Dictionary<string, object?> { [ToPay] = DecimalText.Amount(toPay) });
        return misdated is null ? unequal : RefusalMerge.Together(misdated, unequal);
    }

    /// <summary>The name of the refusal's extension that carries the amount left to pay.</summary>
    internal const string ToPay = "toPay";
}
