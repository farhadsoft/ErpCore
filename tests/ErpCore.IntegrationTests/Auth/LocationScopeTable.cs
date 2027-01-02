using ErpCore.Infrastructure.Authorization;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The class of every guarded <c>/api</c> route for a member limited to some locations (GH #620), written by hand from the approved
/// plan. A line is its HTTP methods and the route after <c>/api</c>. Adding a route, or changing its class, means changing this table.
/// </summary>
internal static class LocationScopeTable
{
    public static readonly string[] Refused =
    [
        "POST /ai/configuration/proposals",
        "GET /ai/status",
        "GET /audit/entries",
        "GET /audit/entries/export",
        "POST /identity/employees",
        "PUT /identity/employees/{employeeId:guid}",
        "GET /identity/members",
        "POST /identity/members/invitations",
        "GET /identity/members/names",
        "GET /identity/members/sign-in-code",
        "POST /identity/members/workers",
        "POST /identity/members/{membershipId:guid}/first-password",
        "POST /identity/members/{membershipId:guid}/disable",
        "POST /identity/members/{membershipId:guid}/invitation/resend",
        "POST /identity/members/{membershipId:guid}/invitation/revoke",
        "PUT /identity/members/{membershipId:guid}/roles",
        "GET PUT /identity/members/{membershipId:guid}/scope",
        "DELETE GET PUT /identity/members/{membershipId:guid}/selling-limit",
        "POST /identity/members/{membershipId:guid}/sessions/revoke",
        "GET PUT /inventory/settings",
        "GET PUT /inventory/settings/warehouse-code",
        "GET /inventory/settings/warehouse-code/preview",
        "POST /inventory/states",
        "PUT /inventory/states/{id:guid}",
        "POST /inventory/warehouses",
        "PUT /inventory/warehouses/{id:guid}",
        "GET POST /ledger/accounts",
        "PUT /ledger/accounts/{code}",
        "GET /ledger/accounts/{code}/entries",
        "GET /ledger/entries",
        "GET /ledger/entries/{id:guid}",
        "POST /ledger/entries/{id:guid}/reverse",
        "GET /ledger/posting-failures",
        "POST /ledger/posting-failures/retry",
        "POST /ledger/posting-failures/{id:guid}/retry",
        "GET /ledger/roles",
        "PUT /ledger/roles/{role}",
        "GET /ledger/trial-balance",
        "GET /ledger/unposted",
        "GET /reporting/dashboard",
        "GET /reporting/dashboard/day",
        "GET /reporting/income-by-product",
        "GET /reporting/income-by-product/export",
        "GET /reporting/month-end",
        "GET /reporting/receivables",
        "GET /reporting/receivables/export",
        "GET /reporting/sales",
        "GET /reporting/sales-by-product",
        "GET /reporting/sales-by-product/export",
        "GET /reporting/sales/export",
        "GET /reporting/stock",
        "GET /reporting/stock/export",
        "GET /reporting/stock/reconciliation",

        // Opening stock is entered once per company, by whoever sets it up.
        "POST /inventory/opening-stock",
        "POST /inventory/opening-stock/{id:guid}/cancel",
        "POST /inventory/receipts/{id:guid}/cancel",
        "POST /inventory/opening-stock/import",
        "POST /inventory/opening-stock/import/apply",
        "POST /inventory/opening-stock/import/columns",
        "GET /inventory/opening-stock/import/goods",
        "GET /inventory/opening-stock/import/template",
        "GET /payments/month-end",
        "GET /payments/unpaid-retail",
        "POST /payments/expense-articles",
        "PUT /payments/expense-articles/{id:guid}",

        // What a company starts with is entered by an administrator for all of it.
        "GET POST /payments/openings",
        "PUT /payments/openings/start-date",
        "POST /payments/openings/{id:guid}/reverse",
        "GET POST /payments/opening-advances",
        "POST /payments/opening-advances/{id:guid}/reverse",
        "POST /payments/opening-advances/{id:guid}/uses",
        "POST /payments/opening-advances/{id:guid}/refunds",
        "GET POST /payments/opening-debts",
        "POST /payments/opening-debts/{id:guid}/reverse",
        "GET POST /payments/supplier-opening-debts",
        "POST /payments/supplier-opening-debts/{id:guid}/reverse",
        "GET /payments/opening-debts/import/template",
        "POST /payments/opening-debts/import",
        "POST /payments/opening-debts/import/apply",
        "POST /payments/opening-debts/import/columns",
        "GET /payments/supplier-opening-debts/import/template",
        "POST /payments/supplier-opening-debts/import",
        "POST /payments/supplier-opening-debts/import/apply",
        "POST /payments/supplier-opening-debts/import/columns",

        // A supplier is owed by the company as a whole, so whoever pays sees all of its shops' goods.
        "GET /payments/payables",
        "GET /payments/payables/{supplierId:guid}",
        "GET POST /payments/supplier-payments",
        "GET /payments/supplier-payments/totals",
        "POST /payments/supplier-payments/{id:guid}/reverse",
    ];

    /// <summary>Open by a named decision: stock of any warehouse, warehouse names as transfer destinations, and the expense articles.</summary>
    public static readonly string[] Open =
    [
        "GET /inventory/balances",
        "GET /inventory/stock",
        "GET /inventory/warehouses",
        "GET /inventory/warehouses/export",
        "GET /payments/expense-articles",
        "GET /payments/shop-expenses/articles",
        // Deliberate (plan 60, H1r): a warehouse may serve any shop, so every shop's orders, with goods only, no price and no customer.
        "GET /sales/orders/transferable",
    ];

    /// <summary>
    /// The handler applies the scope, in sales, payments and search. <see cref="LocationScopeTests"/> has a two-shop check for each.
    /// </summary>
    public static readonly string[] FilteredSales =
    [
        "POST /payments/advance-applications/{id:guid}/reverse",
        "POST /payments/advances/{id:guid}/reverse",
        "GET /payments/advances/held",
        // The end of a shop's day (decision 183): a limited member names one of their own shops.
        "GET /payments/day-totals",
        "GET /payments/day-totals/till",
        "GET /payments/day-totals/unpaid",
        "GET /payments/receivables",
        "GET POST /payments/expenses",
        "POST /payments/expenses/{id:guid}/reverse",
        "GET POST /payments/orders/{orderId:guid}/advances",
        "POST /payments/orders/{orderId:guid}/advances/refunds",
        "GET POST /payments/owner-money",
        "POST /payments/owner-money/{id:guid}/reverse",
        "GET POST /payments/payments",
        "GET /payments/payments/export",
        "GET /payments/payments/totals",
        "POST /payments/payments/{id:guid}/reverse",
        "GET /payments/payments/{id:guid}/take",
        "GET /payments/receivables/{invoiceId:guid}",
        "GET /payments/customers/{id:guid}/debt",
        "POST /payments/customers/{id:guid}/payment",
        "POST /payments/refunds",
        "POST /payments/refunds/{id:guid}/reverse",
        "GET POST /payments/shop-expenses",
        "GET /payments/tills",
        "GET /payments/tills/today",
        "GET POST /payments/till-counts",
        "POST /payments/till-counts/{id:guid}/reason",
        // Money leaves an own till; it may go to any other till of the company.
        "GET POST /payments/transfers",
        "POST /payments/transfers/{id:guid}/reverse",
        "GET POST /sales/invoices",
        "GET /sales/invoices/drafts/count",
        "GET /sales/invoices/export",
        "POST /sales/invoices/preview",
        "POST /sales/invoices/stock-check",
        "GET PUT /sales/invoices/{id:guid}",
        "GET /sales/invoices/{id:guid}/availability",
        "POST /sales/invoices/{id:guid}/credit-notes",
        "POST /sales/invoices/{id:guid}/credit-notes/preview",
        "POST /sales/invoices/{id:guid}/mark-for-deletion",
        "GET /sales/invoices/{id:guid}/pdf",
        "GET /sales/invoices/{id:guid}/pdf-preview",
        "POST /sales/invoices/{id:guid}/post",
        "POST /sales/invoices/{id:guid}/send",
        "POST /sales/invoices/{id:guid}/stock-check",
        "POST /sales/invoices/{id:guid}/unmark-for-deletion",
        "GET /sales/old-price-sales",
        "GET POST /sales/orders",
        "GET /sales/orders/export",
        "DELETE GET PUT /sales/orders/{id:guid}",
        "POST /sales/orders/{id:guid}/invoice",
        "POST /sales/orders/{id:guid}/mark-for-deletion",
        // The goods leave a warehouse of the member's own; they go to the order's shop, which need not be one of theirs.
        "POST /sales/orders/{id:guid}/transfer",
        "POST /sales/orders/{id:guid}/unmark-for-deletion",
        "GET /search/",
    ];

    /// <summary>
    /// The handler applies the scope, in inventory: stock documents, counts and movements. <see cref="LocationScopeTests"/> has a
    /// two-warehouse check for each.
    /// </summary>
    public static readonly string[] FilteredStock =
    [
        "GET POST /inventory/counts",
        "GET /inventory/counts/export",
        "GET /inventory/counts/{id:guid}",
        "PUT /inventory/counts/{id:guid}/lines",
        "POST /inventory/counts/{id:guid}/post",
        "POST /inventory/counts/unposted-documents",
        "GET /inventory/documents",
        "GET POST /inventory/documents/drafts",
        "GET /inventory/documents/drafts/count",
        "GET PUT /inventory/documents/drafts/{id:guid}",
        "POST /inventory/documents/drafts/{id:guid}/mark-for-deletion",
        "POST /inventory/documents/drafts/{id:guid}/post",
        "POST /inventory/documents/drafts/{id:guid}/unmark-for-deletion",
        "GET /inventory/documents/{id:guid}",
        "POST /inventory/documents/{id:guid}/receipts",
        "POST /inventory/documents/{id:guid}/return-confirmations",
        "POST /inventory/documents/{id:guid}/returns",
        "POST /inventory/documents/{id:guid}/write-offs",
        "GET /inventory/warehouses/{id:guid}/open-transfers",
        "POST /inventory/issues",
        "GET /inventory/movements",
        "GET /inventory/movements/export",
        "POST /inventory/receipts",
        "GET /inventory/stock/characteristics",
        "GET /inventory/stock/goods",
        "GET /inventory/transfer-differences",
        "GET /inventory/transfer-differences/export",
        "POST /inventory/transfers",
    ];

    /// <summary>Every route whose handler applies the scope.</summary>
    public static readonly string[] Filtered = [.. FilteredSales, .. FilteredStock];

    public static readonly string[] NotLocationData =
    [
        "GET POST /catalog/price-lists",
        "GET /catalog/barcodes",
        "GET /catalog/price-lists/export",
        "PUT /catalog/price-lists/{id:guid}/items",
        "GET /catalog/price-lists/{id:guid}/price",
        "GET /catalog/price-setting/current-prices",
        "GET POST /catalog/price-setting/documents",
        "DELETE GET PUT /catalog/price-setting/documents/{id:guid}",
        "GET /catalog/price-setting/documents/{id:guid}/check",
        "POST /catalog/price-setting/documents/{id:guid}/post",
        "POST /catalog/price-setting/documents/{id:guid}/unpost",
        "GET /catalog/price-setting/file",
        "GET /catalog/price-setting/file/parts",
        "GET /catalog/price-setting/fill",
        "POST /catalog/price-setting/import",
        "POST /catalog/price-setting/import/columns",
        "GET PUT /catalog/price-settings",
        "GET POST /catalog/product-groups",
        "POST /catalog/product-groups/assign",
        "DELETE PUT /catalog/product-groups/{id:guid}",
        "POST /catalog/product-groups/{id:guid}/move",
        "GET /catalog/products/not-subject",
        "POST /catalog/products/vat-rate",
        "POST /catalog/products/{id:guid}/barcodes",
        "DELETE /catalog/products/{id:guid}/barcodes/{barcodeId:guid}",
        "GET POST /catalog/products/{id:guid}/characteristics",
        "PUT /catalog/products/{id:guid}/characteristics/{valueId:guid}",
        "GET PUT /catalog/products/{id:guid}/characteristic-tracking",
        "POST /catalog/products/{id:guid}/mark-for-deletion",
        "GET /catalog/products/{id:guid}/price-history",
        "POST /catalog/products/{id:guid}/unmark-for-deletion",
        "GET /catalog/products/same-article",
        "GET PUT /catalog/settings/article",
        "GET PUT /catalog/settings/product-code",
        "GET /catalog/settings/product-code/preview",
        "GET /catalog/units",
        "GET /catalog/vat-rates",
        "GET /catalog/vat-rates/export",
        "PUT /catalog/vat-rates/{code}",
        "GET PUT /identity/company",
        "GET /identity/company/calendar",
        "GET PUT /identity/company/display-format",
        "PUT /identity/company/closed-until",
        "PUT /identity/company/legal",
        "PUT /identity/company/logo",
        "PUT /identity/company/payment-term",
        "GET PUT /identity/company/session-lifetime",
        "PUT /identity/company/time-zone",
        "GET /identity/employees",
        "POST /identity/employees/own",
        "GET /identity/me/tenants",
        "GET /identity/roles",
        "GET /inventory/states",
        "GET /metadata/entities",
        "GET /metadata/entities/{name}",
        "GET POST /metadata/entities/{name}/overlay",
        "POST /metadata/entities/{name}/overlay/preview",
        "POST /metadata/entities/{name}/overlay/rollback",
        "GET /metadata/entities/{name}/schema",
        "GET /metadata/entities/{name}/versions",
        "GET POST /metadata/records/{entity}",
        "GET /metadata/records/{entity}/export",
        "POST /metadata/records/{entity}/import",
        "POST /metadata/records/{entity}/import/columns",
        "GET /metadata/records/{entity}/import/template",
        "GET PUT /metadata/records/{entity}/{id:guid}",
        "GET POST /parties/groups",
        "POST /parties/groups/assign",
        "DELETE PUT /parties/groups/{id:guid}",
        "POST /parties/groups/{id:guid}/move",
        "GET /parties/retail-buyers",
        "PUT /parties/retail-buyers/{warehouseId:guid}",
        "GET /parties/{id:guid}",
        "POST /parties/{id:guid}/addresses",
        "DELETE PUT /parties/{id:guid}/addresses/{addressId:guid}",
        "POST /parties/{id:guid}/contacts",
        "DELETE PUT /parties/{id:guid}/contacts/{contactId:guid}",
        "POST /parties/{id:guid}/roles",
        "GET /sales/price-lists",
        "GET /sales/price-lists/{id:guid}/prices",
        "GET /sales/price-rule",
        "GET /sales/vat-status",
        "GET POST /sales/vat-statuses",
    ];

    /// <summary>The table as <c>METHOD /route</c> and class.</summary>
    public static IReadOnlyDictionary<string, DataScopeClass> Expected() =>
        new (string[] Lines, DataScopeClass Class)[]
            {
                (Refused, DataScopeClass.Refused),
                (Open, DataScopeClass.Open),
                (Filtered, DataScopeClass.Filtered),
                (NotLocationData, DataScopeClass.NotLocationData),
            }
            .SelectMany(group => Keys(group.Lines).Select(key => (Key: key, group.Class)))
            .ToDictionary(entry => entry.Key, entry => entry.Class, StringComparer.Ordinal);

    /// <summary>One <c>METHOD /route</c> per method of each line.</summary>
    public static IEnumerable<string> Keys(IEnumerable<string> lines) =>
        lines.SelectMany(line =>
        {
            var words = line.Split(' ');
            return words[..^1].Select(method => $"{method} {words[^1]}");
        });
}
