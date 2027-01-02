using System.Globalization;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Http;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Infrastructure;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;

namespace ErpCore.Modules.Sales.Endpoints;

/// <summary>
/// The sales routes: draft orders and the invoice an order becomes, draft invoices, the credit note that corrects a posted one, and
/// the posting that numbers the document and moves the stock. Every amount and quantity on the wire is a decimal string.
/// </summary>
internal static class SalesEndpoints
{
    public static RouteGroupBuilder MapSales(this RouteGroupBuilder group)
    {
        group.MapGet("/orders", async (
                int? limit,
                Guid? cursor,
                DateOnly? from,
                DateOnly? to,
                string? q,
                Guid? customerId,
                string? status,
                ISalesService sales,
                CancellationToken cancellationToken) =>
            {
                var result = await sales.ListOrdersAsync(
                    new OrderFilter(limit ?? 50, cursor, from, to, q, customerId, status, WithStates: true),
                    cancellationToken);
                return result.IsSuccess
                    ? OrderList(result.Value)
                    : (IResult)SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Lists the sales orders of the company, newest first")
            .WithDescription("`from` and `to` (yyyy-MM-dd, inclusive) bound the order date; `q` (at most 200 characters) matches the customer name; `status` is `draft` (not marked for deletion), `invoiced` or `marked`; pass the last id of a page as `cursor`. Each order says what is `sold`, `moved` and, with `payments.read`, `paid`, as the read of one order does.");

        group.MapGet("/orders/transferable", async (int? limit, Guid? cursor, ISalesService sales, CancellationToken cancellationToken) =>
                Results.Ok((await sales.ListTransferableOrdersAsync(limit ?? 50, cursor, cancellationToken)).Select(SalesWire.Response)))
            .RequirePermission(SalesPermissions.OrderTransfer)
            .ScopeOpen("a warehouse may serve any shop, so its keeper reads what every shop's orders wait for, with no price and no customer")
            .WithSummary("Lists the orders that have goods to send to their shop, newest first")
            .WithDescription(
                "Orders of every warehouse that are not marked for deletion, name a warehouse and have goods left to send. Each has its "
                + "`id`, `number`, `warehouseId`, `orderDate` and, per product and characteristic of goods, `quantity` ordered, `moved` "
                + "(taken in by the shop), `inTransit` and `leftToSend`. No price, customer, comment or invoice is in the answer. "
                + "Pass the last id of a page as `cursor`.");

        group.MapGet("/orders/{id:guid}", async (Guid id, ISalesService sales, CancellationToken cancellationToken) =>
            {
                var result = await sales.GetOrderAsync(id, cancellationToken);
                return result.IsSuccess ? OrderOk(result.Value) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Reads one sales order")
            .WithDescription("`sold` and `moved` are `none`, `part` or `full`; `moved` is left out for an order without goods and for one sold in full that nothing was sent for. `paid` (`state`, `amount`, `total`) needs `payments.read` and is left out otherwise. `toSend` is the order's goods by product and characteristic: ordered, moved, on the way and left to send. A line's `todayPrice` is set only while money taken in advance on the order is not all given back and today's price is lower than the order's after its discount: the price in the order's list, or in the default one, raised to the reader's own lowest price.");

        group.MapPost("/orders", async (OrderBody body, ISalesService sales, CancellationToken cancellationToken) =>
            {
                var parsed = Parse(body);
                if (parsed.IsFailure)
                {
                    return SalesProblems.Failure(parsed.Error!);
                }

                var result = await sales.CreateOrderAsync(parsed.Value, cancellationToken);
                return result.IsSuccess ? OrderCreated(result.Value) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .Idempotent<OrderView>("sales", OrderCreated)
            .WithSummary("Creates a draft sales order")
            .WithDescription("An `Idempotency-Key` header makes the create repeatable: a repeat replays the first answer with Idempotent-Replay: true for 24 hours.");

        group.MapPut("/orders/{id:guid}", async (
                Guid id,
                OrderBody body,
                ISalesService sales,
                CancellationToken cancellationToken) =>
            {
                var parsed = Parse(body);
                if (parsed.IsFailure)
                {
                    return SalesProblems.Failure(parsed.Error!);
                }

                var result = await sales.UpdateOrderAsync(id, parsed.Value, cancellationToken);
                return result.IsSuccess ? Results.Ok(SalesWire.Response(result.Value)) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .WithSummary("Changes a draft sales order")
            .WithDescription("An invoiced order is not changed.");

        group.MapDelete("/orders/{id:guid}", async (Guid id, ISalesService sales, CancellationToken cancellationToken) =>
            {
                var result = await sales.DeleteOrderAsync(id, cancellationToken);
                return result.IsSuccess ? Results.NoContent() : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .WithSummary("Deletes a draft sales order");

        group.MapPost("/orders/{id:guid}/mark-for-deletion", (Guid id, ISalesService sales, CancellationToken cancellationToken) =>
                MarkOrderAsync(sales, id, marked: true, cancellationToken))
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .WithSummary("Marks a draft sales order for deletion")
            .WithDescription(
                "The order stays in the journal, but is not invoiced until it is unmarked. Repeating the call changes nothing; "
                + "an invoiced order, and an order with a draft invoice, are refused with 409.");

        group.MapPost("/orders/{id:guid}/unmark-for-deletion", (Guid id, ISalesService sales, CancellationToken cancellationToken) =>
                MarkOrderAsync(sales, id, marked: false, cancellationToken))
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .WithSummary("Removes the deletion mark from a draft sales order")
            .WithDescription("Repeating the call changes nothing.");

        group.MapPost("/orders/{id:guid}/invoice", async (
                Guid id,
                InvoiceOrderBody body,
                ISalesService sales,
                CancellationToken cancellationToken) =>
            {
                if (SalesWire.Date(body.IssueDate, "issue date", "/issueDate", out var issueDate) is { } invalid)
                {
                    return SalesProblems.Failure(invalid);
                }

                DateOnly? saleDate = null;
                if (body.SaleDate is not null)
                {
                    if (SalesWire.Date(body.SaleDate, "sale date", "/saleDate", out var parsed) is { } error)
                    {
                        return SalesProblems.Failure(error);
                    }

                    saleDate = parsed;
                }

                var lines = SellLines(body.Lines);
                if (lines.IsFailure)
                {
                    return SalesProblems.Failure(lines.Error!);
                }

                var result = await sales.InvoiceOrderAsync(
                    id,
                    new InvoiceOrderInput(issueDate, saleDate, body.WarehouseId ?? Guid.Empty, lines.Value, body.Version),
                    cancellationToken);
                return result.IsSuccess
                    ? InvoiceCreated(result.Value)
                    : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .Idempotent<InvoiceView>("sales", InvoiceCreated)
            .WithSummary("Sells from an order: makes a draft invoice")
            .WithDescription(
                "`lines` names order lines and quantities, each at most what is open; without it everything still open is sold. "
                + "A line may carry `unitPrice` and `discountPercent`, else it takes the order's. "
                + "`useTodayPrice: true` instead sells it at the order line's `todayPrice` without a discount; `409` `sales.today_price_not_lower` when it is no longer offered. "
                + "With the order's `version` in the body, an order changed since that version answers 409 sales.stale_version. "
                + "An `Idempotency-Key` header makes the sale repeatable: a repeat replays the first answer with Idempotent-Replay: true for 24 hours. "
                + "A member limited to some warehouses issues it today (`409` `sales.date_not_today`).");

        group.MapPost("/orders/{id:guid}/transfer", async (
                Guid id,
                OrderTransferBody body,
                HttpRequest request,
                ISalesService sales,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.Headers[IdempotencyErrors.Header]))
                {
                    return SalesProblems.Failure(new Error("sales.idempotency_key_required", "Sending goods needs an Idempotency-Key header."));
                }

                var lines = SendLines(body.Lines);
                if (lines.IsFailure)
                {
                    return SalesProblems.Failure(lines.Error!);
                }

                var result = await sales.TransferOrderAsync(
                    id,
                    new OrderTransferInput(body.FromWarehouseId, lines.Value),
                    cancellationToken);
                return result.IsSuccess
                    ? OrderSent(result.Value)
                    : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.OrderTransfer)
            .ScopeFiltered()
            .Idempotent<OrderSentView>("sales", OrderSent)
            .WithSummary("Sends goods of an order to the order's warehouse as a transfer")
            .WithDescription(
                "`fromWarehouseId` is one of the caller's warehouses; the target is the order's warehouse. "
                + "`lines` names products of the order (`productId`, `quantity`, `characteristicId` for a series), each at most what is left to send: "
                + "ordered, less the larger of what was taken in and what posted invoices sold, less what is on the way. "
                + "The transfer is dated the company's today. The answer is the transfer's `documentId` and `number`. "
                + "An `Idempotency-Key` header is required: a repeat replays the first answer with Idempotent-Replay: true for 24 hours.");

        group.MapGet("/invoices", async (
                string? kind,
                string? status,
                Guid? customerId,
                int? limit,
                Guid? cursor,
                DateOnly? from,
                DateOnly? to,
                string? q,
                Guid? warehouseId,
                Guid? correctsInvoiceId,
                ISalesService sales,
                CancellationToken cancellationToken) =>
            {
                var result = await sales.ListInvoicesAsync(
                    new InvoiceFilter(kind, status, customerId, limit ?? 50, cursor, from, to, q, warehouseId, CorrectsInvoiceId: correctsInvoiceId),
                    cancellationToken);
                return result.IsSuccess
                    ? InvoiceList(result.Value)
                    : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Lists the invoices and credit notes of the company, newest first")
            .WithDescription("`status` is `draft` (not marked for deletion), `posted` or `marked`; `from` and `to` (yyyy-MM-dd, inclusive) bound the issue date; `q` (at most 200 characters) matches the number, the printed buyer name, the customer name, the current name of a product on a line or, when it is an amount (`21`, `1 250,40`), the total; `warehouseId` is the issuing warehouse; `correctsInvoiceId` keeps the credit notes of that one invoice (the document structure); pass the last id of a page as `cursor`.");

        group.MapGet("/invoices/drafts/count", async (DateOnly? to, ISalesService sales, CancellationToken cancellationToken) =>
            {
                var result = await sales.CountInvoicesAsync(
                    new InvoiceFilter(null, "draft", null, 1, null, To: to), cancellationToken);
                return result.IsSuccess ? Results.Ok(new { count = result.Value }) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Counts the invoices and credit notes that are saved and not posted")
            .WithDescription("`to` (yyyy-MM-dd, inclusive) keeps those dated up to that day, as before the end of a month; without it every draft counts. Drafts marked for deletion are not counted. A member limited to locations gets the count of their own.");

        group.MapGet("/invoices/{id:guid}", async (Guid id, ISalesService sales, CancellationToken cancellationToken) =>
            {
                var result = await sales.GetInvoiceAsync(id, cancellationToken);
                return result.IsSuccess ? InvoiceOk(result.Value) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Reads one invoice or credit note")
            .WithDescription("On a draft invoice made from an order, `advanceToApply` is what posting will use now of the money taken in advance on the order (`0.00` when it holds none) and `toPay` is the rest. Both need `payments.read` and are left out otherwise, and where posting would refuse the money.");

        group.MapGet("/invoices/{id:guid}/availability", async (Guid id, ISalesService sales, CancellationToken cancellationToken) =>
            {
                var result = await sales.InvoiceAvailabilityAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(SalesWire.Response(result.Value)) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Read)
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Compares a draft invoice's goods with what is free in its warehouse")
            .WithDescription("Per goods product: requested, on hand, reserved by other open orders and draft invoices made from orders, and free (on hand minus reserved). `short` is true when a line asks for more than is free. It only warns: posting is never refused for a reservation. A posted invoice or a credit note returns no lines.");

        group.MapGet("/invoices/{id:guid}/pdf", async (
                Guid id,
                string? form,
                IInvoiceDocuments documents,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                if (PrintForm(form) is not { } printForm)
                {
                    return SalesProblems.Failure(UnknownPrintForm);
                }

                var result = await documents.GetPdfAsync(id, printForm, cancellationToken);
                if (result.IsFailure)
                {
                    return PaperRefused(http, result.Error!);
                }

                if (printForm == InvoicePrintForm.Simple)
                {
                    // Rendered now and not the issued file: no cache may keep it.
                    http.Response.Headers.CacheControl = "no-store";
                }

                return Results.File(result.Value.Content, "application/pdf", result.Value.FileName);
            })
            .RequirePermission(SalesPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Downloads the PDF of a posted invoice or credit note")
            .WithDescription("The first download stores the rendered document and its SHA-256; every later download serves those bytes after verifying the hash. "
                + "`form=simple` leaves out the tax number of the seller and of the buyer: it is rendered on each request, never stored, and only a document of a company of Azerbaijan that was not a VAT payer has it (409 sales.print_form_not_allowed). Another value: 400 sales.print_form_unknown. "
                + "The simple form shares the limits of /pdf-preview.");

        group.MapGet("/invoices/{id:guid}/pdf-preview", async (
                Guid id,
                string? form,
                IInvoiceDocuments documents,
                HttpContext http,
                CancellationToken cancellationToken) =>
            {
                if (PrintForm(form) is not { } printForm)
                {
                    return SalesProblems.Failure(UnknownPrintForm);
                }

                var result = await documents.GetDraftPreviewAsync(id, printForm, cancellationToken);
                if (result.IsFailure)
                {
                    return PaperRefused(http, result.Error!);
                }

                // A preview is a fresh picture of a draft that may change next second: no cache may keep it.
                http.Response.Headers.CacheControl = "no-store";
                // The name is a word of the company's language (Cyrillic for Ukraine), and a header is ASCII only: SetHttpFileName
                // writes an ASCII fallback beside the encoded `filename*`.
                var disposition = new ContentDispositionHeaderValue("inline");
                disposition.SetHttpFileName(result.Value.FileName);
                http.Response.Headers.ContentDisposition = disposition.ToString();
                return Results.File(result.Value.Content, "application/pdf");
            })
            .RequirePermission(SalesPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Previews a draft invoice or credit note as a PDF with a draft watermark and no number")
            .WithDescription("Rendered fresh on every request and never stored or sent; a posted document answers 409 sales.invoice_posted and is downloaded from /pdf. "
                + "An invoice draft saved under another VAT status than the one on its issue date answers 409 sales.vat_status_changed until it is saved again. "
                + "`form` works as on /pdf. Previews and simple forms are drawn one at a time and limited per company and minute: 429 sales.print_busy or sales.print_rate_limited, with Retry-After.");

        group.MapPost("/invoices", async (InvoiceBody body, ISalesService sales, CancellationToken cancellationToken) =>
            {
                var parsed = Parse(body);
                if (parsed.IsFailure)
                {
                    return SalesProblems.Failure(parsed.Error!);
                }

                var result = await sales.CreateInvoiceAsync(parsed.Value, cancellationToken);
                return result.IsSuccess ? InvoiceCreated(result.Value) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .Idempotent<InvoiceView>("sales", InvoiceCreated)
            .WithSummary("Creates a draft invoice")
            .WithDescription("An `Idempotency-Key` header makes the create repeatable: a repeat replays the first answer with Idempotent-Replay: true for 24 hours. A member limited to some warehouses writes today only: `issueDate`, and `saleDate` when sent, are the company's today, else `409` `sales.date_not_today`.");

        group.MapPost("/invoices/preview", async (InvoiceBody body, ISalesService sales, CancellationToken cancellationToken) =>
            {
                var parsed = Parse(body);
                if (parsed.IsFailure)
                {
                    return SalesProblems.Failure(parsed.Error!);
                }

                var result = await sales.PreviewInvoiceAsync(parsed.Value, cancellationToken);
                return result.IsSuccess ? Results.Ok(SalesWire.Preview(result.Value)) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .WithSummary("Prices an invoice body without saving it")
            .WithDescription("Takes the create body and returns net, VAT and gross per line, in total and per VAT rate, as decimal strings, "
                + "computed exactly as create and posting compute them. It writes nothing. It needs the issue date and at least one line "
                + "with an active product; the customer and the warehouse are not checked, because they change no amount.");

        group.MapPost("/invoices/stock-check", async (InvoiceBody body, ISalesService sales, CancellationToken cancellationToken) =>
            {
                var parsed = Parse(body);
                if (parsed.IsFailure)
                {
                    return SalesProblems.Failure(parsed.Error!);
                }

                var result = await sales.CheckStockAsync(parsed.Value, cancellationToken);
                return result.IsSuccess ? Results.NoContent() : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Post)
            .ScopeFiltered()
            .WithSummary("Says whether the goods of a sale are in stock, before its money is taken")
            .WithDescription("Takes the create body. `204` when the goods of every line can leave the warehouse on the issue date, else "
                + "the `409` posting gives: `inventory.short_on_date`, `inventory.sold_before_count` or "
                + "`inventory.sold_before_opening` for what an earlier date does not allow, otherwise `inventory.insufficient_stock`, "
                + "with the same lines and figures. A short sale whose date posting would refuse gets that refusal instead. It writes "
                + "nothing and holds nothing back: posting checks again.");

        group.MapPost("/invoices/{id:guid}/stock-check", async (Guid id, ISalesService sales, CancellationToken cancellationToken) =>
            {
                var result = await sales.CheckStockAsync(id, cancellationToken);
                return result.IsSuccess ? Results.NoContent() : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Post)
            .ScopeFiltered()
            .WithSummary("Says whether the goods of a stored draft are in stock")
            .WithDescription("The same check for a draft as it is saved; its refusal names the draft as posting's does. A posted "
                + "invoice or a credit note answers `204`.");

        group.MapPut("/invoices/{id:guid}", async (
                Guid id,
                InvoiceBody body,
                ISalesService sales,
                CancellationToken cancellationToken) =>
            {
                var parsed = Parse(body);
                if (parsed.IsFailure)
                {
                    return SalesProblems.Failure(parsed.Error!);
                }

                var result = await sales.UpdateInvoiceAsync(id, parsed.Value, cancellationToken);
                return result.IsSuccess ? InvoiceOk(result.Value) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .WithSummary("Changes a draft invoice")
            .WithDescription("A posted invoice is immutable; correct it with a credit note. A member limited to some warehouses saves it with today as the issue and sale date (`409` `sales.date_not_today`).");

        group.MapPost("/invoices/{id:guid}/credit-notes", async (
                Guid id,
                CreditNoteBody body,
                HttpContext context,
                ISalesService sales,
                IAuthorizationService authorization,
                CancellationToken cancellationToken) =>
            {
                var parsed = Parse(body);
                if (parsed.IsFailure)
                {
                    return SalesProblems.Failure(parsed.Error!);
                }

                // The server refuses a new price on a return and a quantity on a price note, so the kind says which right is needed.
                if (parsed.Value.Kind == CreditKind.Price
                    && !await authorization.HasPermissionAsync(context.User, SalesPermissions.CreditPrice))
                {
                    return SalesProblems.Failure(CreditPriceRequired);
                }

                var result = await sales.CreateCreditNoteAsync(id, parsed.Value, cancellationToken);
                return result.IsSuccess ? InvoiceCreated(result.Value) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Credit)
            .ScopeFiltered()
            .Idempotent<InvoiceView>("sales", InvoiceCreated)
            .WithSummary("Creates a draft credit note for a posted invoice")
            .WithDescription("An `Idempotency-Key` header makes the create repeatable: a repeat replays the first answer with Idempotent-Replay: true for 24 hours. A member limited to some warehouses writes today only: `issueDate` is left out, which means today, or is the company's today, else `409` `sales.date_not_today`.");

        group.MapPost("/invoices/{id:guid}/credit-notes/preview", async (
                Guid id,
                CreditNoteBody body,
                HttpContext context,
                ISalesService sales,
                IAuthorizationService authorization,
                CancellationToken cancellationToken) =>
            {
                var parsed = Parse(body);
                if (parsed.IsFailure)
                {
                    return SalesProblems.Failure(parsed.Error!);
                }

                if (parsed.Value.Kind == CreditKind.Price
                    && !await authorization.HasPermissionAsync(context.User, SalesPermissions.CreditPrice))
                {
                    return SalesProblems.Failure(CreditPriceRequired);
                }

                var result = await sales.PreviewCreditNoteAsync(id, parsed.Value, cancellationToken);
                return result.IsSuccess ? Results.Ok(SalesWire.Preview(result.Value)) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Credit)
            .ScopeFiltered()
            .WithSummary("Prices a credit note body without saving it")
            .WithDescription("Takes the create body and returns the net, VAT and gross the credit note would credit, per line, in total and per VAT rate, computed exactly as the create computes them. It writes nothing; the document date and the minimum price are checked by the create only.");

        group.MapPost("/invoices/{id:guid}/mark-for-deletion", (Guid id, ISalesService sales, CancellationToken cancellationToken) =>
                MarkInvoiceAsync(sales, id, marked: true, cancellationToken))
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .WithSummary("Marks a draft invoice or credit note for deletion")
            .WithDescription("The draft stays in the journal and stays editable, but is not posted until it is unmarked; no number is taken. Repeating the call changes nothing; a posted document is refused with 409.");

        group.MapPost("/invoices/{id:guid}/unmark-for-deletion", (Guid id, ISalesService sales, CancellationToken cancellationToken) =>
                MarkInvoiceAsync(sales, id, marked: false, cancellationToken))
            .RequirePermission(SalesPermissions.Write)
            .ScopeFiltered()
            .WithSummary("Removes the deletion mark from a draft invoice or credit note")
            .WithDescription("Repeating the call changes nothing.");

        group.MapPost("/invoices/{id:guid}/send", async (
                Guid id,
                JsonElement? body,
                IInvoiceSender sender,
                CancellationToken cancellationToken) =>
            {
                // The recipient is the buyer snapshot; a client that names one is refused instead of silently overridden. The scan is
                // case-insensitive because JSON property names are, and `To` must not slip past the refusal.
                if (body is { ValueKind: JsonValueKind.Object } document
                    && document.EnumerateObject().Any(property => string.Equals(property.Name, "to", StringComparison.OrdinalIgnoreCase)))
                {
                    return SalesProblems.Failure(new Error(
                        "sales.recipient_override_forbidden",
                        "The document goes to the buyer's address on the invoice; the request cannot name another one."));
                }

                var result = await sender.SendAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Accepted() : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Send)
            .ScopeFiltered()
            .WithSummary("Sends a posted invoice or credit note to its buyer")
            .WithDescription("Both the sender's and the company owner's email addresses must be confirmed; three sends per invoice per day and the instance caps apply.");

        group.MapPost("/invoices/{id:guid}/post", async (
                Guid id,
                HttpContext context,
                ISalesService sales,
                IAuthorizationService authorization,
                CancellationToken cancellationToken,
                [FromBody] PostBody? body = null) =>
            {
                // Posting an invoice asks for sales.post; a credit note is money out, so it also asks for sales.credit (Q16-B). The
                // route cannot express a permission that depends on the document kind, hence the look and the check here.
                var invoice = await sales.GetInvoiceAsync(id, cancellationToken);
                if (invoice.IsFailure)
                {
                    return SalesProblems.Failure(invoice.Error!);
                }

                if (invoice.Value.Kind == "credit_note"
                    && !await authorization.HasPermissionAsync(context.User, SalesPermissions.Credit))
                {
                    return SalesProblems.Failure(new Error(
                        "sales.credit_required",
                        "Posting a credit note needs the credit permission; posting an invoice does not."));
                }

                // A draft cannot be changed, so its kind cannot change between this look and the posting.
                if (invoice.Value.CreditKind == "price"
                    && !await authorization.HasPermissionAsync(context.User, SalesPermissions.CreditPrice))
                {
                    return SalesProblems.Failure(CreditPriceRequired);
                }

                // Taking the money is a right of its own, whatever the document turns out to be.
                if (body?.Payment is not null && !await authorization.HasPermissionAsync(context.User, PaymentsPermissions.Write))
                {
                    return SalesProblems.Failure(new Error(
                        "sales.payment_right_required",
                        "Posting with a payment needs the right to record payments. Ask an administrator for it, or let a colleague who has it post this invoice."));
                }

                if (SalesWire.Payment(body?.Payment, out var payment) is { } invalid)
                {
                    return SalesProblems.Failure(invalid);
                }

                // What is left to pay tells how much is held on the order, so it is for those who may read payments.
                var readsPayments = payment is not null && await authorization.HasPermissionAsync(context.User, PaymentsPermissions.Read);
                payment = payment is null ? null : payment with { CallerReadsPayments = readsPayments };

                var result = await sales.PostAsync(id, body?.EmployeeId, body?.Version, payment, cancellationToken);
                if (result.IsSuccess)
                {
                    return InvoiceOk(result.Value);
                }

                var refusal = result.Error!;
                return SalesProblems.Failure(
                    refusal.Extensions?.ContainsKey(SalesService.ToPay) == true && !readsPayments
                        ? refusal with
                        {
                            Extensions = refusal.Extensions
                                .Where(extension => extension.Key != SalesService.ToPay)
                                .ToDictionary(extension => extension.Key, extension => extension.Value),
                        }
                        : refusal);
            })
            .RequirePermission(SalesPermissions.Post)
            .ScopeFiltered()
            .Idempotent<InvoiceView>("sales", InvoiceOk)
            .BodyMayBeMissing()
            .WithSummary("Posts a draft invoice or credit note")
            .WithDescription("Numbers the document, moves the stock and publishes the event the ledger posts from, in one transaction. With the draft's version in the body, a draft changed since that version answers 409 sales.stale_version. A member limited to some warehouses posts only a document dated today (409 sales.date_not_today). An invoice made from an order first uses the money held on the order, for the ordered goods it sells and at no more than the order's prices; the rest is owed. An invoice for the retail buyer of a shop is posted only with nothing left to pay: `payment` (`method`, `amount`, optional `date`) carries exactly the rest, needs `payments.write` too, and is recorded in the same transaction; no other document takes a `payment`.");

        group.MapGet("/price-lists", async (ISalesService sales, CancellationToken cancellationToken) =>
                Results.Ok((await sales.ListPriceListsAsync(cancellationToken)).Select(SalesWire.Response)))
            .RequirePermission(SalesPermissions.Write)
            .ScopeNotLocationData("Price lists belong to the company, not to a shop.")
            .WithSummary("Lists the price lists a sales document may use")
            .WithDescription("The default list comes first. The caller needs the right to write sales documents, not the catalog's own.");

        group.MapGet("/price-rule", async (ISalesService sales, CancellationToken cancellationToken) =>
                Results.Ok(SalesWire.Response(await sales.PriceRuleAsync(cancellationToken))))
            .RequirePermission(SalesPermissions.Write)
            .ScopeNotLocationData("The rule belongs to the member, not to a shop.")
            .WithSummary("Says at which prices the caller may sell")
            .WithDescription("`rule` is `free` (any price), `limit` (down to the caller's lowest selling price) or `list` (the prices of the document's price list only, without a discount). A form reads it to know whether its price fields can be typed in; a save is checked whatever the form allowed. `priceListId` is the list a new document of the caller starts with, null when none is theirs; a caller with `limit` and without `sales.price.edit` may name this one, the default one, or the one already on the document while its customer stays the same.");

        group.MapGet("/price-lists/{id:guid}/prices", async (
                Guid id,
                string? on,
                Guid[]? productId,
                ISalesService sales,
                CancellationToken cancellationToken) =>
            {
                if (SalesWire.Date(on, "price date", "/on", out var date) is { } invalid)
                {
                    return SalesProblems.Failure(invalid);
                }

                var result = await sales.LookUpPricesAsync(id, productId ?? [], date, cancellationToken);
                return result.IsSuccess ? Results.Ok(SalesWire.Response(result.Value)) : SalesProblems.Failure(result.Error!);
            })
            .RequirePermission(SalesPermissions.Write)
            .ScopeNotLocationData("Price lists belong to the company, not to a shop.")
            .WithSummary("Reads the prices of up to 100 products in one price list on a date")
            .WithDescription("`on` (yyyy-MM-dd) is required and `productId` is repeated, 1 to 100 times. Each price is the one with the latest `validFrom` not after `on`; a product without a price on that date is left out, never answered as zero. `limited` says whether the caller has a lowest selling price; `lowestPrices` then holds the lowest price after discount they may sell each product at today, in any price list, and leaves out a product they cannot sell.");

        return group;
    }

    private static readonly Error UnknownPrintForm = new(
        "sales.print_form_unknown",
        "The print form is \"simple\", or nothing for the full form.");

    private static readonly Error CreditPriceRequired = new(
        "sales.credit_price_required",
        "Lowering a price on a posted invoice needs a separate permission. A return of goods does not.");

    private static async Task<IResult> MarkOrderAsync(ISalesService sales, Guid id, bool marked, CancellationToken cancellationToken)
    {
        var result = await sales.SetOrderDeletionMarkAsync(id, marked, cancellationToken);
        return result.IsSuccess ? Results.Ok(SalesWire.Response(result.Value)) : SalesProblems.Failure(result.Error!);
    }

    private static async Task<IResult> MarkInvoiceAsync(ISalesService sales, Guid id, bool marked, CancellationToken cancellationToken)
    {
        var result = await sales.SetInvoiceDeletionMarkAsync(id, marked, cancellationToken);
        return result.IsSuccess ? InvoiceOk(result.Value) : SalesProblems.Failure(result.Error!);
    }

    // The success answers of the keyed routes: each command records exactly this into its key row, inside its own transaction.
    private static IResult OrderCreated(OrderView order) =>
        Results.Created($"/api/sales/orders/{order.Id}", SalesWire.Response(order));

    private static IResult OrderSent(OrderSentView sent) =>
        Results.Created($"/api/inventory/documents/{sent.DocumentId}", sent);

    // Every answer that holds an invoice goes through one of these three, so what the caller may see is asked when it is written.
    private static IResult InvoiceCreated(InvoiceView invoice) =>
        new CallerAwareResult(
            StatusCodes.Status201Created,
            sees => Results.Created($"/api/sales/invoices/{invoice.Id}", SalesWire.Response(invoice, sees)));

    private static CallerAwareResult OrderOk(OrderView order) =>
        new(StatusCodes.Status200OK, sees => Results.Ok(SalesWire.Response(order, sees)));

    private static CallerAwareResult OrderList(IReadOnlyList<OrderView> orders) =>
        new(StatusCodes.Status200OK, sees => Results.Ok(orders.Select(order => SalesWire.Response(order, sees)).ToList()));

    private static IResult InvoiceOk(InvoiceView invoice) =>
        new CallerAwareResult(StatusCodes.Status200OK, sees => Results.Ok(SalesWire.Response(invoice, sees)));

    /// <summary>A refused paper; one refused by its limits says in <c>Retry-After</c> when to ask again.</summary>
    private static IResult PaperRefused(HttpContext http, Error error)
    {
        if (error.Extensions?.GetValueOrDefault(UnissuedPaperGate.RetryAfter) is int seconds)
        {
            http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }

        return SalesProblems.Failure(error);
    }

    /// <summary>The <c>form</c> query value of the two PDF routes; null when it is neither absent nor "simple".</summary>
    private static InvoicePrintForm? PrintForm(string? form) => form switch
    {
        null => InvoicePrintForm.Full,
        "simple" => InvoicePrintForm.Simple,
        _ => null,
    };

    private static CallerAwareResult InvoiceList(IReadOnlyList<InvoiceView> invoices) =>
        new CallerAwareResult(
            StatusCodes.Status200OK,
            sees => Results.Ok(invoices.Select(invoice => SalesWire.Response(invoice, sees)).ToList()));

    private static Result<OrderInput> Parse(OrderBody body)
    {
        // Refused here for the same reason as an invoice: a new or changed order looks a product up for every line sent.
        // A saved order that is longer is only read, deleted, marked or invoiced in parts, none of which comes through here.
        if (body.Lines?.Count > VatCalculator.MaxLines)
        {
            return Result.Failure<OrderInput>(VatCalculator.TooManyLines);
        }

        if (SalesWire.Date(body.OrderDate, "order date", "/orderDate", out var orderDate) is { } invalid)
        {
            return Result.Failure<OrderInput>(invalid);
        }

        var lines = new List<OrderLineInput>();
        // Every badly written number of every line, so one answer names them all (decision 174).
        var wrong = new List<Error>();
        for (var index = 0; index < (body.Lines?.Count ?? 0); index++)
        {
            var line = body.Lines![index];
            if (SalesWire.Amount(line.Quantity, "quantity", $"/lines/{index}/quantity", out var quantity) is { } error)
            {
                wrong.Add(error);
            }

            if (SalesWire.Amount(line.UnitPrice, "unit price", $"/lines/{index}/unitPrice", out var unitPrice) is { } priceError)
            {
                wrong.Add(priceError);
            }

            decimal? discount = null;
            if (SalesWire.Present(line.DiscountPercent))
            {
                if (SalesWire.Amount(line.DiscountPercent, "discount", $"/lines/{index}/discountPercent", out var parsed) is { } discountError)
                {
                    wrong.Add(discountError);
                }

                discount = parsed;
            }

            lines.Add(new OrderLineInput(line.ProductId, quantity, unitPrice, discount, line.CharacteristicId));
        }

        if (wrong.Count > 0)
        {
            return Result.Failure<OrderInput>(wrong[0] with { Fields = wrong.SelectMany(error => error.Fields!).ToDictionary() });
        }

        return Result.Success(new OrderInput(body.CustomerId, orderDate, lines, body.Version, body.WarehouseId, body.Comment, body.PriceListId));
    }

    private static Result<InvoiceInput> Parse(InvoiceBody body)
    {
        // Refused here, before anything is read: create, change, preview and the stock check look a product up for every line sent.
        if (body.Lines?.Count > VatCalculator.MaxLines)
        {
            return Result.Failure<InvoiceInput>(VatCalculator.TooManyLines);
        }

        if (SalesWire.Date(body.IssueDate, "issue date", "/issueDate", out var issueDate) is { } invalid)
        {
            return Result.Failure<InvoiceInput>(invalid);
        }

        DateOnly? saleDate = null;
        if (body.SaleDate is not null)
        {
            if (SalesWire.Date(body.SaleDate, "sale date", "/saleDate", out var parsed) is { } error)
            {
                return Result.Failure<InvoiceInput>(error);
            }

            saleDate = parsed;
        }

        DateOnly? dueDate = null;
        if (body.DueDate is not null)
        {
            if (SalesWire.Date(body.DueDate, "due date", "/dueDate", out var parsed) is { } error)
            {
                return Result.Failure<InvoiceInput>(error);
            }

            dueDate = parsed;
        }

        var lines = new List<InvoiceLineInput>();
        // Every badly written number of every line, so one answer names them all (decision 174).
        var wrong = new List<Error>();
        for (var index = 0; index < (body.Lines?.Count ?? 0); index++)
        {
            var line = body.Lines![index];
            if (SalesWire.Amount(line.Quantity, "quantity", $"/lines/{index}/quantity", out var quantity) is { } quantityError)
            {
                wrong.Add(quantityError);
            }

            if (SalesWire.Amount(line.UnitPrice, "unit price", $"/lines/{index}/unitPrice", out var unitPrice) is { } priceError)
            {
                wrong.Add(priceError);
            }

            decimal? discount = null;
            if (SalesWire.Present(line.DiscountPercent))
            {
                if (SalesWire.Amount(line.DiscountPercent, "discount", $"/lines/{index}/discountPercent", out var parsed) is { } discountError)
                {
                    wrong.Add(discountError);
                }

                discount = parsed;
            }

            lines.Add(new InvoiceLineInput(line.ProductId, quantity, unitPrice, discount, line.CharacteristicId));
        }

        if (wrong.Count > 0)
        {
            return Result.Failure<InvoiceInput>(wrong[0] with { Fields = wrong.SelectMany(error => error.Fields!).ToDictionary() });
        }

        return Result.Success(new InvoiceInput(
            body.CustomerId,
            issueDate,
            saleDate,
            body.WarehouseId,
            lines,
            body.ExemptionBasis,
            dueDate,
            body.Version,
            body.Comment,
            body.PriceListId));
    }

    private static Result<CreditNoteInput> Parse(CreditNoteBody body)
    {
        DateOnly? issueDate = null;
        if (body.IssueDate is not null)
        {
            if (SalesWire.Date(body.IssueDate, "issue date", "/issueDate", out var parsed) is { } error)
            {
                return Result.Failure<CreditNoteInput>(error);
            }

            issueDate = parsed;
        }

        CreditKind kind;
        switch (body.Kind)
        {
            case null or "return":
                kind = CreditKind.Return;
                break;
            case "price":
                kind = CreditKind.Price;
                break;
            default:
                return Result.Failure<CreditNoteInput>(new Error(
                    "sales.credit_kind_invalid",
                    "A credit note kind is 'return' or 'price'.",
                    new Dictionary<string, IReadOnlyList<string>> { ["/kind"] = ["A credit note kind is 'return' or 'price'."] }));
        }

        var lines = new List<CreditLineInput>();
        for (var index = 0; index < (body.Lines?.Count ?? 0); index++)
        {
            var line = body.Lines![index];
            if (line.CharacteristicId is not null)
            {
                return Result.Failure<CreditNoteInput>(Field(
                    "A credit note takes the series from the invoice line; it names none.",
                    $"/lines/{index}/characteristicId"));
            }

            if (kind == CreditKind.Price)
            {
                // A price change covers everything still on the line, so the service supplies the quantity; a client cannot shrink it.
                if (SalesWire.Present(line.Quantity))
                {
                    return Result.Failure<CreditNoteInput>(Field(
                        "A price change covers what is left on the line; it names no quantity.",
                        $"/lines/{index}/quantity"));
                }

                if (SalesWire.Amount(line.NewUnitPrice, "new unit price", $"/lines/{index}/newUnitPrice", out var price) is { } badPrice)
                {
                    return Result.Failure<CreditNoteInput>(badPrice);
                }

                lines.Add(new CreditLineInput(line.InvoiceLineId, 0m, price));
                continue;
            }

            if (SalesWire.Present(line.NewUnitPrice))
            {
                return Result.Failure<CreditNoteInput>(Field(
                    "A return keeps the line's price; a new unit price needs kind 'price'.",
                    $"/lines/{index}/newUnitPrice"));
            }

            if (SalesWire.Amount(line.Quantity, "quantity", $"/lines/{index}/quantity", out var quantity) is { } invalid)
            {
                return Result.Failure<CreditNoteInput>(invalid);
            }

            lines.Add(new CreditLineInput(line.InvoiceLineId, quantity));
        }

        return Result.Success(new CreditNoteInput(issueDate, lines, kind));
    }

    private static Result<IReadOnlyList<SendLineInput>> SendLines(IReadOnlyList<SendLineBody?>? body)
    {
        var lines = new List<SendLineInput>(body?.Count ?? 0);
        foreach (var (index, line) in (body ?? []).Index())
        {
            if (line is null)
            {
                return Result.Failure<IReadOnlyList<SendLineInput>>(Field("A line names a product and a quantity.", $"/lines/{index}"));
            }

            if (SalesWire.Amount(line.Quantity, "quantity", $"/lines/{index}/quantity", out var quantity) is { } error)
            {
                return Result.Failure<IReadOnlyList<SendLineInput>>(error);
            }

            lines.Add(new SendLineInput(line.ProductId, quantity, line.CharacteristicId));
        }

        return Result.Success<IReadOnlyList<SendLineInput>>(lines);
    }

    private static Result<IReadOnlyList<SellLineInput>?> SellLines(IReadOnlyList<SellLineBody>? body)
    {
        if (body is null)
        {
            return Result.Success<IReadOnlyList<SellLineInput>?>(null);
        }

        var lines = new List<SellLineInput>(body.Count);
        foreach (var (index, line) in body.Index())
        {
            if (line is null)
            {
                return Result.Failure<IReadOnlyList<SellLineInput>?>(Field("A line names an order line and a quantity.", $"/lines/{index}"));
            }

            if (SalesWire.Amount(line.Quantity, "quantity", $"/lines/{index}/quantity", out var quantity) is { } error)
            {
                return Result.Failure<IReadOnlyList<SellLineInput>?>(error);
            }

            decimal? unitPrice = null;
            if (SalesWire.Present(line.UnitPrice))
            {
                if (SalesWire.Amount(line.UnitPrice, "unit price", $"/lines/{index}/unitPrice", out var parsed) is { } priceError)
                {
                    return Result.Failure<IReadOnlyList<SellLineInput>?>(priceError);
                }

                unitPrice = parsed;
            }

            decimal? discount = null;
            if (SalesWire.Present(line.DiscountPercent))
            {
                if (SalesWire.Amount(line.DiscountPercent, "discount", $"/lines/{index}/discountPercent", out var parsed) is { } discountError)
                {
                    return Result.Failure<IReadOnlyList<SellLineInput>?>(discountError);
                }

                discount = parsed;
            }

            var useTodayPrice = line.UseTodayPrice == true;
            if (useTodayPrice && (unitPrice is not null || discount is not null))
            {
                return Result.Failure<IReadOnlyList<SellLineInput>?>(Field(
                    "A line at today's price names no price or discount: the server finds it.", $"/lines/{index}/useTodayPrice"));
            }

            lines.Add(new SellLineInput(line.OrderLineId, quantity, unitPrice, discount, line.CharacteristicId, useTodayPrice));
        }

        return Result.Success<IReadOnlyList<SellLineInput>?>(lines);
    }

    private static Error Field(string message, string field) =>
        new("sales.lines_invalid", message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });
}
