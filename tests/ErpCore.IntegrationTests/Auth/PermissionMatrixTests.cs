using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Records;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Every permission an /api route checks, route by route. A row names a route, one permission it needs and the status a
/// member holding every permission answers it with. The row's member is refused with 403 by every starter role that lacks the
/// permission (the roles and their permissions are read from the running host, not copied here) and by a role that holds every
/// declared permission except that one, so no neighbouring permission opens the route. The member of that last role then gets the
/// permission as well and the route answers exactly the row's status: the 403 was that permission's and nothing else's.
///
/// <see cref="Every_route_is_in_the_matrix_or_reviewed_as_auth_only"/> compares the rows with what the host maps, every method of
/// every /api route, so a new route, a route whose permission changes, or a route that loses its permission fails until a row says
/// so. Record routes check their entity's permission in the handler; their rows come from the record providers the host registers.
/// </summary>
public sealed class PermissionMatrixTests(PostgresFixture postgres, PermissionMatrixTests.SharedHost host)
    : IAsyncLifetime, IClassFixture<PermissionMatrixTests.SharedHost>, IClassFixture<PostgresFixture>
{
    private const string RecordsPrefix = "/api/metadata/records/{entity}";

    /// <summary>The policy name RequirePermission gives a route: this prefix and the permission.</summary>
    private const string PermissionPrefix = "permission:";

    /// <summary>An entity no module stores, so its records live in <c>metadata.records</c> under the metadata record permissions.</summary>
    private const string UnboundEntity = "memo";

    private static readonly Guid AnyId = Guid.Parse("0195f000-0000-7000-8000-000000000001");

    /// <summary>
    /// The /api routes that need a signed-in member and no route-level permission, each with the reason. A route lands here only
    /// after review; every other /api route needs a row in <see cref="Rows"/>.
    /// </summary>
    private static readonly Dictionary<string, string> AuthOnly = new(StringComparer.Ordinal)
    {
        ["GET /api/identity/company"] = "the company's profile (name, tax ids, legal form, address, contacts, IBAN, base currency, whether it has a logo and issues an e-qaimə), read by every member",
        ["GET /api/identity/company/calendar"] = "the company's time zone and today, which every member's forms and reports start from",
        ["GET /api/identity/company/display-format"] = "the company's date and number format every screen renders with",
        ["GET /api/identity/me/tenants"] = "the companies the signed-in user belongs to, for the company switcher",
        ["GET /api/payments/expense-articles"] = "either payments.out or payments.articles is checked in the handler: The_expense_articles_open_to_either_permission",
        ["GET /api/sales/vat-status"] = "whether the company is a VAT payer today and from when, which every member's sales and product screens follow",
        ["GET /api/search/"] = "each kind of hit needs its own list's permission in the handler (parties, catalog, sales, inventory, payments)",
        ["GET /api/metadata/records/{entity}"] = "the entity's read permission is checked in the handler: record rows below",
        ["GET /api/metadata/records/{entity}/{id:guid}"] = "the entity's read permission is checked in the handler: record rows below",
        ["POST /api/metadata/records/{entity}"] = "the entity's write permission is checked in the handler: record rows below",
        ["PUT /api/metadata/records/{entity}/{id:guid}"] = "the entity's write permission is checked in the handler: record rows below",
        ["GET /api/metadata/records/{entity}/import/template"] = "the entity's read and write permissions are checked in the handler: import rows below",
        ["POST /api/metadata/records/{entity}/import"] = "the entity's read and write permissions are checked in the handler: import rows below",
        ["POST /api/metadata/records/{entity}/import/columns"] = "the entity's read and write permissions are checked in the handler: import rows below",
    };

    /// <summary>The /api routes that answer without a session (EndpointAuthorizationTests owns the reasons).</summary>
    private static readonly string[] Anonymous = ["GET /api/build", "* /api/{**path}"];

    /// <summary>
    /// Method, route template, one permission the route needs, and the status a member holding every permission gets for an empty
    /// body (<c>{}</c>) on ids that do not exist. A route that needs two permissions has a row for each.
    /// </summary>
    private static readonly Row[] Rows =
    [
        new("DELETE", "/api/catalog/price-setting/documents/{id:guid}", "catalog.write", 404),
        new("DELETE", "/api/catalog/product-groups/{id:guid}", "catalog.write", 404),
        new("DELETE", "/api/catalog/products/{id:guid}/barcodes/{barcodeId:guid}", "catalog.write", 404),
        new("DELETE", "/api/identity/members/{membershipId:guid}/selling-limit", "identity.members.manage", 404),
        new("DELETE", "/api/parties/{id:guid}/addresses/{addressId:guid}", "parties.write", 404),
        new("DELETE", "/api/parties/{id:guid}/contacts/{contactId:guid}", "parties.write", 404),
        new("DELETE", "/api/parties/groups/{id:guid}", "parties.write", 404),
        new("DELETE", "/api/sales/orders/{id:guid}", "sales.write", 404),
        new("GET", "/api/ai/status", "metadata.definitions.manage", 200),
        new("GET", "/api/audit/entries", "audit.entries.read", 200),
        new("GET", "/api/audit/entries/export", "audit.entries.read", 200),
        new("GET", "/api/catalog/barcodes", "catalog.read", 400),
        new("GET", "/api/catalog/price-setting/current-prices", "catalog.read", 422),
        new("GET", "/api/catalog/price-setting/documents", "catalog.read", 200),
        new("GET", "/api/catalog/price-setting/documents/{id:guid}", "catalog.read", 404),
        new("GET", "/api/catalog/price-setting/documents/{id:guid}/check", "catalog.read", 404),
        new("GET", "/api/catalog/price-setting/file", "catalog.read", 200),
        new("GET", "/api/catalog/price-setting/file", "reporting.export", 200),
        new("GET", "/api/catalog/price-setting/file/parts", "catalog.read", 200),
        new("GET", "/api/catalog/price-setting/file/parts", "reporting.export", 200),
        new("GET", "/api/catalog/price-setting/fill", "catalog.read", 422),
        new("GET", "/api/catalog/price-settings", "catalog.read", 200),
        new("GET", "/api/catalog/price-lists", "catalog.read", 200),
        new("GET", "/api/catalog/price-lists/{id:guid}/price", "catalog.read", 400),
        new("GET", "/api/catalog/price-lists/export", "catalog.read", 200),
        new("GET", "/api/catalog/price-lists/export", "reporting.export", 200),
        new("GET", "/api/catalog/product-groups", "catalog.read", 200),
        new("GET", "/api/catalog/products/not-subject", "catalog.read", 200),
        new("GET", "/api/catalog/products/{id:guid}/characteristics", "catalog.read", 404),
        new("GET", "/api/catalog/products/{id:guid}/price-history", "catalog.read", 404),
        new("GET", "/api/catalog/products/{id:guid}/characteristic-tracking", "catalog.read", 404),
        new("GET", "/api/catalog/products/same-article", "catalog.read", 200),
        new("GET", "/api/catalog/settings/article", "catalog.read", 200),
        new("GET", "/api/catalog/settings/product-code", "catalog.read", 200),
        new("GET", "/api/catalog/settings/product-code/preview", "catalog.read", 200),
        new("GET", "/api/catalog/units", "catalog.read", 200),
        new("GET", "/api/catalog/vat-rates", "catalog.read", 200),
        new("GET", "/api/catalog/vat-rates/export", "catalog.read", 200),
        new("GET", "/api/catalog/vat-rates/export", "reporting.export", 200),
        new("GET", "/api/identity/company/session-lifetime", "identity.company.manage", 200),
        new("GET", "/api/identity/employees", "identity.employees.read", 200),
        new("POST", "/api/identity/employees", "identity.employees.manage", 400),
        new("POST", "/api/identity/employees/own", "identity.employees.read", 400),
        new("PUT", "/api/identity/employees/{employeeId:guid}", "identity.employees.manage", 404),
        new("GET", "/api/identity/members", "identity.members.read", 200),
        new("GET", "/api/identity/members/names", "audit.entries.read", 200),
        new("GET", "/api/identity/members/sign-in-code", "identity.members.read", 200),
        new("GET", "/api/identity/members/{membershipId:guid}/scope", "identity.members.read", 404),
        new("GET", "/api/identity/members/{membershipId:guid}/selling-limit", "identity.members.read", 404),
        new("GET", "/api/identity/roles", "identity.roles.read", 200),
        new("GET", "/api/inventory/balances", "inventory.read", 400),
        new("GET", "/api/inventory/counts", "inventory.read", 200),
        new("GET", "/api/inventory/counts/{id:guid}", "inventory.read", 404),
        new("GET", "/api/inventory/counts/export", "inventory.read", 200),
        new("GET", "/api/inventory/counts/export", "reporting.export", 200),
        new("GET", "/api/inventory/documents", "inventory.read", 200),
        new("GET", "/api/inventory/documents/{id:guid}", "inventory.read", 404),
        new("GET", "/api/inventory/documents/drafts", "inventory.read", 200),
        new("GET", "/api/inventory/documents/drafts/count", "inventory.read", 200),
        new("GET", "/api/inventory/documents/drafts/{id:guid}", "inventory.read", 404),
        new("GET", "/api/inventory/movements", "inventory.read", 200),
        new("GET", "/api/inventory/movements/export", "inventory.read", 200),
        new("GET", "/api/inventory/movements/export", "reporting.export", 200),
        new("GET", "/api/inventory/settings", "inventory.settings.manage", 200),
        new("GET", "/api/inventory/settings/warehouse-code", "inventory.read", 200),
        new("GET", "/api/inventory/settings/warehouse-code/preview", "inventory.read", 200),
        new("GET", "/api/inventory/states", "inventory.read", 200),
        new("GET", "/api/inventory/stock", "inventory.read", 400),
        new("GET", "/api/inventory/stock/characteristics", "inventory.read", 400),
        new("GET", "/api/inventory/stock/goods", "catalog.read", 400),
        new("GET", "/api/inventory/stock/goods", "inventory.read", 400),
        new("GET", "/api/inventory/warehouses", "inventory.read", 200),
        new("GET", "/api/inventory/transfer-differences", "inventory.read", 200),
        new("GET", "/api/inventory/transfer-differences/export", "inventory.read", 200),
        new("GET", "/api/inventory/transfer-differences/export", "reporting.export", 200),
        new("GET", "/api/inventory/warehouses/export", "inventory.read", 200),
        new("GET", "/api/inventory/warehouses/export", "reporting.export", 200),
        new("GET", "/api/inventory/warehouses/{id:guid}/open-transfers", "inventory.read", 200),
        new("GET", "/api/ledger/accounts", "ledger.read", 200),
        new("GET", "/api/ledger/accounts/{code}/entries", "ledger.read", 404),
        new("GET", "/api/ledger/entries", "ledger.read", 400),
        new("GET", "/api/ledger/entries/{id:guid}", "ledger.read", 404),
        new("GET", "/api/ledger/posting-failures", "ledger.read", 200),
        new("GET", "/api/ledger/unposted", "ledger.read", 200),
        new("GET", "/api/ledger/roles", "ledger.read", 200),
        new("GET", "/api/ledger/trial-balance", "ledger.read", 200),
        new("GET", "/api/metadata/entities", "metadata.definitions.read", 200),
        new("GET", "/api/metadata/entities/{name}", "metadata.definitions.read", 200),
        new("GET", "/api/metadata/entities/{name}/overlay", "metadata.definitions.manage", 200),
        new("GET", "/api/metadata/entities/{name}/schema", "metadata.definitions.read", 200),
        new("GET", "/api/metadata/entities/{name}/versions", "metadata.definitions.manage", 200),
        new("GET", "/api/parties/{id:guid}", "parties.read", 404),
        new("GET", "/api/parties/groups", "parties.read", 200),
        new("GET", "/api/parties/retail-buyers", "parties.read", 200),
        new("GET", "/api/payments/advances/held", "payments.read", 200),
        new("GET", "/api/payments/customers/{id:guid}/debt", "payments.read", 404),
        new("GET", "/api/payments/day-totals", "payments.read", 200),
        new("GET", "/api/payments/day-totals/till", "payments.read", 400),
        new("GET", "/api/payments/day-totals/unpaid", "payments.read", 400),
        new("GET", "/api/payments/receivables", "payments.read", 200),
        new("GET", "/api/payments/unpaid-retail", "payments.read", 200),
        new("GET", "/api/payments/expenses", "payments.out", 200),
        new("GET", "/api/payments/opening-advances", "payments.read", 200),
        new("GET", "/api/payments/opening-debts", "payments.read", 200),
        new("GET", "/api/payments/openings", "payments.out", 200),
        new("GET", "/api/payments/owner-money", "payments.out", 200),
        new("GET", "/api/payments/transfers", "payments.out", 200),
        new("GET", "/api/payments/payables", "payments.out", 409),
        new("GET", "/api/payments/payables", "inventory.cost.read", 409),
        new("GET", "/api/payments/payables/{supplierId:guid}", "payments.out", 409),
        new("GET", "/api/payments/payables/{supplierId:guid}", "inventory.cost.read", 409),
        new("GET", "/api/payments/supplier-payments", "payments.out", 200),
        new("GET", "/api/payments/supplier-payments/totals", "payments.out", 200),
        new("GET", "/api/payments/supplier-opening-debts", "payments.out", 200),
        new("GET", "/api/payments/opening-debts/import/template", "payments.opening", 200),
        new("GET", "/api/payments/supplier-opening-debts/import/template", "payments.opening", 200),
        new("GET", "/api/payments/supplier-opening-debts", "inventory.cost.read", 200),
        new("GET", "/api/payments/orders/{orderId:guid}/advances", "payments.read", 404),
        new("GET", "/api/payments/month-end", "payments.read", 200),
        new("GET", "/api/payments/month-end", "payments.out", 200),
        new("GET", "/api/payments/month-end", "ledger.read", 200),
        new("GET", "/api/payments/payments", "payments.read", 200),
        new("GET", "/api/payments/payments/totals", "payments.read", 200),
        new("GET", "/api/payments/payments/{id:guid}/take", "payments.read", 404),
        new("GET", "/api/payments/shop-expenses", "payments.shop_expense", 409),
        new("GET", "/api/payments/shop-expenses/articles", "payments.shop_expense", 200),
        new("GET", "/api/payments/tills", "payments.out", 200),
        new("GET", "/api/payments/tills/today", "payments.out", 200),
        new("GET", "/api/payments/till-counts", "payments.read", 200),
        new("GET", "/api/payments/payments/export", "payments.read", 200),
        new("GET", "/api/payments/payments/export", "reporting.export", 200),
        new("GET", "/api/payments/receivables/{invoiceId:guid}", "payments.read", 404),
        new("GET", "/api/reporting/dashboard", "reporting.dashboard", 200),
        new("GET", "/api/reporting/dashboard/day", "reporting.sales", 200),
        new("GET", "/api/reporting/dashboard/day", "payments.read", 200),
        new("GET", "/api/reporting/month-end", "ledger.read", 200),
        new("GET", "/api/reporting/income-by-product", "reporting.sales", 200),
        new("GET", "/api/reporting/income-by-product", "inventory.cost.read", 200),
        new("GET", "/api/reporting/income-by-product/export", "reporting.sales", 200),
        new("GET", "/api/reporting/income-by-product/export", "inventory.cost.read", 200),
        new("GET", "/api/reporting/income-by-product/export", "reporting.export", 200),
        new("GET", "/api/reporting/receivables", "reporting.receivables", 200),
        new("GET", "/api/reporting/receivables/export", "reporting.receivables", 200),
        new("GET", "/api/reporting/receivables/export", "reporting.export", 200),
        new("GET", "/api/reporting/sales", "reporting.sales", 200),
        new("GET", "/api/reporting/sales-by-product", "reporting.sales", 200),
        new("GET", "/api/reporting/sales-by-product/export", "reporting.sales", 200),
        new("GET", "/api/reporting/sales-by-product/export", "reporting.export", 200),
        new("GET", "/api/reporting/sales/export", "reporting.sales", 200),
        new("GET", "/api/reporting/sales/export", "reporting.export", 200),
        new("GET", "/api/reporting/stock", "reporting.stock", 200),
        new("GET", "/api/reporting/stock/export", "reporting.stock", 200),
        new("GET", "/api/reporting/stock/export", "reporting.export", 200),
        new("GET", "/api/reporting/stock/reconciliation", "reporting.stock", 200),
        new("GET", "/api/sales/invoices", "sales.read", 200),
        new("GET", "/api/sales/invoices/drafts/count", "sales.read", 200),
        new("GET", "/api/sales/invoices/{id:guid}", "sales.read", 404),
        new("GET", "/api/sales/invoices/{id:guid}/availability", "sales.read", 404),
        new("GET", "/api/sales/invoices/{id:guid}/availability", "inventory.read", 404),
        new("GET", "/api/sales/invoices/{id:guid}/pdf", "sales.read", 404),
        new("GET", "/api/sales/invoices/{id:guid}/pdf-preview", "sales.read", 404),
        new("GET", "/api/sales/invoices/export", "sales.read", 200),
        new("GET", "/api/sales/invoices/export", "reporting.export", 200),
        new("GET", "/api/sales/old-price-sales", "sales.price.override", 200),
        new("GET", "/api/sales/orders", "sales.read", 200),
        new("GET", "/api/sales/price-lists", "sales.write", 200),
        new("GET", "/api/sales/price-rule", "sales.write", 200),
        new("GET", "/api/sales/price-lists/{id:guid}/prices", "sales.write", 400),
        new("GET", "/api/sales/vat-statuses", "identity.company.manage", 200),
        new("GET", "/api/sales/orders/{id:guid}", "sales.read", 404),
        new("GET", "/api/sales/orders/export", "sales.read", 200),
        new("GET", "/api/sales/orders/export", "reporting.export", 200),
        new("GET", "/api/sales/orders/transferable", "sales.order_transfer", 200),
        new("POST", "/api/ai/configuration/proposals", "metadata.definitions.manage", 400),
        new("POST", "/api/catalog/price-lists", "catalog.prices.post", 400),
        new("POST", "/api/catalog/product-groups", "catalog.write", 400),
        new("POST", "/api/catalog/product-groups/{id:guid}/move", "catalog.write", 404),
        new("POST", "/api/catalog/product-groups/assign", "catalog.write", 400),
        new("POST", "/api/catalog/products/{id:guid}/barcodes", "catalog.write", 404),
        new("POST", "/api/catalog/products/{id:guid}/characteristics", "catalog.write", 404),
        new("POST", "/api/catalog/products/{id:guid}/mark-for-deletion", "catalog.write", 404),
        new("POST", "/api/catalog/products/{id:guid}/unmark-for-deletion", "catalog.write", 404),
        new("POST", "/api/catalog/products/vat-rate", "catalog.write", 400),
        new("POST", "/api/catalog/products/vat-rate", "catalog.vat.manage", 400),
        new("POST", "/api/sales/vat-statuses", "identity.company.manage", 400),
        new("POST", "/api/identity/members/workers", "identity.members.manage", 400),
        new("POST", "/api/identity/members/{membershipId:guid}/disable", "identity.members.manage", 404),
        new("POST", "/api/identity/members/{membershipId:guid}/first-password", "identity.members.manage", 404),
        new("POST", "/api/identity/members/{membershipId:guid}/invitation/resend", "identity.members.manage", 404),
        new("POST", "/api/identity/members/{membershipId:guid}/invitation/revoke", "identity.members.manage", 404),
        new("POST", "/api/identity/members/{membershipId:guid}/sessions/revoke", "identity.members.manage", 404),
        new("POST", "/api/identity/members/invitations", "identity.members.manage", 400),
        new("POST", "/api/inventory/counts", "inventory.write", 404),
        new("POST", "/api/inventory/counts/{id:guid}/post", "inventory.write", 404),
        new("POST", "/api/inventory/counts/unposted-documents", "inventory.write", 200),
        new("POST", "/api/inventory/documents/drafts", "inventory.write", 400),
        new("POST", "/api/inventory/documents/drafts/{id:guid}/mark-for-deletion", "inventory.write", 404),
        new("POST", "/api/inventory/documents/drafts/{id:guid}/post", "inventory.write", 400),
        new("POST", "/api/inventory/documents/drafts/{id:guid}/unmark-for-deletion", "inventory.write", 404),
        new("POST", "/api/inventory/documents/{id:guid}/receipts", "inventory.transfer.receive", 400),
        new("POST", "/api/inventory/documents/{id:guid}/return-confirmations", "inventory.transfer.receive", 400),
        new("POST", "/api/inventory/documents/{id:guid}/returns", "inventory.write", 400),
        new("POST", "/api/inventory/documents/{id:guid}/write-offs", "inventory.transfer.writeoff", 400),
        new("POST", "/api/inventory/opening-stock", "inventory.opening", 400),
        new("POST", "/api/inventory/opening-stock/{id:guid}/cancel", "inventory.opening", 404),
        new("GET", "/api/inventory/opening-stock/import/goods", "inventory.opening", 200),
        new("GET", "/api/inventory/opening-stock/import/template", "inventory.opening", 200),
        new("POST", "/api/inventory/opening-stock/import", "inventory.opening", 415),
        new("POST", "/api/inventory/opening-stock/import/apply", "inventory.opening", 415),
        new("POST", "/api/inventory/opening-stock/import/columns", "inventory.opening", 415),
        new("POST", "/api/inventory/issues", "inventory.write", 400),
        new("POST", "/api/inventory/receipts", "inventory.write", 400),
        new("POST", "/api/inventory/receipts/{id:guid}/cancel", "inventory.receipt.cancel", 400),
        new("POST", "/api/inventory/states", "inventory.settings.manage", 400),
        new("POST", "/api/inventory/transfers", "inventory.write", 400),
        new("POST", "/api/inventory/warehouses", "inventory.write", 400),
        new("POST", "/api/ledger/accounts", "ledger.manage", 400),
        new("POST", "/api/ledger/entries/{id:guid}/reverse", "ledger.manage", 400),
        new("POST", "/api/ledger/posting-failures/retry", "ledger.manage", 200),
        new("POST", "/api/ledger/posting-failures/{id:guid}/retry", "ledger.manage", 404),
        new("POST", "/api/metadata/entities/{name}/overlay", "metadata.definitions.manage", 400),
        new("POST", "/api/metadata/entities/{name}/overlay/preview", "metadata.definitions.manage", 400),
        new("POST", "/api/metadata/entities/{name}/overlay/rollback", "metadata.definitions.manage", 409),
        new("POST", "/api/parties/{id:guid}/addresses", "parties.write", 404),
        new("POST", "/api/parties/{id:guid}/contacts", "parties.write", 404),
        new("POST", "/api/parties/{id:guid}/roles", "parties.write", 400),
        new("POST", "/api/parties/groups", "parties.write", 400),
        new("POST", "/api/parties/groups/{id:guid}/move", "parties.write", 404),
        new("POST", "/api/parties/groups/assign", "parties.write", 400),
        new("POST", "/api/payments/advance-applications/{id:guid}/reverse", "payments.reverse", 400),
        new("POST", "/api/payments/advances/{id:guid}/reverse", "payments.reverse", 400),
        new("POST", "/api/payments/customers/{id:guid}/payment", "payments.write", 400),
        new("POST", "/api/payments/expense-articles", "payments.articles", 400),
        new("POST", "/api/payments/expenses", "payments.out", 400),
        new("POST", "/api/payments/expenses/{id:guid}/reverse", "payments.out", 400),
        new("POST", "/api/payments/expenses/{id:guid}/reverse", "payments.reverse", 400),
        new("POST", "/api/payments/opening-advances", "payments.opening", 400),
        new("POST", "/api/payments/opening-advances/{id:guid}/refunds", "payments.refund", 400),
        new("POST", "/api/payments/opening-advances/{id:guid}/reverse", "payments.opening", 400),
        new("POST", "/api/payments/opening-advances/{id:guid}/uses", "payments.reverse", 400),
        new("POST", "/api/payments/opening-debts", "payments.opening", 400),
        new("POST", "/api/payments/opening-debts/{id:guid}/reverse", "payments.opening", 400),
        new("POST", "/api/payments/opening-debts/import", "payments.opening", 415),
        new("POST", "/api/payments/opening-debts/import/apply", "payments.opening", 400),
        new("POST", "/api/payments/opening-debts/import/columns", "payments.opening", 415),
        new("POST", "/api/payments/supplier-opening-debts/import", "payments.opening", 415),
        new("POST", "/api/payments/supplier-opening-debts/import/apply", "payments.opening", 400),
        new("POST", "/api/payments/supplier-opening-debts/import/columns", "payments.opening", 415),
        new("POST", "/api/payments/transfers", "payments.out", 400),
        new("POST", "/api/payments/transfers/{id:guid}/reverse", "payments.out", 400),
        new("POST", "/api/payments/transfers/{id:guid}/reverse", "payments.reverse", 400),
        new("POST", "/api/payments/owner-money", "payments.out", 400),
        new("POST", "/api/payments/owner-money/{id:guid}/reverse", "payments.out", 400),
        new("POST", "/api/payments/owner-money/{id:guid}/reverse", "payments.reverse", 400),
        new("POST", "/api/payments/supplier-payments", "payments.out", 400),
        new("POST", "/api/payments/supplier-payments", "inventory.cost.read", 400),
        new("POST", "/api/payments/supplier-payments/{id:guid}/reverse", "payments.out", 400),
        new("POST", "/api/payments/supplier-payments/{id:guid}/reverse", "payments.reverse", 400),
        new("POST", "/api/payments/supplier-opening-debts", "payments.opening", 400),
        new("POST", "/api/payments/supplier-opening-debts/{id:guid}/reverse", "payments.opening", 400),
        new("POST", "/api/payments/openings", "payments.opening", 400),
        new("POST", "/api/payments/openings/{id:guid}/reverse", "payments.opening", 400),
        new("POST", "/api/payments/orders/{orderId:guid}/advances", "payments.write", 400),
        new("POST", "/api/payments/orders/{orderId:guid}/advances/refunds", "payments.refund", 400),
        new("POST", "/api/payments/payments", "payments.write", 400),
        new("POST", "/api/payments/till-counts", "payments.write", 400),
        new("POST", "/api/payments/till-counts/{id:guid}/reason", "payments.write", 400),
        new("POST", "/api/payments/shop-expenses", "payments.shop_expense", 400),
        new("POST", "/api/payments/payments/{id:guid}/reverse", "payments.reverse", 400),
        new("POST", "/api/payments/refunds", "payments.refund", 400),
        new("POST", "/api/payments/refunds/{id:guid}/reverse", "payments.reverse", 400),
        new("POST", "/api/sales/invoices", "sales.write", 400),
        new("POST", "/api/sales/invoices/{id:guid}/credit-notes", "sales.credit", 404),
        new("POST", "/api/sales/invoices/{id:guid}/credit-notes/preview", "sales.credit", 404),
        new("POST", "/api/sales/invoices/{id:guid}/mark-for-deletion", "sales.write", 404),
        new("POST", "/api/sales/invoices/{id:guid}/post", "sales.post", 404),
        new("POST", "/api/sales/invoices/{id:guid}/send", "sales.send", 404),
        new("POST", "/api/sales/invoices/{id:guid}/stock-check", "sales.post", 404),
        new("POST", "/api/sales/invoices/{id:guid}/unmark-for-deletion", "sales.write", 404),
        new("POST", "/api/sales/invoices/preview", "sales.write", 400),
        new("POST", "/api/sales/invoices/stock-check", "sales.post", 400),
        new("POST", "/api/sales/orders", "sales.write", 400),
        new("POST", "/api/sales/orders/{id:guid}/invoice", "sales.write", 400),
        new("POST", "/api/sales/orders/{id:guid}/mark-for-deletion", "sales.write", 404),
        new("POST", "/api/sales/orders/{id:guid}/transfer", "sales.order_transfer", 400),
        new("POST", "/api/sales/orders/{id:guid}/unmark-for-deletion", "sales.write", 404),
        new("POST", "/api/catalog/price-setting/documents", "catalog.write", 201),
        new("POST", "/api/catalog/price-setting/import", "catalog.read", 415),
        new("POST", "/api/catalog/price-setting/import", "catalog.write", 415),
        new("POST", "/api/catalog/price-setting/import/columns", "catalog.read", 415),
        new("POST", "/api/catalog/price-setting/import/columns", "catalog.write", 415),
        new("POST", "/api/catalog/price-setting/documents/{id:guid}/post", "catalog.prices.post", 404),
        new("POST", "/api/catalog/price-setting/documents/{id:guid}/unpost", "catalog.prices.post", 404),
        new("PUT", "/api/catalog/price-setting/documents/{id:guid}", "catalog.write", 404),
        new("PUT", "/api/catalog/price-settings", "catalog.settings.manage", 422),
        new("PUT", "/api/catalog/price-lists/{id:guid}/items", "catalog.prices.post", 404),
        new("PUT", "/api/catalog/product-groups/{id:guid}", "catalog.write", 404),
        new("PUT", "/api/catalog/products/{id:guid}/characteristics/{valueId:guid}", "catalog.write", 404),
        new("PUT", "/api/catalog/products/{id:guid}/characteristic-tracking", "catalog.write", 404),
        new("PUT", "/api/catalog/settings/article", "catalog.settings.manage", 400),
        new("PUT", "/api/catalog/settings/product-code", "catalog.settings.manage", 400),
        new("PUT", "/api/catalog/vat-rates/{code}", "catalog.vat.manage", 400),
        new("PUT", "/api/identity/company", "identity.company.manage", 400),
        new("PUT", "/api/identity/company/display-format", "identity.formats.manage", 400),
        new("PUT", "/api/identity/company/closed-until", "identity.company.manage", 400),
        new("PUT", "/api/identity/company/legal", "identity.company.manage", 400),
        new("PUT", "/api/identity/company/logo", "identity.company.manage", 400),
        new("PUT", "/api/identity/company/payment-term", "identity.company.manage", 400),
        new("PUT", "/api/identity/company/session-lifetime", "identity.company.manage", 400),
        new("PUT", "/api/identity/company/time-zone", "identity.company.manage", 400),
        new("PUT", "/api/identity/members/{membershipId:guid}/roles", "identity.members.manage", 404),
        new("PUT", "/api/identity/members/{membershipId:guid}/scope", "identity.members.manage", 400),
        new("PUT", "/api/identity/members/{membershipId:guid}/selling-limit", "identity.members.manage", 404),
        new("PUT", "/api/inventory/counts/{id:guid}/lines", "inventory.write", 400),
        new("PUT", "/api/inventory/documents/drafts/{id:guid}", "inventory.write", 400),
        new("PUT", "/api/inventory/settings", "inventory.settings.manage", 200),
        new("PUT", "/api/payments/expense-articles/{id:guid}", "payments.articles", 404),
        new("PUT", "/api/payments/openings/start-date", "payments.opening", 400),
        new("PUT", "/api/inventory/settings/warehouse-code", "inventory.settings.manage", 400),
        new("PUT", "/api/inventory/states/{id:guid}", "inventory.settings.manage", 404),
        new("PUT", "/api/inventory/warehouses/{id:guid}", "inventory.write", 404),
        new("PUT", "/api/ledger/accounts/{code}", "ledger.manage", 404),
        new("PUT", "/api/ledger/roles/{role}", "ledger.manage", 404),
        new("PUT", "/api/parties/{id:guid}/addresses/{addressId:guid}", "parties.write", 404),
        new("PUT", "/api/parties/{id:guid}/contacts/{contactId:guid}", "parties.write", 404),
        new("PUT", "/api/parties/groups/{id:guid}", "parties.write", 404),
        new("PUT", "/api/parties/retail-buyers/{warehouseId:guid}", "identity.company.manage", 400),
        new("PUT", "/api/sales/invoices/{id:guid}", "sales.write", 400),
        new("PUT", "/api/sales/orders/{id:guid}", "sales.write", 400),
        new("GET", "/api/metadata/records/{entity}", "parties.read", 200, "customer"),
        new("GET", "/api/metadata/records/{entity}/{id:guid}", "parties.read", 404, "customer"),
        new("POST", "/api/metadata/records/{entity}", "parties.write", 400, "customer", Or: "parties.add_customer"),
        new("PUT", "/api/metadata/records/{entity}/{id:guid}", "parties.write", 400, "customer"),
        new("GET", "/api/metadata/records/{entity}/export", "parties.read", 200, "customer"),
        new("GET", "/api/metadata/records/{entity}/export", "reporting.export", 200, "customer"),
        new("GET", "/api/metadata/records/{entity}", "parties.read", 200, "supplier"),
        new("GET", "/api/metadata/records/{entity}/{id:guid}", "parties.read", 404, "supplier"),
        new("POST", "/api/metadata/records/{entity}", "parties.write", 400, "supplier"),
        new("PUT", "/api/metadata/records/{entity}/{id:guid}", "parties.write", 400, "supplier"),
        new("GET", "/api/metadata/records/{entity}/export", "parties.read", 200, "supplier"),
        new("GET", "/api/metadata/records/{entity}/export", "reporting.export", 200, "supplier"),
        new("GET", "/api/metadata/records/{entity}", "catalog.read", 200, "product"),
        new("GET", "/api/metadata/records/{entity}/{id:guid}", "catalog.read", 404, "product"),
        new("POST", "/api/metadata/records/{entity}", "catalog.write", 400, "product"),
        new("PUT", "/api/metadata/records/{entity}/{id:guid}", "catalog.write", 400, "product"),
        new("GET", "/api/metadata/records/{entity}/export", "catalog.read", 200, "product"),
        new("GET", "/api/metadata/records/{entity}/export", "reporting.export", 200, "product"),
        new("GET", "/api/metadata/records/{entity}", "metadata.records.read", 404, "memo"),
        new("GET", "/api/metadata/records/{entity}/{id:guid}", "metadata.records.read", 404, "memo"),
        new("POST", "/api/metadata/records/{entity}", "metadata.records.write", 400, "memo"),
        new("PUT", "/api/metadata/records/{entity}/{id:guid}", "metadata.records.write", 400, "memo"),
        new("GET", "/api/metadata/records/{entity}/export", "metadata.records.read", 404, "memo"),
        new("GET", "/api/metadata/records/{entity}/export", "reporting.export", 404, "memo"),
        new("GET", "/api/metadata/records/{entity}/import/template", "parties.read", 200, "customer"),
        new("GET", "/api/metadata/records/{entity}/import/template", "parties.read", 200, "supplier"),
        new("GET", "/api/metadata/records/{entity}/import/template", "parties.write", 200, "customer"),
        new("GET", "/api/metadata/records/{entity}/import/template", "parties.write", 200, "supplier"),
        new("POST", "/api/metadata/records/{entity}/import", "parties.read", 415, "customer"),
        new("POST", "/api/metadata/records/{entity}/import", "parties.read", 415, "supplier"),
        new("POST", "/api/metadata/records/{entity}/import", "parties.write", 415, "customer"),
        new("POST", "/api/metadata/records/{entity}/import", "parties.write", 415, "supplier"),
        new("GET", "/api/metadata/records/{entity}/import/template", "catalog.read", 200, "product"),
        new("GET", "/api/metadata/records/{entity}/import/template", "catalog.write", 200, "product"),
        new("POST", "/api/metadata/records/{entity}/import", "catalog.read", 415, "product"),
        new("POST", "/api/metadata/records/{entity}/import", "catalog.write", 415, "product"),
        new("POST", "/api/metadata/records/{entity}/import/columns", "parties.read", 415, "customer"),
        new("POST", "/api/metadata/records/{entity}/import/columns", "parties.read", 415, "supplier"),
        new("POST", "/api/metadata/records/{entity}/import/columns", "parties.write", 415, "customer"),
        new("POST", "/api/metadata/records/{entity}/import/columns", "parties.write", 415, "supplier"),
        new("POST", "/api/metadata/records/{entity}/import/columns", "catalog.read", 415, "product"),
        new("POST", "/api/metadata/records/{entity}/import/columns", "catalog.write", 415, "product"),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string, string> Matrix()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var row in Rows)
        {
            data.Add(row.Method, row.Path, row.Permission);
        }

        return data;
    }

    public ValueTask InitializeAsync() => host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public void Every_route_is_in_the_matrix_or_reviewed_as_auth_only()
    {
        var services = host.Harness.Factory.Services;
        var declared = services.GetRequiredService<PermissionSet>().All;
        using var scope = services.CreateScope();
        var entities = scope.ServiceProvider.GetServices<IRecordProvider>()
            .Select(provider => (provider.Entity, provider.ReadPermission, provider.WritePermission))
            .Append((UnboundEntity, "metadata.records.read", "metadata.records.write"))
            .ToList();

        var expected = new HashSet<string>(StringComparer.Ordinal);
        var authOnly = new HashSet<string>(StringComparer.Ordinal);
        var anonymous = new HashSet<string>(StringComparer.Ordinal);
        foreach (var endpoint in services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>())
        {
            var route = "/" + endpoint.RoutePattern.RawText?.TrimStart('/');
            if (!route.StartsWith("/api/", StringComparison.Ordinal))
            {
                continue;
            }

            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"];
            var permissions = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Select(data => data.Policy)
                .Where(policy => policy?.StartsWith(PermissionPrefix, StringComparison.Ordinal) == true)
                .Select(policy => policy![PermissionPrefix.Length..])
                .ToList();
            foreach (var method in methods)
            {
                var key = $"{method} {route}";
                if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null || !endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Any())
                {
                    anonymous.Add(key);
                    continue;
                }

                if (permissions.Count == 0)
                {
                    authOnly.Add(key);
                }

                if (!route.StartsWith(RecordsPrefix, StringComparison.Ordinal))
                {
                    expected.UnionWith(permissions.Select(permission => $"{key} {permission}"));
                    continue;
                }

                // An import route is there for three entities only, and checks the entity's read and write permission.
                if (route.StartsWith(RecordsPrefix + "/import", StringComparison.Ordinal))
                {
                    foreach (var (entity, read, write) in entities.Where(candidate => candidate.Item1 is "customer" or "product" or "supplier"))
                    {
                        expected.UnionWith(new[] { read, write }.Select(permission => $"{key} {permission} [{entity}]"));
                    }

                    continue;
                }

                // A record route also checks the entity's own permission in the handler: read for GET, write otherwise.
                foreach (var (entity, read, write) in entities)
                {
                    expected.UnionWith(permissions.Append(method == "GET" ? read : write).Select(permission => $"{key} {permission} [{entity}]"));
                }
            }
        }

        AssertSame("rows", expected, Rows.Select(row => row.Key).ToHashSet(StringComparer.Ordinal));
        AssertSame("auth-only routes", authOnly, AuthOnly.Keys.ToHashSet(StringComparer.Ordinal));
        AssertSame("anonymous routes", anonymous, Anonymous.ToHashSet(StringComparer.Ordinal));

        var undeclared = Rows.Select(row => row.Permission).Where(permission => !declared.Contains(permission)).Distinct().ToList();
        Assert.True(undeclared.Count == 0, $"Rows name permissions no module declares: {string.Join(", ", undeclared)}");
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task A_member_without_the_permission_is_refused_and_with_it_gets_the_routes_answer(string method, string path, string permission)
    {
        var row = Rows.Single(candidate => candidate.Method == method && candidate.Path == path && candidate.Permission == permission);

        string[] opening = row.Or is null ? [permission] : [permission, row.Or];
        foreach (var (role, member) in host.StarterMembers.Where(starter => !host.StarterRoles[starter.Key].Overlaps(opening)))
        {
            var refused = await SendAsync(member.Browser, method, path);
            Assert.True(
                refused.StatusCode == HttpStatusCode.Forbidden,
                $"{method} {path} as {role} (without {permission}) answered {(int)refused.StatusCode}: {await refused.Content.ReadAsStringAsync(Ct)}");
        }

        var lacking = await host.MemberWithAllButAsync(opening);
        var denied = await SendAsync(lacking.Browser, method, path);
        Assert.True(
            denied.StatusCode == HttpStatusCode.Forbidden,
            $"{method} {path} with every permission but {permission} answered {(int)denied.StatusCode}: {await denied.Content.ReadAsStringAsync(Ct)}");

        await host.GrantAsync(lacking, permission);
        var allowed = await SendAsync(lacking.Browser, method, path);
        Assert.True(
            (int)allowed.StatusCode == row.Allowed,
            $"{method} {path} with every permission answered {(int)allowed.StatusCode}, expected {row.Allowed}: {await allowed.Content.ReadAsStringAsync(Ct)}");
    }

    [Theory]
    [InlineData("payments.out")]
    [InlineData("payments.articles")]
    public async Task The_expense_articles_open_to_either_permission(string either)
    {
        const string Articles = "/api/payments/expense-articles";
        var member = await host.MemberWithAllButAsync("payments.out", "payments.articles");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(member.Browser, "GET", Articles)).StatusCode);

        await host.GrantAsync(member, either);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(member.Browser, "GET", Articles)).StatusCode);
    }

    [Fact]
    public async Task A_new_customer_opens_to_the_add_right_alone_and_only_beside_the_read_right()
    {
        const string Customers = "/api/metadata/records/customer";
        var member = await host.MemberWithAllButAsync("parties.write", "parties.add_customer", "parties.read");
        await host.GrantAsync(member, "parties.add_customer");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(member.Browser, "POST", Customers)).StatusCode);

        var reader = await host.MemberWithAllButAsync("parties.write", "parties.add_customer");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader.Browser, "POST", Customers)).StatusCode);
        await host.GrantAsync(reader, "parties.add_customer");
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(reader.Browser, "POST", Customers)).StatusCode);
    }

    private static void AssertSame(string what, HashSet<string> mapped, HashSet<string> listed)
    {
        var missing = mapped.Except(listed, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var stale = listed.Except(mapped, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        Assert.True(
            missing.Count == 0 && stale.Count == 0,
            $"{what}: mapped but not listed: {Format(missing)}. Listed but not mapped: {Format(stale)}.");
    }

    private static string Format(List<string> keys) => keys.Count == 0 ? "(none)" : string.Join("; ", keys);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient browser, string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method != "GET")
        {
            request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(browser));
            request.Content = JsonContent.Create(new { });
        }

        return await browser.SendAsync(request, Ct);
    }

    /// <summary>
    /// One matrix row; <see cref="Entity"/> is the record entity a records route is called for, and <see cref="Or"/> a second
    /// permission that opens the route too.
    /// </summary>
    private sealed record Row(string Method, string Route, string Permission, int Allowed, string? Entity = null, string? Or = null)
    {
        public string Key => Entity is null ? $"{Method} {Route} {Permission}" : $"{Method} {Route} {Permission} [{Entity}]";

        /// <summary>The route with every parameter filled: a fresh id, a VAT code, the customer definition, a ledger role.</summary>
        public string Path => Route
            .Replace("{entity}", Entity, StringComparison.Ordinal)
            .Replace("{code}", "23", StringComparison.Ordinal)
            .Replace("{name}", "customer", StringComparison.Ordinal)
            .Replace("{role}", "receivable", StringComparison.Ordinal)
            .Split('/')
            .Select(part => part.StartsWith('{') && part.EndsWith(":guid}", StringComparison.Ordinal) ? AnyId.ToString() : part)
            .Aggregate((left, right) => $"{left}/{right}");
    }

    /// <summary>One signed-in member: the browser holds its cookie session, the email names its membership, the role is the one it holds.</summary>
    public sealed record Member(HttpClient Browser, string Email, string Role);

    /// <summary>
    /// One host and one company for the whole class. Each starter role has one member, who is only ever refused; every row invites a
    /// member of its own for the role that lacks one permission, so no grant leaks from one row into another.
    /// </summary>
    public sealed class SharedHost : IAsyncDisposable
    {
        private readonly SemaphoreSlim _gate = new(1, 1);

        private PostgresFixture _postgres = null!;

        internal BffHarness Harness { get; private set; } = null!;

        /// <summary>The company's roles as the host reports them, except the one holding every permission.</summary>
        internal Dictionary<string, HashSet<string>> StarterRoles { get; } = new(StringComparer.Ordinal);

        internal Dictionary<string, Member> StarterMembers { get; } = new(StringComparer.Ordinal);

        public async ValueTask EnsureStartedAsync(PostgresFixture postgres)
        {
            await _gate.WaitAsync(Ct);
            try
            {
                if (Harness is not null)
                {
                    return;
                }

                _postgres = postgres;
                // One company invites a member per role here, more than a company's default daily invitations (ERPCO-310).
                var harness = new BffHarness(postgres, new Dictionary<string, string?> { ["Identity__Invitations__PerCompanyPerDay"] = "10000" });
                await harness.InitializeAsync();
                var admin = $"matrix-admin-{Guid.NewGuid():N}@example.com";
                await harness.SignUpAsync(admin, "Acme");
                await harness.ConfirmAsync(admin);
                await harness.LoginAsync(admin);
                Harness = harness;

                var roles = await harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/roles", Ct);
                foreach (var role in roles.EnumerateArray())
                {
                    var permissions = role.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToHashSet(StringComparer.Ordinal);
                    if (!permissions.Contains("*"))
                    {
                        StarterRoles[role.GetProperty("name").GetString()!] = permissions;
                    }
                }

                Assert.NotEmpty(StarterRoles);
                foreach (var role in StarterRoles.Keys)
                {
                    StarterMembers[role] = await InviteAsync(role);
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>A member whose only role holds every declared permission except those of <paramref name="lacking"/>.</summary>
        public async Task<Member> MemberWithAllButAsync(params string[] lacking)
        {
            var member = await InviteAsync(StarterRoles.Keys.First());
            var all = Harness.Factory.Services.GetRequiredService<PermissionSet>().All;
            var role = await CreateRoleAsync(member.Email, [.. all.Where(permission => !lacking.Contains(permission))]);
            await SetRolesAsync(member.Email, role);
            return member with { Role = role };
        }

        /// <summary>Gives the member, besides its role, a role of its own holding just <paramref name="permission"/>.</summary>
        public async Task GrantAsync(Member member, string permission) =>
            await SetRolesAsync(member.Email, member.Role, await CreateRoleAsync(member.Email, [permission]));

        private async Task<Member> InviteAsync(string role)
        {
            var email = $"matrix-{Guid.NewGuid():N}@example.com";
            Assert.Equal(HttpStatusCode.Created, (await Harness.InviteAsync(email, [role])).StatusCode);
            await Harness.AcceptInvitationAsync(email);
            var browser = Harness.NewBrowser();
            await BffHarness.LoginAsync(browser, email);
            return new Member(browser, email, role);
        }

        /// <summary>Roles change through the members API, which drops the member's cached access.</summary>
        private async Task SetRolesAsync(string email, params string[] roles)
        {
            var members = await Harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
            var membership = members.EnumerateArray()
                .Single(m => m.GetProperty("email").GetString() == email)
                .GetProperty("membershipId")
                .GetGuid();
            Assert.Equal(
                HttpStatusCode.NoContent,
                (await Harness.PutJsonAsync($"/api/identity/members/{membership}/roles", new { roles })).StatusCode);
        }

        /// <summary>A role of the member's company holding exactly <paramref name="permissions"/>; there is no route that creates one.</summary>
        private async Task<string> CreateRoleAsync(string email, string[] permissions)
        {
            await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_postgres.MigrationsConnectionString, Ct);
            var user = $"SELECT id FROM identity.\"AspNetUsers\" WHERE email = '{email}'";
            var tenant = $"SELECT tenant_id FROM identity.tenant_memberships WHERE user_id = ({user})";
            var name = $"r-{Guid.NewGuid():N}";
            await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', ({tenant})::text, false)", Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) SELECT gen_random_uuid(), ({tenant}), '{name}'",
                Ct);
            var values = string.Join(", ", permissions.Select(permission => $"('{permission}')"));
            Assert.Equal(
                permissions.Length,
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT r.id, p.permission, r.tenant_id FROM identity.tenant_roles r CROSS JOIN (VALUES {values}) AS p(permission) WHERE r.name = '{name}'",
                    Ct));
            return name;
        }

        public async ValueTask DisposeAsync()
        {
            if (Harness is not null)
            {
                await Harness.DisposeAsync();
            }

            _gate.Dispose();
        }
    }
}
